//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100TcpIpFirmwareTests.cs
// PURPOSE: Lock the reverse-engineering findings for the COSMOS TCP/IP Gateway
//          D02 PIOC firmware against the actual firmware bytes, so a claim in
//          the documentation cannot quietly drift away from the image.
//
//   The firmware is the 68000 image that runs on the ND Ethernet II controller
//   (ND-110063). It is the four TCP-SER-B0..B3-D02:BPUN banks merged flat, and
//   it is committed in NDInsight at
//       Installation/Communication/TCP/RE/TCP-SER-B0-D02.BIN
//   together with the write-up these assertions come from (TCP-SER-D02-CALL-TREE.md).
//
//   WHAT THIS FILE IS
//   These are IMAGE tests, not emulation tests. Nothing is executed. Every
//   assertion decodes a structure out of the firmware and checks it says what
//   the documentation claims it says. That makes them fast, deterministic and
//   dependency-free - and it makes them a regression test for the RE rather
//   than for RetroCore.
//
//   WHY THAT IS WORTH HAVING
//   The whole analysis is static, and several published claims about this
//   firmware were WRONG before they were corrected - a state identified from a
//   name that had itself been guessed, a table read as a call table when it was
//   a branch table, a "count matches so it must be the same thing" inference.
//   Each corrected claim below is pinned here so the correction cannot be lost.
//
//   ADDRESSES ARE FIRMWARE ADDRESSES. The 68000 on this card sees its DRAM from
//   address 0, which is why the image maps flat and why the LANCE constant in
//   the firmware (0x00EF00A0) is the same address RetroCore's NDEthernetMemory
//   gives the Am7990. Offsets into the file and 68K addresses are identical.
//
// Fast unit tests - no [Explicit]. Run with:
//   dotnet test Emulated.Tests --filter "FullyQualifiedName~Nd100TcpIpFirmwareTests"
//
// The image is located via RETROCORE_TCPSER_D02, else the default path below.
// If it is absent the fixture is Ignored rather than failed - not every checkout
// has the NDInsight repository beside it.
// ============================================================================

