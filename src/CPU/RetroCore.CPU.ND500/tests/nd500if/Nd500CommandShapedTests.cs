//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500CommandShapedTests.cs
// PURPOSE: Unit tests shaped like REAL ND-500-MON commands - the test code plays
//          the role of the SINTRAN driver + FUNCS body, the emulator plays the
//          3022 hardware + ND-500 microcode (activate/answer engine).
//
// Grounding (byte/symbol-verified carve):
//   - STATUS (subfn 041B -> FUNCS RSTAT@156064B) does a LIVE IOXT read of RSTA5
//     (BYTES: "LDT ,X -3; AAT 2; IOXT") - the answer's status word IS the
//     emulated RSTA5 value. VERSION (057B RMVER) and READ-CPU-TYPE (170B GETCP)
//     read CACHED CPU-DF descriptor fields - they never touch the hardware.
//   - The MON-60 gateway auto-retries while the return status is ECSLOAD (2032B)
//     [or the unresolved 4017B] - i.e. while RSTA5 bit 9 5CLOST is SET. The
//     emulator must never present bit 9 set on an idle CPU, or EVERY command
//     (including STATUS) hangs in "Loading Control Store".
//   - The activate/answer round trip: message in ND-100 memory, MAR MS-first,
//     LCON5=5; the ND-500 reads MICFU (word offset 6), answers by setting
//     N5STA (word offset 2) MSGN500(1) -> ANSWER(3)/5ERANSWER(4), preserving
//     the power-fail high bits (160000 oct); completion sets STATUS finished
//     and raises level 12 gated by CONTROL bit 0 (ident 16B for thumbwheel 0).
//
// Sources: ND500-5MPM-MESSAGE-AND-ACTIVATION.md, FUNCS-dispatch-table.md,
//   ND500-BUS-INTERFACE-REFERENCE.md sections 5-7/11,
//   nd-500-mon mon60-callers (STATUS=041B, VERSION=057B, READ-CPU-TYPE=170B).
// ============================================================================

