//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Tests.ControllerOctobus
{
    /// <summary>
    /// REGRESSION tests for the ND-5000 ACCP control-store load (CS-load) over the
    /// octobus. These pin the two behaviours SINTRAN's ND-500/5000 monitor bring-up
    /// depends on, at the STATION unit level (no flaky full-boot harness):
    ///
    ///   1. CMWWC (023B) DMAs a control-store page from the MPM staging block into the
    ///      modeled control store, and CMRWC (025B) reads it back byte-for-byte - the
    ///      round-trip the ND-100-side JRWCS checksum relies on. If this breaks, CS-load
    ///      "succeeds" on the wire but the checksum never matches and bring-up dies.
    ///
    ///   2. At ENKICK the station takes the mailbox base from START_MESS (control-store
    ///      word 026 = 0x16 halfword 7), which SINTRAN patches into the CS before the
    ///      burn (reg Q-OCT-22, 2026-07-21). This REPLACED the old 0xFFFF->0 sniff that
    ///      latched noise. If this regresses, the mailbox is never located, 3RMICV is
    ///      never answered, and the monitor times out with "ND-500(0) ... Internal".
    ///
    /// References: OctobusND5000Station.cs (ServiceControlStoreWrite / ...Readback /
    /// ConfigureMailboxFromControlStore), CARVE-ANSWER-OCTOBUS-CSLOAD-MICROSTART /
    /// -CSLOAD-CHECKSUM, and the octobus-nd5000 skill "5MPM / mailbox" sections.
    /// Frame format = ND-05.020.01 App. 2 (C/B/E/K/M/S bits + 6-bit station).
    /// </summary>
    [TestFixture]
    public class OctobusCsLoadTests
    {
        #region Frame constants + helpers

        private const ushort C = 0x8000;   // Control bit (CBIT, bit 15)
        private const ushort M = 0x0020;   // Multibyte bit (bit 5)
        private const ushort S = 0x0010;   // Start bit (bit 4)

        // Shared window matches the live default (MEMORY-CONFIGURATION: ND-100 byte 0x420000).
        private const uint MpmStart = 0x00420000;
        private const uint MpmSize = 0x00800000; // 8 MB

        // ACCP OMD-3 command bytes (octal in the manual).
        private const byte LPARP = 0x11;    // 021B load parameter pointer
        private const byte CMWWC = 0x13;    // 023B control-store WRITE-word-count (MPM -> store)
        private const byte CMRWC = 0x15;    // 025B control-store READ-word-count  (store -> MPM)
        private const byte STAMIC0 = 0x36;  // 066B start microprogram directly
        private const byte ENKICK = 0x31;   // 061B enable kicks (ACCP -> microprogram handoff)

        private static ushort Frame(ushort flags, byte station, byte info)
        {
            return (ushort)(flags | ((station & 0x3F) << 8) | info);
        }

        /// <summary>Send one ACCP OMD-3 multibyte command from the ND-100 (station 1).
        /// Wire = SOMB, srcOMD, count, body..., EOMB (data frames carry no framing bits,
        /// matching the existing OctobusND5000Tests pattern). body[0] is the command byte.</summary>
        private static void SendAccp(OctobusND5000Station st, byte srcOmd, params byte[] body)
        {
            st.HandleFrame(Frame((ushort)(C | M | S), 1, 3), 1);      // SOMB, OMD 3
            st.HandleFrame(Frame(0, 1, srcOmd), 1);                    // message[0] = srcOMD
            st.HandleFrame(Frame(0, 1, (byte)body.Length), 1);         // message[1] = byte count
            for (int i = 0; i < body.Length; i++)
                st.HandleFrame(Frame(0, 1, body[i]), 1);               // message[2..] = command + params
            st.HandleFrame(Frame((ushort)(C | M), 1, 3), 1);          // EOMB, OMD 3
        }

        // Big-endian 16-bit store into the shared RAM (ND-100 native word order).
        private static void WriteWord(RAM ram, uint byteAddr, ushort value)
        {
            ram.Write(byteAddr, (byte)(value >> 8));
            ram.Write(byteAddr + 1, (byte)(value & 0xFF));
        }

        private static ushort ReadWord(RAM ram, uint byteAddr)
        {
            return (ushort)((ram.Read(byteAddr) << 8) | ram.Read(byteAddr + 1));
        }

        /// <summary>Minimal IND500Cpu so the station can register on the octobus fabric.</summary>
        private sealed class MockND500Cpu : IND500Cpu
        {
            public RegistersBase CpuRegisters => null!;
            public event System.Action<ushort>? TagWritten;
            public void Reset() { }
            public uint ReadRegister(IND500Cpu.ND500Register register) => 0;
            public void WriteRegister(IND500Cpu.ND500Register register, uint value) { }
            public void WriteTag(ushort tagValue) => TagWritten?.Invoke(tagValue);
            public void SetMpmMemory(RAM mpmMemory, uint mpmSize) { }
            public byte ReadMpmByte(uint offset) => 0;
            public void WriteMpmByte(uint offset, byte value) { }
            public uint ReadMpmWord32(uint offset) => 0;
            public void WriteMpmWord32(uint offset, uint value) { }
        }

        // Build a wired station with shared memory attached. The octobus gives the station
        // a fabric (so its Messack replies have somewhere to go); AttachSharedMemory gives it
        // the MPM the CMWWC/CMRWC DMA reads/writes.
        private static OctobusND5000Station NewStation(out RAM ram)
        {
            var octobus = new NDBusOctobus(thumbwheel: 0);
            octobus.AttachCpu(new MockND500Cpu());
            OctobusND5000Station station = octobus.ND5000Station!;
            ram = new RAM(MpmStart, MpmSize, "mpm-csload");
            station.AttachSharedMemory(ram, MpmStart, MpmSize);
            return station;
        }

        // Lay out one CMWWC staging page at the LPARP pointer: word0=N, word1=csWord,
        // then N*8 halfwords of 128-bit microword data. Returns the LPARP pointer used.
        private static uint StageControlStorePage(RAM ram, int n, uint csWord, ushort[] halfwords)
        {
            const uint ptr = 0x0800;                 // LPARP pointer (window offset) -> pb = 0x420800
            uint pb = MpmStart + ptr;
            WriteWord(ram, pb, (ushort)n);            // word0 = microword count
            WriteWord(ram, pb + 2, (ushort)csWord);  // word1 = CS microword address
            for (int i = 0; i < halfwords.Length; i++)
                WriteWord(ram, pb + 4 + (uint)(i * 2), halfwords[i]);
            return ptr;
        }

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);
            Logger.SetDestination(Logger.LogDestination.Console);
        }

        #endregion

        [Test]
        public void CsLoad_CmwwcPage_FillsControlStore()
        {
            // One microword (8 halfwords) staged at csWord 100 and DMAed in by CMWWC must
            // appear verbatim in the modeled control store (ControlStoreWord read-back).
            var station = NewStation(out RAM ram);
            const uint csWord = 100;
            ushort[] micro = { 0x1111, 0x2222, 0x3333, 0x4444, 0x5555, 0x6666, 0x7777, 0x8888 };
            uint ptr = StageControlStorePage(ram, n: 1, csWord: csWord, halfwords: micro);

            SendAccp(station, srcOmd: 4, LPARP,
                (byte)(ptr >> 24), (byte)(ptr >> 16), (byte)(ptr >> 8), (byte)ptr);
            SendAccp(station, srcOmd: 4, CMWWC);

            ushort[]? loaded = station.ControlStoreWord((int)csWord);
            Assert.That(loaded, Is.Not.Null, "control store word must be populated by CMWWC");
            Assert.That(loaded!, Is.EqualTo(micro), "CMWWC must copy the staged microword verbatim");
        }

        [Test]
        public void CsLoad_MultiPage_FillsSequentialControlStoreWords()
        {
            // The real bring-up does 128x LCS0 (N=128 microwords/pulse). Verify the N>1 page
            // loop fans the staged microwords out to sequential control-store addresses.
            var station = NewStation(out RAM ram);
            const uint csWord = 300;
            ushort[] page = new ushort[16];                 // 2 microwords x 8 halfwords
            for (int i = 0; i < 8; i++) page[i] = (ushort)(0xA000 + i);       // microword 300
            for (int i = 0; i < 8; i++) page[8 + i] = (ushort)(0xB000 + i);   // microword 301
            uint ptr = StageControlStorePage(ram, n: 2, csWord: csWord, halfwords: page);

            SendAccp(station, 4, LPARP, (byte)(ptr >> 24), (byte)(ptr >> 16), (byte)(ptr >> 8), (byte)ptr);
            SendAccp(station, 4, CMWWC);

            ushort[]? w300 = station.ControlStoreWord((int)csWord);
            ushort[]? w301 = station.ControlStoreWord((int)csWord + 1);
            Assert.That(w300, Is.Not.Null);
            Assert.That(w301, Is.Not.Null);
            for (int i = 0; i < 8; i++)
            {
                Assert.That(w300![i], Is.EqualTo((ushort)(0xA000 + i)), $"microword 300 halfword {i}");
                Assert.That(w301![i], Is.EqualTo((ushort)(0xB000 + i)), $"microword 301 halfword {i}");
            }
        }

        [Test]
        public void CsLoad_CmwwcBeforeLparp_IsSafeNoOp()
        {
            // CMWWC with no parameter pointer set must NOT DMA anything (guards
            // _accpParameterPointerSet). A regression here would read a garbage staging
            // block from address 0 and corrupt the control store.
            var station = NewStation(out RAM _);
            SendAccp(station, 4, CMWWC);   // no preceding LPARP
            Assert.That(station.ControlStoreWord(100), Is.Null,
                "CMWWC without a parameter pointer must be a no-op (control store stays unloaded)");
        }

        [Test]
        public void CsLoad_Enkick_DerivesMailboxBaseFromStartMess()
        {
            // THE FIX (Q-OCT-22): the mailbox base comes from START_MESS = control-store word
            // 026 (0x16) halfword 7, and this CPU's ext-block = header + SAMSON_CPU*256 where
            // SAMSON_CPU = word 025 (0x15) halfword 7. Load those two words via CMWWC, then
            // ENKICK, and assert the derived mailbox addresses - NOT the old 0xFFFF->0 sniff.
            var station = NewStation(out RAM ram);

            const ushort startMess = 0x8800;   // window byte offset SINTRAN patches into the CS
            const ushort samsonCpu = 0x0001;   // this CPU's number (CPUNO 1)

            // Stage 2 microwords starting at csWord 025 (0x15): word 025 = SAMSON_CPU, word 026
            // = START_MESS. Only halfword 7 of each carries the value (matches the CS read).
            const uint csWord = 0x15;          // 025 octal = 21 decimal
            ushort[] page = new ushort[16];    // 2 microwords x 8 halfwords
            page[7] = samsonCpu;               // microword 025 (0x15), halfword 7
            page[15] = startMess;              // microword 026 (0x16), halfword 7
            uint ptr = StageControlStorePage(ram, n: 2, csWord: csWord, halfwords: page);

            SendAccp(station, 4, LPARP, (byte)(ptr >> 24), (byte)(ptr >> 16), (byte)(ptr >> 8), (byte)ptr);
            SendAccp(station, 4, CMWWC);
            SendAccp(station, 4, STAMIC0);     // start the (modeled) microprogram
            SendAccp(station, 4, ENKICK);      // -> ConfigureMailboxFromControlStore()

            uint expectedHeader = MpmStart + startMess;                 // 0x428800
            uint expectedExtBlock = expectedHeader + samsonCpu * 256u;  // 0x428900
            Assert.That(station.MailboxHeaderBase, Is.EqualTo(expectedHeader),
                "mailbox header must be mpmStart + START_MESS (CS word 026 hw7)");
            Assert.That(station.ExtBlockBase, Is.EqualTo(expectedExtBlock),
                "ext-block must be header + SAMSON_CPU*256 (CS word 025 hw7)");
        }

        #region VPARP - the one ACCP command a canned answer cannot pass

        // LPARP (021B, already declared with the other command bytes above) loads the 4-byte MFbus
        // parameter-area pointer, MS byte first. VPARP (022B) must echo back the 32-bit word
        // sitting at that pointer.
        private const byte VPARP = 0x12;    // 022B verify parameter pointer

        /// <summary>Send LPARP with a 32-bit pointer, MS byte first (ND-05.020.01 5.3.11).</summary>
        private static void SendLparp(OctobusND5000Station st, byte srcOmd, uint pointer)
        {
            SendAccp(st, srcOmd, LPARP,
                (byte)(pointer >> 24), (byte)(pointer >> 16),
                (byte)(pointer >> 8), (byte)pointer);
        }

        /// <summary>The most recent outbound exchange-log line, or "" when nothing was sent.</summary>
        private static string LastOutbound(OctobusND5000Station st)
        {
            string[] log = st.SnapshotAccpExchangeLog();
            for (int i = log.Length - 1; i >= 0; i--)
            {
                if (log[i].StartsWith("OUT ")) return log[i];
            }
            return "";
        }

        /// <summary>
        /// VPARP echoes the exact 32-bit word SINTRAN wrote at the LPARP pointer.
        /// </summary>
        /// <remarks>
        /// THIS IS THE COMMAND THAT BLOCKS EVERYTHING. When it fails, SINTRAN reports
        /// "Verification of ACCP parameter pointer failed", LOCSM never runs, so the control store
        /// is never loaded, so there is no microprogram, so 3RMICV is never answered, and the
        /// monitor finally reports "ACCP was terminated; Microprogram has stopped". Four different
        /// error messages, one cause. Every ND-500 monitor command hits the CS-load gate first, so
        /// this single check gates STATUS, LOAD-SWAPPER, START-SWAPPER and LIST-SYS-P alike.
        ///
        /// THE POINTER IS A PLAIN MFbus BYTE ADDRESS - no scaling. Settled from the real ACCP
        /// firmware rather than inferred: octo.bin at 0x5FA4 does
        /// <c>move.l (0x001143AE),D0</c> then <c>jsr 0x7138</c> ("read IN from MFbus memory"), and
        /// ACCP-COMPLETE-REFERENCE.md:2150 states 0x001143AE "is the parameter pointer itself - a
        /// longword MFbus address". The earlier carve left word-vs-byte scaling OPEN; it is closed.
        ///
        /// The manual is explicit that no canned reply can pass: "Before the command is given, the
        /// ND-120 writes a 32-bit word in the parameter area. The ACCP reads and returns the word
        /// from its parameter area, and the ND-120 should then check if they are equal."
        /// It is a self-consistency check, so the value is arbitrary - which is why the test uses a
        /// pattern with all four bytes different.
        /// </remarks>
        [Test]
        public void Vparp_EchoesTheWordAtTheLparpPointer()
        {
            OctobusND5000Station station = NewStation(out RAM ram);

            const uint ptr = 0x00018000;             // the live trace value
            const uint pattern = 0xDEADBEEF;         // four distinct bytes: a byte-order slip shows

            // Write it the way the ND-100 does - big-endian halfwords through the window.
            WriteWord(ram, MpmStart + ptr, (ushort)(pattern >> 16));
            WriteWord(ram, MpmStart + ptr + 2, (ushort)(pattern & 0xFFFF));

            SendLparp(station, 4, ptr);
            SendAccp(station, 4, VPARP);

            string reply = LastOutbound(station);
            Assert.That(reply, Does.Contain("VPARP echo"),
                "VPARP must answer with a Messack echo, not silence. Log: "
                + string.Join(" | ", station.SnapshotAccpExchangeLog()));
            Assert.That(reply, Does.Contain("DE AD BE EF"),
                "the echo must carry the exact word at the pointer, MS byte first. "
                + "Actual: " + reply + " | " + station.LastVparpDebug);
        }

        /// <summary>
        /// The echo carries SINTRAN's own test pattern, with SINTRAN's own pointer, in the exact
        /// wire shape SINTRAN reads back.
        /// </summary>
        /// <remarks>
        /// The other VPARP tests use invented values (0xDEADBEEF at 0x00018000). They prove the
        /// echo follows the cell, but they cannot tell us whether the REAL exchange lines up,
        /// because every number in them is ours. This one uses only numbers carved out of SINTRAN
        /// and the manual, so a change that breaks the real handshake fails here even when the
        /// invented-value tests stay green.
        ///
        /// Where each number comes from - segment 030-S3SM5, base 40000B, addresses OCTAL:
        ///  - The CS-load sequencer at 052262 does <c>LDA 24</c> (= 115511B) then
        ///    <c>RADD CLD SA DD</c>, putting 115511B in D; 052264 <c>LDA 23</c> puts 062626B in A.
        ///    It then calls VPARP @045531.
        ///  - On return, 052270 <c>SKP IF DD EQL ST</c> requires D == 115511B and 052273
        ///    <c>SKP IF DA UEQ ST</c> requires A == 062626B. Either mismatch falls through to
        ///    052275 <c>LDA 14</c> = 002174B, the error SINTRAN prints as "Verification of ACCP
        ///    parameter pointer failed".
        ///  - A is the HIGH word, D the LOW word, so the wire value is 0x6596_9B49.
        ///    115511B is 0x9B49 - converting it as 0x9D49 makes a CORRECT echo look like a
        ///    one-bit corruption, which is a very convincing wrong answer. Keep the octal.
        ///  - 0x800 is the pointer measured live on this pack.
        ///  - The leading 0x00 is Messack. ND-05.020.01 p.125: "The first (Messack) is only a
        ///    single byte ... If a command requires a response with returned data via octobus,
        ///    this data is sent directly after Messack in the same multibyte message." SINTRAN
        ///    reads the four data bytes with 044465, which calls the word reader 044443 twice; that
        ///    reader takes a byte, shifts it left 8 and ORs the next - MS byte first.
        ///
        /// Asserting the WHOLE five-byte body rather than just the pattern is the point: an extra
        /// or missing framing byte shifts every data byte by one, and SINTRAN would then compare
        /// 0x0065 against 115511B and fail with exactly the error this test is here to prevent.
        /// </remarks>
        [Test]
        public void Vparp_EchoesSintransOwnTestPattern_InSintransOwnWireShape()
        {
            OctobusND5000Station station = NewStation(out RAM ram);

            const uint ptr = 0x00000800;                  // the pointer measured live on this pack
            const ushort high = 0x6596;                   // A = 062626B
            const ushort low = 0x9B49;                    // D = 115511B

            WriteWord(ram, MpmStart + ptr, high);
            WriteWord(ram, MpmStart + ptr + 2, low);

            SendLparp(station, 4, ptr);
            SendAccp(station, 4, VPARP);

            string reply = LastOutbound(station);
            Assert.That(reply, Does.Contain("VPARP echo"),
                "VPARP must answer with a Messack echo. Log: "
                + string.Join(" | ", station.SnapshotAccpExchangeLog()));
            Assert.That(reply, Does.Contain("00 65 96 9B 49"),
                "the reply body must be Messack(0x00) followed by the four pattern bytes, MS byte "
                + "first - anything else shifts what SINTRAN compares. Actual: "
                + reply + " | " + station.LastVparpDebug);
        }

        /// <summary>
        /// The station's published test pattern matches what SINTRAN's code actually loads.
        /// </summary>
        /// <remarks>
        /// <see cref="OctobusND5000Station.VparpTestPattern"/> drives the diagnostic that hunts the
        /// window for SINTRAN's write when the echo does not match. If that constant drifts, the
        /// hunt silently searches for a value nothing ever wrote and reports "not anywhere in the
        /// window" - a confident, wrong, and very believable negative. Pinning it to the two octal
        /// literals carved out of 052262/052264 keeps the instrument honest.
        /// </remarks>
        [Test]
        public void VparpTestPattern_MatchesTheOctalLiteralsInS3SM5()
        {
            const uint aRegister = 0x6596;   // 062626B, loaded at S3SM5 052264
            const uint dRegister = 0x9B49;   // 115511B, loaded at S3SM5 052262

            Assert.That(OctobusND5000Station.VparpTestPattern,
                Is.EqualTo((aRegister << 16) | dRegister),
                "A is the high word and D the low word - see S3SM5 052267-052273, which compares "
                + "D first and then A.");
        }

        /// <summary>
        /// A DIFFERENT word in the cell produces a different echo.
        /// </summary>
        /// <remarks>
        /// Without this the test above proves nothing: an implementation that always replied with a
        /// fixed 0xDEADBEEF would pass it. This is the discrimination check - two inputs that differ
        /// only in the thing under test must produce two different outputs, or the code never read
        /// the cell at all.
        /// </remarks>
        [Test]
        public void Vparp_EchoFollowsTheCell_NotAConstant()
        {
            OctobusND5000Station station = NewStation(out RAM ram);
            const uint ptr = 0x00018000;

            WriteWord(ram, MpmStart + ptr, 0x1234);
            WriteWord(ram, MpmStart + ptr + 2, 0x5678);
            SendLparp(station, 4, ptr);
            SendAccp(station, 4, VPARP);
            Assert.That(LastOutbound(station), Does.Contain("12 34 56 78"));

            // Same pointer, new contents - the echo must move with it.
            WriteWord(ram, MpmStart + ptr, 0xCAFE);
            WriteWord(ram, MpmStart + ptr + 2, 0xF00D);
            SendAccp(station, 4, VPARP);
            Assert.That(LastOutbound(station), Does.Contain("CA FE F0 0D"),
                "the echo is a live read of the cell, not a value cached at LPARP time");
        }

        /// <summary>
        /// A different POINTER reads a different cell - the pointer is honoured, not ignored.
        /// </summary>
        [Test]
        public void Vparp_HonoursThePointer_NotAFixedAddress()
        {
            OctobusND5000Station station = NewStation(out RAM ram);

            WriteWord(ram, MpmStart + 0x18000, 0xAAAA);
            WriteWord(ram, MpmStart + 0x18002, 0xBBBB);
            WriteWord(ram, MpmStart + 0x20000, 0xCCCC);
            WriteWord(ram, MpmStart + 0x20002, 0xDDDD);

            SendLparp(station, 4, 0x00018000);
            SendAccp(station, 4, VPARP);
            Assert.That(LastOutbound(station), Does.Contain("AA AA BB BB"));

            SendLparp(station, 4, 0x00020000);
            SendAccp(station, 4, VPARP);
            Assert.That(LastOutbound(station), Does.Contain("CC CC DD DD"),
                "a second LPARP must repoint the echo");
        }

        /// <summary>
        /// VPARP with no LPARP first answers Messnak 1 ("no parameter pointer given").
        /// </summary>
        /// <remarks>
        /// The real firmware's arm tests the pointer-set FLAG at 0x001143B2 before reading the
        /// pointer at 0x001143AE, and answers Messnak 1 when it is clear - manual 5.3.16 lists
        /// exactly Messnak -1 and 1. Replying with a stale or zero echo instead would let SINTRAN
        /// believe a pointer was accepted that never was.
        /// </remarks>
        [Test]
        public void Vparp_WithoutLparp_AnswersMessnak1()
        {
            OctobusND5000Station station = NewStation(out RAM ram);

            SendAccp(station, 4, VPARP);

            Assert.That(station.LastVparpDebug, Does.Contain("Messnak 1"),
                "no pointer loaded must be reported, not echoed as zero. Debug: "
                + station.LastVparpDebug);
        }

        #endregion VPARP
    }
}
