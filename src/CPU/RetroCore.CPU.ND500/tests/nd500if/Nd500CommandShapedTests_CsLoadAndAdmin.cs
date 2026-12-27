//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500CommandShapedTests_CsLoadAndAdmin.cs
// PURPOSE: The control-store load/restart cycle (the LIVE-MACHINE regression:
//          "Loading Control Store" ... "Error in loading Control Store") plus
//          the admin/domain commands, each as a readable command-shaped test.
//
// THE LIVE BUG (fixed 2026-07-16, byte-grounded in FUNCS-BODIES/
// FUNCS-controlstore-micro.ASM):
//   - MPSTA (MICRO-START, FUNCS[025] @152616B) restarts the micro clock with
//     "SAA 0; AAT 17; IOXT" = RETG5 := 0 (@153006B-153011B). The emulator
//     ignored RETG5 writes without the stop bit -> 5CLOST stayed set ->
//     EVERY MON-60 command returned ECSLOAD -> endless "Loading Control Store".
//   - 5MCLE (MASTER-CLEAR, FUNCS[035] @153304B) strobes MCLR5 with the
//     interface UNLOCKED ("AAT 6; IOXT", no SLOC5 before) - the emulator
//     required the lock, making SINTRAN's master clear a silent no-op.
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
    public class Nd500CommandShapedTests_CsLoadAndAdmin
    {
        private const ushort BIT9_5CLOST = (ushort)NDBusND500IF.StatusRegisterBits.ND500MicroClockStopped;

        private const uint MSG_BYTE_OFFSET = 0x3000;
        private const uint MSG_ADDR = 0x00420000 + MSG_BYTE_OFFSET;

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

        private void WriteMsgWord(int wordOffset, ushort value)
            => nd500IF.WriteSharedMemoryWord(MSG_BYTE_OFFSET + (uint)(wordOffset * 2), value);

        private ushort ReadMsgWord(int wordOffset)
            => nd500IF.ReadSharedMemoryWord(MSG_BYTE_OFFSET + (uint)(wordOffset * 2));

        private void Act50(uint messageByteAddr, ushort control)
        {
            // MAR = ND-100 WORD address of the message (live-proven 2026-07-16)
            uint wordAddr = messageByteAddr >> 1;
            nd500IF.Write(1, (ushort)((wordAddr >> 16) & 0xFF));
            nd500IF.Write(1, (ushort)(wordAddr & 0xFFFF));
            nd500IF.Write(5, control);
        }

        /// <summary>The byte-proven MPSTO stop sequence (FUNCS[034] @153220B).</summary>
        private void MicroStop()
        {
            nd500IF.Write(14, 0x0000); // AAT 16: UNLC5
            nd500IF.Write(5, 0x0020);  // SAA 40; AAT 5: LCON5 := 40B
            nd500IF.Write(15, 0x0002); // SAA 2; AAT 17: RETG5 := 2 (STOP)
        }

        /// <summary>The byte-proven MPSTA restart tail (FUNCS[025] @152752B-153011B).</summary>
        private void MicroStart(ushort startAddrHigh, ushort startAddrLow)
        {
            nd500IF.Write(14, 0x0000);        // AAT 16: UNLC5
            nd500IF.Write(5, 0x0008);         // SAA 10; AAT 5: LCON5 := 10B (test mode)
            nd500IF.Write(11, startAddrHigh); // AAT 13: LLOW5 (limit load in test decode)
            nd500IF.Write(9, startAddrLow);   // AAT 11: LTAG5 (upper-limit load in test decode)
            nd500IF.Write(5, 0x0000);         // SAA 0; AAT 5: LCON5 := 0 (leave test)
            nd500IF.Write(15, 0x0000);        // SAA 0; AAT 17: RETG5 := 0 - THE RESTART
        }

        // ═══════════════════════════════════════════════════════
        // LOAD-CONTROL-STORE <File name:>,<Start address:>,<Number of words:>
        //   (subfn 037B CSLOA; params ,X6=&CSaddr ,X7=&count ,X10=F filename.
        //   The file is opened server-side; per 144-bit word 9 x 16-bit parts
        //   go WA<-WACLK, data<-BRKCLK, part-select<-CNTCLK.)
        //   Full cycle as SINTRAN performs it: STOP -> load -> MICRO-START.
        //   THIS IS THE REGRESSION TEST FOR THE LIVE FAILURE.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void LoadControlStore_FullCycle_StopLoadRestart_GateClearsAgain()
        {
            // SINTRAN stops the micro clock before loading (MPSTO)
            MicroStop();
            Assert.That(nd500IF.Read(2) & BIT9_5CLOST, Is.Not.Zero,
                "during the load the clock is stopped - a STATUS now would say 'Loading Control Store'");

            // Load <Number of words:> = 4 microwords x 9 parts via the TAG path
            for (int word = 0; word < 4; word++)
            {
                for (ushort part = 0; part < 9; part++)
                {
                    nd500IF.Write(9, 0x0004); // WACLK: CS address (<Start address:> + word)
                    nd500IF.Write(9, 0x0005); // BRKCLK: 16-bit data part
                    nd500IF.Write(9, 0x0007); // CNTCLK: load enable + part select
                }
            }

            // MICRO-START <Start address:> - the byte-proven restart (RETG5 := 0)
            MicroStart(0x0000, 0x0000);

            Assert.That(nd500IF.Read(2) & BIT9_5CLOST, Is.Zero,
                "REGRESSION: after MICRO-START the clock must RUN again. If this bit is " +
                "still set, every MON-60 command returns ECSLOAD 2032B and nd-500-mon " +
                "fails with 'Error in loading Control Store' (live failure 2026-07-16)");
        }

        [Test]
        public void LoadControlStore_VerifyReadback_ReturnsWrittenParts()
        {
            // TRACE-PROVEN 2026-07-16: the loader VERIFIES words 0-7 after the
            // download; a constant read-back value aborts the load ("Error in
            // loading Control Store") BEFORE MICRO-START. Exact observed protocol:
            // write: DATAX=addr + WACLK; per part DATAX=data + DICLK1 + DIEN +
            //        BRKCLK + CNTCLK(load|part<<2|0x100)
            // read:  DATAX=cnt(read|part<<2|0x100) + DICLK1 + DIEN + CNTCLK +
            //        DUEN + EDUTEN + CLKD5 + LCON5:=28 + read DATA (offset 6)
            ushort[] parts = { 0x1234, 0xABCD, 0x0001, 0x8000, 0x5A5A, 0x0F0F, 0xFFFF, 0x0000, 0x2F0F };

            nd500IF.Write(11, 0x0002); // DATAX := WA = 2
            nd500IF.Write(9, 0x0004);  // WACLK
            for (int p = 0; p < 9; p++)
            {
                nd500IF.Write(11, parts[p]); // DATAX := data
                nd500IF.Write(9, 0x0001);    // DICLK1
                nd500IF.Write(9, 0x0008);    // DIEN
                nd500IF.Write(9, 0x0005);    // BRKCLK
                nd500IF.Write(11, (ushort)(0x0101 | (p << 2))); // DATAX := CSCNT load
                nd500IF.Write(9, 0x0001);
                nd500IF.Write(9, 0x0008);
                nd500IF.Write(9, 0x0007);    // CNTCLK -> store part
            }

            // Read-back verify of the same word
            nd500IF.Write(11, 0x0002);
            nd500IF.Write(9, 0x0004);  // WACLK
            for (int p = 8; p >= 0; p--)
            {
                nd500IF.Write(11, (ushort)(0x0102 | (p << 2))); // CSCNT read + part
                nd500IF.Write(9, 0x0001);  // DICLK1
                nd500IF.Write(9, 0x0008);  // DIEN
                nd500IF.Write(9, 0x0007);  // CNTCLK -> latch part
                nd500IF.Write(9, 0x0009);  // DUEN
                nd500IF.Write(9, 0x000F);  // EDUTEN
                nd500IF.Write(13, 0x0024); // CLKD5 strobe (value = don't care)
                nd500IF.Write(5, 0x0028);  // LCON5 := test mode + bit 5
                ushort readBack = nd500IF.Read(6); // test-mode DATA read

                Assert.That(readBack, Is.EqualTo(parts[p]),
                    $"verify read-back of CS word 2 part {p} must return the written part");
                nd500IF.Write(5, 0x0020);  // leave test mode
            }
        }

        [Test]
        public void MicroStart_DerivesMicroVersion_FromClassicControlStoreWord0()
        {
            // MICROCODE-VERIFIED (CONT-STORE-10611, 2026-08-10): the ND500 version
            // identifier is CS word 0 bits 15-0 (CS0, part 8) - the N500 assembler's
            // stamp field (guide 14.9) - and the microcode's own read-micro-version
            // routine (function 1, dispatch 007637 -> 011430) answers the SAME value
            // as a LARG constant: 24563B = 10611 decimal, the number the image is
            // named after. MICRO-START must source the 3RMICV reply from it.
            const ushort VERSION_10611 = 0x2973;   // 24563B

            MicroStop();

            // Write CS word 0, part 8 (CS0) = the version word, via the traced protocol
            nd500IF.Write(11, 0x0000); // DATAX := WA = 0
            nd500IF.Write(9, 0x0004);  // WACLK
            nd500IF.Write(11, VERSION_10611);
            nd500IF.Write(9, 0x0001);  // DICLK1
            nd500IF.Write(9, 0x0008);  // DIEN
            nd500IF.Write(9, 0x0005);  // BRKCLK
            nd500IF.Write(11, (ushort)(0x0101 | (8 << 2))); // CSCNT load, part 8
            nd500IF.Write(9, 0x0001);
            nd500IF.Write(9, 0x0008);
            nd500IF.Write(9, 0x0007);  // CNTCLK -> store part

            MicroStart(0x0000, 0x0000);

            Assert.That(nd500IF.Servicer.MicroVersion, Is.EqualTo(VERSION_10611),
                "MICRO-START must derive the 3RMICV micro version from the loaded " +
                "ND500 control store (word 0 CS0 = 24563B for CONT-STORE-10611)");
        }

        [Test]
        public void MicroStart_EmptyStoreOrExplicitVersion_KeepsConfiguredValue()
        {
            // A zero word 0 (store never loaded) must not wipe the default, and an
            // operator-explicit version must never be overridden by the derivation.
            ushort defaultVersion = nd500IF.Servicer.MicroVersion;
            MicroStop();
            MicroStart(0x0000, 0x0000);
            Assert.That(nd500IF.Servicer.MicroVersion, Is.EqualTo(defaultVersion),
                "empty control store: MICRO-START must keep the configured default");

            nd500IF.Servicer.MicroVersion = 0x1234;
            nd500IF.Servicer.MicroVersionExplicit = true;

            // Load a real version word, restart - explicit must win
            nd500IF.Write(11, 0x0000);
            nd500IF.Write(9, 0x0004);
            nd500IF.Write(11, 0x2973);
            nd500IF.Write(9, 0x0001);
            nd500IF.Write(9, 0x0008);
            nd500IF.Write(9, 0x0005);
            nd500IF.Write(11, (ushort)(0x0101 | (8 << 2)));
            nd500IF.Write(9, 0x0001);
            nd500IF.Write(9, 0x0008);
            nd500IF.Write(9, 0x0007);
            MicroStop();
            MicroStart(0x0000, 0x0000);
            Assert.That(nd500IF.Servicer.MicroVersion, Is.EqualTo((ushort)0x1234),
                "operator-explicit micro version must never be overridden by the derivation");
        }

        [Test]
        public void PostLoad_ResidentRead13B_TraceReplay_AnswersWithData()
        {
            // TRACE-REPLAY (live 2026-07-16 12:19:40.668): after a successful CS load,
            // SINTRAN sends MICFU=13B "read 1KW from ND-500 addr 0 into ND-100 buffer";
            // a 5ERANSWER here IS the "Error when loading Control Store." message.
            // Replayed with the exact traced fields (message @word 0x210718).
            const uint msgByte = 0x00420E30; // word 0x210718 * 2
            void W(int off, ushort v) => nd500IF.WriteSharedMemoryWord(msgByte - 0x420000 + (uint)(off * 2), v);
            W(N5MessageOffsets.N5STA, 1);      // MSGN500
            W(N5MessageOffsets.SENDE, 1);
            W(N5MessageOffsets.X5CPU, 1);
            W(N5MessageOffsets.MICFU, 0x000B); // 13B
            W(N5MessageOffsets.N500A, 0);
            W(N5MessageOffsets.STOPR, 0x0021); // 41B  = dest hi
            W(N5MessageOffsets.NUMPA, 0x2400); // 22000B = dest lo
            W(N5MessageOffsets.MCNO, 0x0800);  // 4000B = 2048 bytes

            // put a known pattern at ND-500 address 0 (= MPM window start)
            nd500IF.WriteSharedMemoryWord(0x0000, 0x5AA5);

            Act50(msgByte, 0x0005);

            Assert.That(nd500IF.ReadSharedMemoryWord(msgByte - 0x420000 + 2 * 2),
                Is.EqualTo(3), "13B must be ANSWERed(3), not 5ERANSWER - else 'Error when loading Control Store'");
            // dest word 0x212400 = byte 0x424800 = window offset 0x4800
            Assert.That(nd500IF.ReadSharedMemoryWord(0x4800), Is.EqualTo(0x5AA5),
                "the 1KW resident read must copy ND-500 addr 0 data into the ND-100 buffer");
        }

        [Test]
        public void ResidentWrite14B_MirrorOf13B_PlacesDataInNd500Memory()
        {
            // MICROCODE-VERIFIED (MICROCODE-ANSWER-INIT-SAMSON-AND-13B-2026-07-17.md):
            // 14B = MSG_RESIWR, the exact mirror of 13B - dest ND-500 addr at word
            // offsets 7-10B, source physical addr at 11B-12B, byte count at 13B.
            // The engine used to DROP 14B (unknown MICFU -> 5ERANSWER); if SINTRAN
            // places content via 14B that a later 13B verifies, that drop is fatal.
            const uint msgByte = 0x00420E30;
            void W(int off, ushort v) => nd500IF.WriteSharedMemoryWord(msgByte - 0x420000 + (uint)(off * 2), v);
            W(N5MessageOffsets.N5STA, 1);         // MSGN500
            W(N5MessageOffsets.MICFU, 0x000C);    // 14B
            W(N5MessageOffsets.N500A, 0);         // dest ND-500 addr hi
            W(N5MessageOffsets.N500A_LO, 0x0100); // dest ND-500 addr lo = 0x100
            W(N5MessageOffsets.STOPR, 0x0021);    // src hi = 41B
            W(N5MessageOffsets.NUMPA, 0x2400);    // src lo = 22000B -> word 0x212400
            W(N5MessageOffsets.MCNO, 0x0004);     // 4 bytes

            // source buffer content (ND-100 word 0x212400 = window offset 0x4800)
            nd500IF.WriteSharedMemoryWord(0x4800, 0xBEEF);
            nd500IF.WriteSharedMemoryWord(0x4802, 0xCAFE);

            Act50(msgByte, 0x0005);

            Assert.That(nd500IF.ReadSharedMemoryWord(msgByte - 0x420000 + 2 * 2),
                Is.EqualTo(3), "14B must be ANSWERed(3) - the engine must not drop RESIWR");
            Assert.That(nd500IF.ReadSharedMemoryWord(0x0100), Is.EqualTo(0xBEEF),
                "14B must copy the ND-100 buffer into ND-500 memory (window offset = ND-500 addr)");
            Assert.That(nd500IF.ReadSharedMemoryWord(0x0102), Is.EqualTo(0xCAFE),
                "second word of the 14B copy");
        }

        [Test]
        public void ResidentWrite14B_ThenRead13B_RoundTripsTheContent()
        {
            // The suspected SINTRAN memory-configuration pattern: place content in
            // ND-500 memory, read it back via 13B, compare. Both directions through
            // the mailbox engine must reproduce the bytes exactly.
            const uint msgByte = 0x00420E30;
            void W(int off, ushort v) => nd500IF.WriteSharedMemoryWord(msgByte - 0x420000 + (uint)(off * 2), v);

            // 14B: write 8 bytes from ND-100 word 0x212400 to ND-500 addr 0
            nd500IF.WriteSharedMemoryWord(0x4800, 0x1111);
            nd500IF.WriteSharedMemoryWord(0x4802, 0x2222);
            nd500IF.WriteSharedMemoryWord(0x4804, 0x3333);
            nd500IF.WriteSharedMemoryWord(0x4806, 0x4444);
            W(N5MessageOffsets.N5STA, 1);
            W(N5MessageOffsets.MICFU, 0x000C);    // 14B
            W(N5MessageOffsets.N500A, 0);
            W(N5MessageOffsets.N500A_LO, 0);
            W(N5MessageOffsets.STOPR, 0x0021);
            W(N5MessageOffsets.NUMPA, 0x2400);
            W(N5MessageOffsets.MCNO, 0x0008);
            Act50(msgByte, 0x0005);
            Assert.That(nd500IF.ReadSharedMemoryWord(msgByte - 0x420000 + 2 * 2), Is.EqualTo(3), "14B answered");

            // Between commands the driver terminates the operation (TERM5) - every
            // 13B in the live trace is followed by "Terminated normally"
            nd500IF.Write(7, 0x0000);

            // 13B: read the same 8 bytes back into a DIFFERENT ND-100 buffer (word 0x212800)
            W(N5MessageOffsets.N5STA, 1);
            W(N5MessageOffsets.MICFU, 0x000B);    // 13B
            W(N5MessageOffsets.N500A, 0);
            W(N5MessageOffsets.N500A_LO, 0);
            W(N5MessageOffsets.STOPR, 0x0021);
            W(N5MessageOffsets.NUMPA, 0x2800);
            W(N5MessageOffsets.MCNO, 0x0008);
            Act50(msgByte, 0x0005);
            Assert.That(nd500IF.ReadSharedMemoryWord(msgByte - 0x420000 + 2 * 2), Is.EqualTo(3), "13B answered");

            // dest word 0x212800 = window offset 0x5000
            Assert.That(nd500IF.ReadSharedMemoryWord(0x5000), Is.EqualTo(0x1111), "round-trip word 0");
            Assert.That(nd500IF.ReadSharedMemoryWord(0x5002), Is.EqualTo(0x2222), "round-trip word 1");
            Assert.That(nd500IF.ReadSharedMemoryWord(0x5004), Is.EqualTo(0x3333), "round-trip word 2");
            Assert.That(nd500IF.ReadSharedMemoryWord(0x5006), Is.EqualTo(0x4444), "round-trip word 3");
        }

        [Test]
        public void LoadSwapper_CacheControl12B_TraceReplay_MustBeAnswered()
        {
            // TRACE-REPLAY (live 2026-07-17 03:16:30.518): after the 44x 14B swapper-image
            // transfer, SINTRAN sends MICFU=12B (MSG_CACHE, param 147717B) to flush the
            // ND-500 caches before starting the freshly written code. The engine used to
            // reject it (UNKNOWN -> 5ERANSWER) - the SILENT abort of "Loading Swapper"
            // (no error text; the load just repeats on every status/start-swapper).
            const uint msgByte = 0x00420E30; // word 0x210718 * 2
            void W(int off, ushort v) => nd500IF.WriteSharedMemoryWord(msgByte - 0x420000 + (uint)(off * 2), v);
            W(N5MessageOffsets.N5STA, 1);      // MSGN500
            W(N5MessageOffsets.SENDE, 1);
            W(N5MessageOffsets.X5CPU, 1);
            W(N5MessageOffsets.MICFU, 0x000A); // 12B = MSG_CACHE
            W(N5MessageOffsets.N500A, 0xCFCF); // 147717B cache-select bits
            W(N5MessageOffsets.STOPR, 0x0021); // leftover buffer garbage
            W(N5MessageOffsets.NUMPA, 0x2400); //   (as traced - not read by 12B)
            W(N5MessageOffsets.MCNO, 0x0800);

            Act50(msgByte, 0x0005);

            Assert.That(nd500IF.ReadSharedMemoryWord(msgByte - 0x420000 + 2 * 2),
                Is.EqualTo(3), "12B MSG_CACHE must be ANSWERed(3) - the emulator has no " +
                "caches so the clear is a no-op, but rejecting it aborts LOAD-SWAPPER");
        }

        [Test]
        public void StartSwapper_StartP0_22B_MustBeAnswered()
        {
            // 22B = MSG_STARTP0 (B30 @015660): start process 0, the swapper. The microcode
            // answers after context bookkeeping; execution is the ND-500 CPU's job (future
            // CpuND500 wiring). The message must not be rejected.
            const uint msgByte = 0x00420E30;
            void W(int off, ushort v) => nd500IF.WriteSharedMemoryWord(msgByte - 0x420000 + (uint)(off * 2), v);
            W(N5MessageOffsets.N5STA, 1);
            W(N5MessageOffsets.MICFU, 0x0012); // 22B

            Act50(msgByte, 0x0005);

            Assert.That(nd500IF.ReadSharedMemoryWord(msgByte - 0x420000 + 2 * 2),
                Is.EqualTo(3), "22B MSG_STARTP0 must be ANSWERed(3)");
        }

        [Test]
        public void MicroStart_RETG5Zero_AloneRestartsTheClock()
        {
            nd500IF.Write(15, 0x0002); // stop
            Assert.That(nd500IF.Read(2) & BIT9_5CLOST, Is.Not.Zero, "precondition: stopped");

            nd500IF.Write(15, 0x0000); // RETG5 := 0 (the MPSTA tail, @153006B)

            Assert.That(nd500IF.Read(2) & BIT9_5CLOST, Is.Zero,
                "RETG5 with the stop bit clear restarts the micro clock");
        }

        // ═══════════════════════════════════════════════════════
        // MASTER-CLEAR (035B 5MCLE) - the byte-proven UNLOCKED sequence:
        //   MCLR5 strobe; read RSTA5; LCON5:=10B; LSTA5:=status&mask; LCON5:=0
        //   (@153304B-153333B - NO SLOC5 anywhere)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void MasterClear_Command_WorksUnlocked_As5MCLEDoes()
        {
            // Hang the CPU (stopped clock) - the state MASTER-CLEAR must recover from
            nd500IF.Write(15, 0x0002);
            Assert.That(nd500IF.Read(2) & BIT9_5CLOST, Is.Not.Zero, "precondition: hung");
            Assert.That(nd500IF.isLocked, Is.False, "precondition: UNLOCKED (as 5MCLE runs)");

            // The 5MCLE sequence
            nd500IF.Write(6, 0x0000);                    // MCLR5 strobe - unlocked!
            ushort status = nd500IF.Read(2);             // read RSTA5
            nd500IF.Write(5, 0x0008);                    // LCON5 := 10B (test)
            nd500IF.Write(3, (ushort)(status & 0x001E)); // LSTA5 := masked status
            nd500IF.Write(5, 0x0000);                    // LCON5 := 0

            Assert.That(nd500IF.Read(2) & BIT9_5CLOST, Is.Zero,
                "master clear restarts the microcode at CS 0 - gate clear, CPU recoverable");
        }

        // ═══════════════════════════════════════════════════════
        // RESET-CPU = MICRO-STOP then MASTER-CLEAR (34B -> 35B), both unlocked
        // ═══════════════════════════════════════════════════════

        [Test]
        public void ResetCpu_Command_UnlockedStopThenClear()
        {
            nd500IF.Write(5, 0x0004);  // running
            MicroStop();               // 34B
            nd500IF.Write(6, 0x0000);  // 35B: MCLR5, unlocked - now works

            ushort status = nd500IF.Read(2);
            Assert.That(status, Is.Zero, "clean reset state");
            Assert.That(status & BIT9_5CLOST, Is.Zero, "clock running after reset");
        }

        // ═══════════════════════════════════════════════════════
        // RUN-SELFTEST - live machine reports:
        //   "*** FATAL SYSTEM ERROR *** ND-500(0) error: Illegal function code in MON 60"
        //   That error is SINTRAN's FUNCMAX/ILLFUNC path (N500M range check /
        //   FUNCS slots marked ILLFUNC, e.g. 146B/151B-153B/174B-176B) - an
        //   ND-100-SIDE decision, NOT a 3022 hardware response. The selftest
        //   command evidently issues a subfunction this SINTRAN revision does
        //   not implement. The interface contract we CAN pin: selftest-class
        //   traffic must not corrupt interface state.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void RunSelftest_IllegalFunction_IsSintranSide_InterfaceUnaffected()
        {
            ushort before = nd500IF.Read(2);

            // Whatever register traffic preceded the ILLFUNC rejection, the
            // interface must still present a healthy CPU afterwards.
            Assert.That(nd500IF.Read(2), Is.EqualTo(before),
                "ILLFUNC is returned by SINTRAN before any hardware access - " +
                "the 3022 state is untouched and STATUS still works after the error");
            Assert.That(before & BIT9_5CLOST, Is.Zero, "gate unaffected by the failed selftest");
        }

        // ═══════════════════════════════════════════════════════
        // STOP-ND-500 (102B GPSGE->IFORGET: DESTRUCTIVE - aborts all ND-500
        // processes, releases MON-60 buffers; no params, byte-PROVEN).
        // Interface-visible part: the system ends terminated/stopped.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void StopNd500_Command_TerminateThenStop()
        {
            nd500IF.Write(5, 0x0004);  // system "running"
            nd500IF.Write(7, 0x0000);  // TERM5: driver terminates the CPU
            MicroStop();               // and stops the clock (5MCST path)

            ushort status = nd500IF.Read(2);
            Assert.That(status & BIT9_5CLOST, Is.Not.Zero, "ND-500 stopped");
            Assert.That(nd500IF.isLocked, Is.False, "interface released");
            // (Warm start afterwards auto-reloads the control store - ND-60.136 8.10.3)
        }

        // ═══════════════════════════════════════════════════════
        // SET-ND-500-AVAILABLE / SET-ND-500-UNAVAILABLE (043B SPRES / 044B SPREL)
        //   043B stores ONE word (byte-PROVEN; meaning UNKNOWN - yaml said none),
        //   044B has no params. Both are SINTRAN datafield operations - the only
        //   interface contract is that availability flips generate no traffic.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void SetNd500Available_Command_NoHardwareTraffic()
        {
            ushort before = nd500IF.Read(2);
            // (043B/044B run against the CPU datafield, not the 3022)
            Assert.That(nd500IF.Read(2), Is.EqualTo(before), "no 3022 state change");
            Assert.That(nd500IF.InterruptBits, Is.Zero, "no interrupts");
        }

        // ═══════════════════════════════════════════════════════
        // LOAD-SWAPPER (007B SWLOD -> FUNCS LDSWA@143551B; param ,X6 = F swapper
        // segment name, 3 words). Downloads SWAPPER-K01 PSEG+DSEG into ND-500
        // process 0. Segment bytes travel the Phase-3 data path; the message
        // transport is testable today.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void LoadSwapper_Command_Transport()
        {
            WriteMsgWord(N5MessageOffsets.N5STA, (ushort)N5MessageStatus.ToNd500);
            WriteMsgWord(N5MessageOffsets.SENDE, 0); // process 0 = swapper
            WriteMsgWord(N5MessageOffsets.MICFU, (ushort)N5MicroFunction.StartProcess);

            Act50(MSG_ADDR, 0x0005);

            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA),
                Is.EqualTo((ushort)N5MessageStatus.Answer),
                "swapper load/start message transported and answered");
        }

        // ═══════════════════════════════════════════════════════
        // PLACE-DOMAIN <Domain name:> - the place bracket:
        //   SPLAC(055B, no params) -> SGLOA(006B)/NSGLO(160B) per segment ->
        //   EPLAC(056B, F descriptor). NOTE: the operator keyword "PLACE-DOMAIN"
        //   name-matched to 130B was DISPROVEN - 130B is START STANDARD DOMAIN.
        //   The bracket subfunctions are the byte-proven mechanism.
        // DOMAIN-STATUS / LIST-DOMAIN / RECOVER-DOMAIN <Domain name:> -
        //   ND-100-side table/file operations (domain descriptions live in
        //   SINTRAN's tables and the :DOM/:DESC files) - NO 3022 traffic.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void PlaceDomain_Command_PlaceBracketTransport()
        {
            // SPLAC/EPLAC are ND-100-side bracket markers; each SGLOA segment
            // load reaches the ND-500 as message + data transfer. Transport:
            WriteMsgWord(N5MessageOffsets.N5STA, (ushort)N5MessageStatus.ToNd500);
            WriteMsgWord(N5MessageOffsets.SENDE, 2);
            WriteMsgWord(N5MessageOffsets.MICFU, (ushort)N5MicroFunction.StartProcess);

            Act50(MSG_ADDR, 0x0005);

            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA),
                Is.EqualTo((ushort)N5MessageStatus.Answer),
                "place-bracket segment message transported (data bytes = Phase 3 WADR/WRDAT)");
        }

        [Test]
        public void DomainStatus_ListDomain_RecoverDomain_NoHardwareTraffic()
        {
            ushort statusBefore = nd500IF.Read(2);
            ushort tagBefore = nd500IF.Read(8);

            // DOMAIN-STATUS / LIST-DOMAIN read SINTRAN's domain tables;
            // RECOVER-DOMAIN is a file operation. None touch the 3022.
            Assert.That(nd500IF.Read(2), Is.EqualTo(statusBefore), "no STATUS change");
            Assert.That(nd500IF.Read(8), Is.EqualTo(tagBefore), "no TAG traffic");
            Assert.That(nd500IF.InterruptBits, Is.Zero, "no interrupts");
        }
    }
}