using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus.SharedMemory;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("Commands")]
    public class Nd500CommandShapedTests
    {
        private const ushort BIT5_5ILOCK = (ushort)NDBusND500IF.StatusRegisterBits.InterfaceLocked;
        private const ushort BIT9_5CLOST = (ushort)NDBusND500IF.StatusRegisterBits.ND500MicroClockStopped;

        // Mailbox placed inside the MPM window so the engine and the test see the
        // same RAM. Byte address = MAR value (24-bit): 0x421000.
        private const uint MSG_BYTE_OFFSET = 0x1000;                     // offset inside the MPM window
        private const uint MSG_ADDR = 0x00420000 + MSG_BYTE_OFFSET;      // = MAR target

        private NDSharedMemory sharedMemory;
        private SimulatedND500 simND500;
        private NDBusND500IF nd500IF;

        [SetUp]
        public void Setup()
        {
            sharedMemory = new NDSharedMemory(NDSharedMemory.TEST_SEG_SIZE, NDSharedMemory.TEST_SEG_SIZE);
            simND500 = new SimulatedND500(sharedMemory);
            nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);
        }

        [TearDown]
        public void TearDown()
        {
            nd500IF = null;
            simND500 = null;
            sharedMemory = null;
        }

        /// <summary>Write one message word (word offset per N5MessageOffsets).</summary>
        private void WriteMsgWord(int wordOffset, ushort value)
        {
            nd500IF.WriteSharedMemoryWord(MSG_BYTE_OFFSET + (uint)(wordOffset * 2), value);
        }

        /// <summary>Read one message word back.</summary>
        private ushort ReadMsgWord(int wordOffset)
        {
            return nd500IF.ReadSharedMemoryWord(MSG_BYTE_OFFSET + (uint)(wordOffset * 2));
        }

        /// <summary>
        /// Build a well-formed 5MPM message block addressed to the ND-500.
        /// </summary>
        private void BuildMessage(ushort micfu, ushort statusHighBits = 0)
        {
            WriteMsgWord(N5MessageOffsets.N5STA,
                (ushort)(statusHighBits | (ushort)N5MessageStatus.ToNd500));
            WriteMsgWord(N5MessageOffsets.SENDE, 0xFFFF); // watchdog sender = -1
            WriteMsgWord(N5MessageOffsets.X5CPU, 1);      // receiver CPU
            WriteMsgWord(N5MessageOffsets.X5ACT, 0);
            WriteMsgWord(N5MessageOffsets.MICFU, micfu);
        }

        /// <summary>
        /// Drive the byte-verified ACT50 activation: MAR MS-first, then CONTROL.
        /// </summary>
        private void Act50(uint messageByteAddr, ushort control)
        {
            // MAR carries the ND-100 WORD address of the message (live-proven:
            // timeout status block MAR 010220230B = word addr of the mailbox)
            uint wordAddr = messageByteAddr >> 1;
            nd500IF.Write(1, (ushort)((wordAddr >> 16) & 0xFF)); // LMAR5: MS part (bank)
            nd500IF.Write(1, (ushort)(wordAddr & 0xFFFF));       // LMAR5: LS part (address)
            nd500IF.Write(5, control);                           // LCON5
        }

        // ═══════════════════════════════════════════════════════
        // STATUS (subfn 041B -> FUNCS RSTAT) - the live RSTA5 read
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Status_Command_LiveRsta5Read_ReturnsReadyPattern()
        {
            // RSTAT's observable at the 3022 boundary is exactly one IOXT read of
            // RSTA5 (dev+2). What it reads is what the STATUS command displays.
            ushort status = nd500IF.Read(2);

            Assert.That(status & BIT9_5CLOST, Is.Zero,
                "5CLOST must be CLEAR - otherwise the MON-60 gateway returns ECSLOAD 2032B " +
                "and nd-500-mon loops in 'Loading Control Store' before STATUS can answer");
            Assert.That(status & BIT5_5ILOCK, Is.Zero, "idle CPU: not locked/running");
            Assert.That(status & 0x07D0, Is.Zero,
                "error bits (5PAGF/5DMAER/5PFAIL/5POWOF) and stop-reason field clear on a healthy idle CPU");
        }

        [Test]
        public void Status_Command_SurvivesRepeatedPolling()
        {
            // The driver and the monitor poll RSTA5 freely (gate check before every
            // command). Reads must be side-effect free.
            ushort first = nd500IF.Read(2);
            for (int i = 0; i < 32; i++)
            {
                Assert.That(nd500IF.Read(2), Is.EqualTo(first), $"RSTA5 poll {i} must not change state");
            }
        }

        [Test]
        public void Status_Command_AfterFullCommandRoundTrip_StillReady()
        {
            // STATUS issued after other traffic: run a full activate/answer cycle,
            // terminate, then verify the STATUS view is ready again (gate still clear).
            BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);
            Act50(MSG_ADDR, 0x0005);
            nd500IF.Write(7, 0x0000); // TERM5 - driver takes the lock back

            ushort status = nd500IF.Read(2);
            Assert.That(status & BIT9_5CLOST, Is.Zero, "gate still passes after a command cycle");
            Assert.That(status & BIT5_5ILOCK, Is.Zero, "unlocked after terminate");
        }

        // ═══════════════════════════════════════════════════════
        // VERSION (057B RMVER) / READ-CPU-TYPE (170B GETCP) - descriptor-cached
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Version_And_CpuType_Commands_NeedNoHardwareAccess()
        {
            // BYTES-verified: RMVER and GETCP read cached CPU-DF descriptor fields
            // (,X 27 / ,X 10 / ,X -7 / ,X 20) - they perform NO IOX. The hardware
            // contract for these commands is only that the earlier bring-up filled
            // the descriptor, i.e. that the RSTA5 probe worked and the gate passed.
            // Assert the emulator satisfies that precondition without any further
            // interaction: a fresh interface answers the probe and is gate-clear.
            ushort status = 0;
            Assert.DoesNotThrow(() => status = nd500IF.Read(2), "CH5CPUPRESENT probe");
            Assert.That(status & BIT9_5CLOST, Is.Zero, "gate clear at descriptor-fill time");
        }

        // ═══════════════════════════════════════════════════════
        // The activate/answer engine (the transport ALL message commands use)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void ActivateAnswer_WatchdogReadMicroVersion_AnswersMessage()
        {
            // The 3RMICV watchdog message (SENDE=-1, MICFU=1) is the simplest real
            // round trip SINTRAN performs (RP-P2-N500 writes it at init).
            BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);

            Act50(MSG_ADDR, 0x0005); // int-enable + activate/lock

            ushort answer = ReadMsgWord(N5MessageOffsets.N5STA);
            Assert.That(answer, Is.EqualTo((ushort)N5MessageStatus.Answer),
                "N5STA must go MSGN500(1) -> ANSWER(3)");
            Assert.That(nd500IF.isFinished, Is.True, "STATUS finished set on completion");
            Assert.That(nd500IF.isBusy, Is.False, "busy cleared on completion");
            Assert.That(nd500IF.LastProcessedMicroFunction,
                Is.EqualTo(N5MicroFunction.ReadMicroVersion), "MICFU decoded");
            Assert.That(nd500IF.LastProcessedMessageAddress, Is.EqualTo(MSG_ADDR), "message located via MAR");
        }

        [Test]
        public void ActivateAnswer_RaisesLevel12_WhenIntEnableSet()
        {
            BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);

            Act50(MSG_ADDR, 0x0005); // CONTROL bit 0 set

            Assert.That(nd500IF.InterruptBits & (1 << 12), Is.Not.Zero,
                "level-12 interrupt raised on completion when CONTROL bit 0 (int-enable) is set");
        }

        [Test]
        public void ActivateAnswer_NoInterrupt_WhenIntEnableClear()
        {
            BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);

            Act50(MSG_ADDR, 0x0004); // activate WITHOUT bit 0

            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA),
                Is.EqualTo((ushort)N5MessageStatus.Answer), "message still answered");
            Assert.That(nd500IF.InterruptBits & (1 << 12), Is.Zero,
                "NO level-12 interrupt when CONTROL bit 0 is clear");
        }

        [Test]
        public void ActivateAnswer_MonitorCallContinue_Accepted()
        {
            // 3MONCO (24B) is the standard restart-after-monitor-call message
            BuildMessage((ushort)N5MicroFunction.MonitorCallContinue);

            Act50(MSG_ADDR, 0x0005);

            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA),
                Is.EqualTo((ushort)N5MessageStatus.Answer));
            Assert.That(nd500IF.LastProcessedMicroFunction,
                Is.EqualTo(N5MicroFunction.MonitorCallContinue));
        }

        [Test]
        public void ActivateAnswer_UnknownMicfu_ErrorAnswer()
        {
            // Unknown micro-function -> 5ERANSWER(4). (The error VALUE is SYMBOL;
            // that an unknown MICFU produces it is the emulator's model choice.)
            //
            // This test IS the deliberate unknown-micro-function path, which is the one case
            // StrictUnknownMessages exists to opt out of: strict mode normally THROWS on an
            // unrecognised MICFU so a missing implementation cannot hide behind an error
            // answer. Here the error answer is the behaviour under test, so turn it off.
            nd500IF.Servicer.StrictUnknownMessages = false;
            BuildMessage(0x0077);

            Act50(MSG_ADDR, 0x0005);

            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA),
                Is.EqualTo((ushort)N5MessageStatus.ErrorAnswer),
                "unknown MICFU answers 5ERANSWER(4)");
        }

        [Test]
        public void ActivateAnswer_PreservesPowerFailHighBits()
        {
            // The driver preserves N5STA's high bits: A /\ 160000 \/ MSGN500
            // (NPL MP:992). The answer must keep them too.
            BuildMessage((ushort)N5MicroFunction.ReadMicroVersion, statusHighBits: 0xE000);

            Act50(MSG_ADDR, 0x0005);

            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA),
                Is.EqualTo((ushort)(0xE000 | (ushort)N5MessageStatus.Answer)),
                "power-fail flags (160000 oct) preserved across the answer");
        }

        [Test]
        public void ActivateAnswer_MessageNotAddressedToNd500_Untouched()
        {
            // A block whose N5STA is already ANSWER (3) is not for the ND-500 -
            // activation must not clobber it.
            BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);
            WriteMsgWord(N5MessageOffsets.N5STA,
                (ushort)N5MessageStatus.Answer);

            Act50(MSG_ADDR, 0x0005);

            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA),
                Is.EqualTo((ushort)N5MessageStatus.Answer),
                "message not addressed to the ND-500 must be left untouched");
        }

        [Test]
        public void ActivateAnswer_NoMessagePointer_NoSpuriousCompletion()
        {
            // MAR = 0: bare activate - NO message processing and NO completion.
            // (Trace-proven 2026-07-16: signalling FINISHED here hung STATUS at
            // $28 because SINTRAN's WRTAG helper activates around every TAG strobe.)
            Act50(0, 0x0005);

            Assert.That(nd500IF.isFinished, Is.False, "bare activate must not set finished");
            Assert.That(nd500IF.LastProcessedMicroFunction, Is.Null, "no message was processed");
        }

        [Test]
        public void ActivateAnswer_MessageProcessedEvent_FiresWithAddressAndMicfu()
        {
            uint seenAddr = 0;
            ushort seenMicfu = 0;
            nd500IF.MessageProcessed += (addr, micfu) => { seenAddr = addr; seenMicfu = micfu; };

            BuildMessage((ushort)N5MicroFunction.StartProcess);
            Act50(MSG_ADDR, 0x0005);

            Assert.That(seenAddr, Is.EqualTo(MSG_ADDR), "hook sees the message address");
            Assert.That(seenMicfu, Is.EqualTo((ushort)N5MicroFunction.StartProcess),
                "hook sees the MICFU (future 5015/CPU attach point for result data)");
        }
    }
}