using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    public class Nd100TcpIpFirmwareTests
    {
        // ---- where the firmware image lives -------------------------------
        private static readonly string ImagePath =
            Environment.GetEnvironmentVariable("RETROCORE_TCPSER_D02")
            ?? Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdEthernetFirmware"), "TCP-SER-B0-D02.BIN");

        // ---- structures inside the firmware, from the RE write-up ---------
        private const int ImageSize = 524288;          // four 128 KB banks, merged flat

        private const uint TransitionMatrix = 0x06A0A8; // 14 states x 10 events, LONGWORDS
        private const uint ActionTable = 0x06A2D8;      // 26 action-routine pointers
        private const int StateCount = 14;
        private const int EventCount = 10;
        private const int ActionCount = 26;

        private const uint ProtoswRaw = 0x07536A;       // struct protosw, 44 bytes each
        private const uint ProtoswUdp = 0x075396;
        private const uint ProtoswTcp = 0x0753C2;

        private const uint IpDemux18 = 0x03701C;        // used by IP_Input
        private const uint IpDemuxQueued = 0x037066;    // used by IP_DeliverQueued

        private const uint ServerNameLiteral = 0x07BDD8; // "*TCP0*TCPGATE.*TCP", patched in place
        private const uint ServerNameDigit = 0x07BDDC;   // the '0' the code overwrites

        private const uint FsmrStateMachineStep = 0x00B216;

        // Known routine addresses the assertions below refer to by name.
        private const uint TcpInput = 0x00BD2A;
        private const uint TcpUsrReq = 0x00D510;
        private const uint UdpInput = 0x00F5A2;
        private const uint UdpUsrReq = 0x00FB6E;
        private const uint MainUdpOutput = 0x00F998;
        private const uint RawInput = 0x00EAAE;
        private const uint RawUsrRequest = 0x00ED40;

        private static byte[] _image;

        [OneTimeSetUp]
        public void LoadImage()
        {
            try
            {
                _image = File.ReadAllBytes(ImagePath);
            }
            catch (Exception ex)
            {
                Assert.Ignore($"TCP-SER-B0-D02.BIN not readable at '{ImagePath}' " +
                              $"({ex.GetType().Name}: {ex.Message}) - set RETROCORE_TCPSER_D02 " +
                              "to the merged firmware image to run these tests.");
            }
        }

        // ---- little-helpers: the 68000 is BIG endian ----------------------

        private static uint ReadU32(uint address)
        {
            return (uint)((_image[address] << 24) | (_image[address + 1] << 16)
                        | (_image[address + 2] << 8) | _image[address + 3]);
        }

        private static ushort ReadU16(uint address)
        {
            return (ushort)((_image[address] << 8) | _image[address + 1]);
        }

        /// <summary>
        /// True when <paramref name="address"/> holds the PLANC-MC prologue
        /// 2F 0E 2C 56 (move.l A6,-(SP) / movea.l (A6),A6). Every ordinary PLANC
        /// routine in this image starts with it, which is how the routines were
        /// enumerated in the first place.
        /// </summary>
        private static bool IsPlancPrologue(uint address)
        {
            if (address + 4 > _image.Length) return false;
            return _image[address] == 0x2F && _image[address + 1] == 0x0E
                && _image[address + 2] == 0x2C && _image[address + 3] == 0x56;
        }

        /// <summary>Reads matrix[state, event] - the action number, or 0 for an illegal transition.</summary>
        private static uint Action(int state, int ev)
        {
            return ReadU32((uint)(TransitionMatrix + ((state * EventCount) + ev) * 4));
        }

        // =====================================================================
        // 1. The image itself
        // =====================================================================

        [Test]
        public void Image_IsTheMergedFourBankFirmware()
        {
            Assert.That(_image.Length, Is.EqualTo(ImageSize),
                "the merged image must be exactly four 128 KB banks");

            // Bank 0 opens with the 68000 exception vector table: longword 0 is the
            // initial supervisor stack pointer, longword 1 the initial PC. Both were
            // read out of this image when the merge was verified.
            Assert.That(ReadU32(0), Is.EqualTo(0x000005C8u), "initial SSP (vector 0)");
            Assert.That(ReadU32(4), Is.EqualTo(0x00001CFEu), "reset PC (vector 1)");
        }

        // =====================================================================
        // 2. The TCP state machine
        // =====================================================================

        [Test]
        public void StateMachineStep_IndexesTheMatrixAsStateTimesTenPlusEvent()
        {
            // This is the assertion that makes every other state-machine claim
            // safe: the ROW STRIDE is not guessed from the data, it is read out of
            // the driver. FSMR_StateMachineStep computes state*2 + state*8, which
            // is how a compiler writes state*10 without a multiply, then adds the
            // event and scales by 4 for longwords.
            //
            //   0xB24C  move.w (0xBC,A2),D1     state, from TCB+0xBC
            //   0xB256  asl.l  #1,D1            state*2
            //   0xB25A  asl.l  #2,D2   (D2=D1)  state*8
            //   0xB25C  add.l  D2,D1            state*10
            //   0xB25E  add.l  (0x14,A6),D1     + event
            //   0xB262  asl.l  #2,D1            *4
            //   0xB264  lea    (0x6A0A8).l,A3   THE MATRIX
            Assert.That(IsPlancPrologue(FsmrStateMachineStep), Is.True,
                "FSMR_StateMachineStep must be an ordinary PLANC routine");

            Assert.That(ReadU16(0xB24C), Is.EqualTo((ushort)0x322A), "move.w (d16,A2),D1");
            Assert.That(ReadU16(0xB24E), Is.EqualTo((ushort)0x00BC), "the state lives at TCB+0xBC");
            Assert.That(ReadU16(0xB256), Is.EqualTo((ushort)0xE381), "asl.l #1,D1  -> state*2");
            Assert.That(ReadU16(0xB25A), Is.EqualTo((ushort)0xE582), "asl.l #2,D2  -> state*8");
            Assert.That(ReadU16(0xB25C), Is.EqualTo((ushort)0xD282), "add.l D2,D1  -> state*10");
            Assert.That(ReadU16(0xB262), Is.EqualTo((ushort)0xE581), "asl.l #2,D1  -> longwords");

            // lea (0x0006A0A8).l,A3  =  47 F9 0006A0A8
            Assert.That(ReadU16(0xB264), Is.EqualTo((ushort)0x47F9), "lea <abs>.l,A3");
            Assert.That(ReadU32(0xB266), Is.EqualTo(TransitionMatrix),
                "the driver must index the matrix this file decodes");
        }

        [Test]
        public void TransitionMatrix_ActionEightOccursExactlyOnce_AtCloseWaitPlusClose()
        {
            // THE ANCHOR. A matrix of bare action numbers has no labels on its rows
            // or columns, so the whole decode rests on fixing the origin. Action 8
            // (CloseWaitToLastAck) appears in exactly ONE cell, and RFC 793 pins
            // CLOSE_WAIT + close -> LAST_ACK unambiguously. That single cell is what
            // makes s9 = CLOSE_WAIT and e4 = CLOSE, and everything else follows.
            int hits = 0;
            int hitState = -1;
            int hitEvent = -1;
            for (int s = 0; s < StateCount; s++)
            {
                for (int e = 0; e < EventCount; e++)
                {
                    if (Action(s, e) == 8)
                    {
                        hits++;
                        hitState = s;
                        hitEvent = e;
                    }
                }
            }

            Assert.That(hits, Is.EqualTo(1),
                "action 8 must be unique - it is the only thing fixing the matrix origin");
            Assert.That(hitState, Is.EqualTo(9), "s9 is CLOSE_WAIT");
            Assert.That(hitEvent, Is.EqualTo(4), "e4 is CLOSE");
        }

        [Test]
        public void TransitionMatrix_EveryCellIsAValidActionNumber()
        {
            // A zero cell is an ILLEGAL transition, not a no-op: the driver reports
            // it through NET_PostStatus with code 0x4EE1. Anything above the action
            // table's size would index off the end of it.
            for (int s = 0; s < StateCount; s++)
            {
                for (int e = 0; e < EventCount; e++)
                {
                    uint a = Action(s, e);
                    Assert.That(a, Is.LessThan((uint)ActionCount),
                        $"matrix[{s},{e}] = {a} is outside the {ActionCount}-entry action table");
                }
            }
        }

        [Test]
        public void TransitionMatrix_EventColumnsAreTheDocumentedOnes()
        {
            // Column 0 is never used, and column 9 is populated but nothing in this
            // image ever raises it - both are claims in the write-up, and both are
            // properties of the TABLE, so they can be checked here. (That NOTHING
            // RAISES event 9 is a claim about the CODE and is not checked here.)
            for (int s = 0; s < StateCount; s++)
            {
                Assert.That(Action(s, 0), Is.EqualTo(0u),
                    $"event 0 is unused, but matrix[{s},0] is set");
            }

            // e9 drives every open state to action 23; only the two CLOSED-like
            // rows (s0, s13) differ, using 24.
            for (int s = 1; s <= 12; s++)
            {
                Assert.That(Action(s, 9), Is.EqualTo(23u),
                    $"matrix[{s},9] should be action 23 (Event9ToClosed)");
            }
            Assert.That(Action(0, 9), Is.EqualTo(24u));
            Assert.That(Action(13, 9), Is.EqualTo(24u));
        }

        [Test]
        public void TransitionMatrix_SynReceivedHasTwoSlotsWithIdenticalRows()
        {
            // s3 and s4 are BOTH SYN_RECEIVED - one reached from LISTEN (passive
            // open, written directly by Act02) and one from SYN_SENT (simultaneous
            // open, through the out-slot). Two slots because two arrival paths; the
            // rows themselves are identical.
            for (int e = 0; e < EventCount; e++)
            {
                Assert.That(Action(4, e), Is.EqualTo(Action(3, e)),
                    $"s3 and s4 must agree at event {e}");
            }
        }

        [Test]
        public void ActionTable_Has26Slots_AllRealRoutines_But25DistinctOnes()
        {
            // Unlike the other jump tables in this firmware, THIS one really does
            // dispatch to separate routines: ALL 26 entries land on a PLANC prologue.
            //
            // The write-up used to say "25 of 26", which conflated two different
            // things - the count of DISTINCT routines with the count of VALID ones.
            // It came from a sweep that collected targets into a set, so the two
            // slots sharing a routine collapsed into one and the total came out one
            // short. This test failing is what surfaced it.
            int prologues = 0;
            for (int i = 0; i < ActionCount; i++)
            {
                uint target = ReadU32((uint)(ActionTable + i * 4));
                Assert.That(target, Is.GreaterThan(0u), $"action slot {i} is null");
                Assert.That(target, Is.LessThan((uint)ImageSize), $"action slot {i} is out of range");
                if (IsPlancPrologue(target)) prologues++;
            }

            Assert.That(prologues, Is.EqualTo(ActionCount),
                "every action slot points at a real PLANC routine");

            // Slots 0 and 24 are the SAME routine, FSMR_NoTransition. That is why
            // there are 25 distinct routines behind 26 slots - and it explains what
            // action 24 is: the legal-but-nothing-happens arm, which the two
            // CLOSED-like states use where an event is accepted and ignored. Slot 0
            // is never dispatched at all, because the driver treats a zero cell as
            // an illegal transition and reports it instead.
            uint slot0 = ReadU32(ActionTable);
            uint slot24 = ReadU32(ActionTable + 24 * 4);
            Assert.That(slot24, Is.EqualTo(slot0),
                "action 24 is the same routine as slot 0 - FSMR_NoTransition");

            int distinct = 0;
            for (int i = 0; i < ActionCount; i++)
            {
                uint target = ReadU32((uint)(ActionTable + i * 4));
                bool seenEarlier = false;
                for (int j = 0; j < i; j++)
                {
                    if (ReadU32((uint)(ActionTable + j * 4)) == target) { seenEarlier = true; break; }
                }
                if (!seenEarlier) distinct++;
            }

            Assert.That(distinct, Is.EqualTo(25), "26 slots, 25 distinct routines");
        }

        [Test]
        public void BranchTables_TargetsAreNotRoutines_SoTheyAddNoCallEdges()
        {
            // The counterpart to the test above, and a correction that had to be
            // made twice. Five of this firmware's six jump tables are compiled CASE
            // statements: their entries are labels INSIDE one routine, not routine
            // addresses. A call sweep finding zero targets in them is the CORRECT
            // answer, not a hole in the sweep.
            //
            // ip_protocol_demux belongs to IP_Input; its arms sit between IP_Input
            // and the next routine, so none of them can be a prologue.
            for (int i = 0; i < 18; i++)
            {
                uint target = ReadU32((uint)(IpDemux18 + i * 4));
                Assert.That(IsPlancPrologue(target), Is.False,
                    $"ip_protocol_demux slot {i} must be a branch label, not a routine");
            }
        }

        // =====================================================================
        // 3. The IP protocol demux - the same three protocols, twice
        // =====================================================================

        [Test]
        public void IpProtocolDemux_OnlyIcmpTcpAndUdpAreLive()
        {
            // Two tables, one per input path, both indexed by IP protocol number.
            // In each, every slot but three holds the same "drop" arm. That the two
            // tables agree - and agree with the protosw array below - is the real
            // content here: three independent structures naming the same protocols.
            AssertDemuxLiveSlots(IpDemux18, 18, "ip_protocol_demux (IP_Input)");
            AssertDemuxLiveSlots(IpDemuxQueued, 40, "ip_demux_queued (IP_DeliverQueued)");
        }

        private static void AssertDemuxLiveSlots(uint table, int slots, string what)
        {
            // The default arm is whichever value occurs most often. Rather than
            // assume which slot holds it, find the value that repeats.
            uint defaultArm = 0;
            int bestCount = 0;
            for (int i = 0; i < slots; i++)
            {
                uint candidate = ReadU32((uint)(table + i * 4));
                int count = 0;
                for (int j = 0; j < slots; j++)
                {
                    if (ReadU32((uint)(table + j * 4)) == candidate) count++;
                }
                if (count > bestCount)
                {
                    bestCount = count;
                    defaultArm = candidate;
                }
            }

            Assert.That(bestCount, Is.EqualTo(slots - 3),
                $"{what}: exactly three slots should differ from the drop arm");

            // 1 = ICMP, 6 = TCP, 17 = UDP.
            Assert.That(ReadU32(table + 1 * 4), Is.Not.EqualTo(defaultArm), $"{what}: ICMP (1) must be live");
            Assert.That(ReadU32(table + 6 * 4), Is.Not.EqualTo(defaultArm), $"{what}: TCP (6) must be live");
            Assert.That(ReadU32(table + 17 * 4), Is.Not.EqualTo(defaultArm), $"{what}: UDP (17) must be live");
        }

        // =====================================================================
        // 4. The BSD protocol switch
        // =====================================================================

        [Test]
        public void Protosw_HasRawUdpAndTcp_WithTheDocumentedHandlers()
        {
            // struct protosw, 44 (0x2C) bytes per entry. Field offsets were recovered
            // by lining the three entries up against each other:
            //   +0x00 family   +0x04 protocol   +0x08 pr_input
            //   +0x0C pr_output              +0x18 pr_usrreq
            Assert.That(ProtoswUdp - ProtoswRaw, Is.EqualTo(0x2Cu), "protosw entries are 44 bytes");
            Assert.That(ProtoswTcp - ProtoswUdp, Is.EqualTo(0x2Cu), "protosw entries are 44 bytes");

            // Family is AF_INET (2) in all three.
            Assert.That(ReadU32(ProtoswRaw), Is.EqualTo(2u), "raw: family AF_INET");
            Assert.That(ReadU32(ProtoswUdp), Is.EqualTo(2u), "udp: family AF_INET");
            Assert.That(ReadU32(ProtoswTcp), Is.EqualTo(2u), "tcp: family AF_INET");

            // Protocol numbers - the real IP ones, matching the demux tables.
            Assert.That(ReadU16(ProtoswUdp + 4), Is.EqualTo((ushort)17), "udp: protocol 17");
            Assert.That(ReadU16(ProtoswTcp + 4), Is.EqualTo((ushort)6), "tcp: protocol 6");

            // pr_input / pr_output / pr_usrreq.
            Assert.That(ReadU32(ProtoswRaw + 0x08), Is.EqualTo(RawInput), "raw: pr_input = RAWinput");
            Assert.That(ReadU32(ProtoswRaw + 0x18), Is.EqualTo(RawUsrRequest), "raw: pr_usrreq = RAWusrequest");

            Assert.That(ReadU32(ProtoswUdp + 0x08), Is.EqualTo(UdpInput), "udp: pr_input = UDP_Input");
            Assert.That(ReadU32(ProtoswUdp + 0x0C), Is.EqualTo(MainUdpOutput), "udp: pr_output = MAIN_UdpOutput");
            Assert.That(ReadU32(ProtoswUdp + 0x18), Is.EqualTo(UdpUsrReq), "udp: pr_usrreq = UDP_UsrReq");

            Assert.That(ReadU32(ProtoswTcp + 0x08), Is.EqualTo(TcpInput), "tcp: pr_input = TCP_Input");
            Assert.That(ReadU32(ProtoswTcp + 0x18), Is.EqualTo(TcpUsrReq), "tcp: pr_usrreq = TCP_UsrReq");

            // TCP having NO pr_output is correct, not a gap: 4.2/4.3BSD leaves it
            // zero too, because TCP transmission is driven by the state machine and
            // never called through the switch.
            Assert.That(ReadU32(ProtoswTcp + 0x0C), Is.EqualTo(0u),
                "tcp: pr_output must be zero, as in 4.2BSD");
        }

        // =====================================================================
        // 5. The self-modifying server name
        // =====================================================================

        [Test]
        public void ServerNameLiteral_IsOneRunCarvedThreeWays()
        {
            // One 18-byte literal, three names, and the code WRITES INTO IT. Reading
            // it by eye and stopping at the '.' gives "*TCPGATE." and is wrong - the
            // gateway name is 13 characters and runs on into "*TCP".
            string literal = Encoding.ASCII.GetString(_image, (int)ServerNameLiteral, 18);
            Assert.That(literal, Is.EqualTo("*TCP0*TCPGATE.*TCP"),
                "the whole literal, unsplit");

            // interface 0 -> length 4 stops before the patched byte
            Assert.That(Encoding.ASCII.GetString(_image, (int)ServerNameLiteral, 4),
                Is.EqualTo("*TCP"));
            // interface n -> length 5 includes it
            Assert.That(Encoding.ASCII.GetString(_image, (int)ServerNameLiteral, 5),
                Is.EqualTo("*TCP0"));
            // the gateway form is thirteen characters from 0x7BDDD, NOT nine
            Assert.That(Encoding.ASCII.GetString(_image, (int)ServerNameLiteral + 5, 13),
                Is.EqualTo("*TCPGATE.*TCP"));

            // In the SHIPPED image the patched byte is still '0'. It is overwritten
            // at run time with '0'-'9' or 'A'-'F' by XMSG_SelectTcpServerName, which
            // is why this page cannot be mapped read-only.
            Assert.That((char)_image[ServerNameDigit], Is.EqualTo('0'),
                "the interface digit as shipped");
        }

        [Test]
        public void ServerNameSelector_PatchesTheLiteralInPlace()
        {
            // Proof that the literal really is written, not merely read: the routine
            // contains two "move.b D1,(0x0007BDDC).l" stores, one for the '0'-'9'
            // branch and one for 'A'-'F'.  13 C1 0007BDDC
            int stores = 0;
            for (uint p = 0x21500; p < 0x21600; p += 2)
            {
                if (ReadU16(p) == 0x13C1 && ReadU32(p + 2) == ServerNameDigit) stores++;
            }

            Assert.That(stores, Is.EqualTo(2),
                "XMSG_SelectTcpServerName must patch the name digit on both branches");
        }
    }
}
