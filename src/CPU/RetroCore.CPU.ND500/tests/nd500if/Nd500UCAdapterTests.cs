//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500UCAdapterTests.cs
// PURPOSE: Milestone 4 of the microword ND-500 engine - the CpuND500UCAdapter
//          that puts the REAL CONT-STORE-10611 microcode behind the emulated
//          3022 (NDBusND500IF). The test code plays SINTRAN's driver at the IOX
//          register level (LMAR5 MS-first, LCON5 ACT50, RSTA5 polls, TERM5,
//          MCLR5, RETG5); the microword engine plays the ND-500.
//
// Carved oracle (the protocol facts every assertion pins):
//   ND500-5015-MICROCODE-INTEGRATION.md sections 3-9 + the 2026-08-11 carve:
//   - STATUS busy (bit 2) OR'd in BEFORE the TAG 5 reset-activate;
//   - TAG 5 drops the CONTROL activate condition ONLY - the interface lock
//     stays up through the whole queue walk (NO UNLOCK on the mailbox path);
//   - ND-100 word 0 is a LIVE cell: X5CPU written at each header fetch, the
//     177777 end marker at the queue-empty exit;
//   - queue-empty exit: busy cleared THEN finished set, TWO separate STATUS
//     writes; completion latches level 12 (gated by CONTROL bit 0);
//   - the lock drops only via TERM5/UNLC5 (or terminate/power-fail UNLOCK).
// ============================================================================

using System.Collections.Generic;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus;
using RetroCore.CPU.Microcode.ND500UC;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("Microword")]
    public class Nd500UCAdapterTests
    {
        // Mailbox inside the MPM window so the engine's TAG 6/7 DMA and the test
        // see the same RAM (same placement as Nd500CommandShapedTests).
        private const uint MSG_BYTE_OFFSET = 0x1000;                 // offset inside the MPM window
        private const uint MSG_ADDR = 0x00420000 + MSG_BYTE_OFFSET;  // ND-100 byte address
        private const uint MSG_WORD = MSG_ADDR >> 1;                 // the MAR value (word address)

        // 3022 STATUS bits under test.
        private const ushort BIT2_BUSY = (ushort)NDBusND500IF.StatusRegisterBits.ND500Busy;
        private const ushort BIT3_FINISHED = (ushort)NDBusND500IF.StatusRegisterBits.ND500Finished;
        private const ushort BIT5_5ILOCK = (ushort)NDBusND500IF.StatusRegisterBits.InterfaceLocked;
        private const ushort BIT9_5CLOST = (ushort)NDBusND500IF.StatusRegisterBits.ND500MicroClockStopped;

        // CONT-STORE-10611's version identifier: 24563B = "10611" (CS word 0
        // bits 15-0) - the fn-1 (3RMICV) answer value, package-test-pinned.
        private const ushort MICRO_VERSION = 0x2973;

        private NDBusND500IF nd500IF;
        private CpuND500UCAdapter adapter;

        [SetUp]
        public void Setup()
        {
            nd500IF = new NDBusND500IF(thumbwheel: 0);

            // The engine executes the REAL control store (PACKED18, parity-checked
            // at load; the image is in the test data folder).
            ControlStore cs = new ControlStore();
            cs.LoadImage(TestDataFiles.Require("Nd500Microcode", "CONT-STORE-10611.DATA"));
            adapter = nd500IF.AttachMicrowordCpu(new CpuND500UC(cs));
        }

        [TearDown]
        public void TearDown()
        {
            adapter = null;
            nd500IF = null;
        }

        // ─────────────────────────────────────────────────────────
        // Helpers (the SINTRAN-driver side, IOX register level)
        // ─────────────────────────────────────────────────────────

        /// <summary>Write one message word (word offset per N5MessageOffsets).</summary>
        private void WriteMsgWord(int wordOffset, ushort value)
            => nd500IF.WriteSharedMemoryWord(MSG_BYTE_OFFSET + (uint)(wordOffset * 2), value);

        /// <summary>Read one message word back.</summary>
        private ushort ReadMsgWord(int wordOffset)
            => nd500IF.ReadSharedMemoryWord(MSG_BYTE_OFFSET + (uint)(wordOffset * 2));

        /// <summary>
        /// Stage a single end-of-chain message: link = -1 (32-bit, both halves),
        /// N5STA = 1 (MSGN500), the given MICFU, answer slot clean.
        /// </summary>
        private void BuildMessage(ushort micfu, ushort x5cpu = 0x1234)
        {
            WriteMsgWord(0, 0xFFFF);                                  // link MOST = -1
            WriteMsgWord(1, 0xFFFF);                                  // link LEAST
            WriteMsgWord(N5MessageOffsets.N5STA, (ushort)N5MessageStatus.ToNd500);
            WriteMsgWord(N5MessageOffsets.SENDE, 0xFFFF);             // watchdog sender = -1
            WriteMsgWord(N5MessageOffsets.X5CPU, x5cpu);              // observable at ND-100 word 0
            WriteMsgWord(N5MessageOffsets.X5ACT, 0);
            WriteMsgWord(N5MessageOffsets.MICFU, micfu);
            WriteMsgWord(7, 0);                                       // N500A answer slot
        }

        /// <summary>
        /// The byte-verified ACT50 activation: MAR MS-first (two LMAR5 writes),
        /// then LCON5. Control 5 = activate (bit 2) + interrupt enable (bit 0).
        /// </summary>
        private void Activate(ushort control)
        {
            nd500IF.Write(1, (ushort)((MSG_WORD >> 16) & 0xFF));      // LMAR5 MS (bank)
            nd500IF.Write(1, (ushort)(MSG_WORD & 0xFFFF));            // LMAR5 LS
            nd500IF.Write(5, control);                                // LCON5
        }

        /// <summary>
        /// Activates the ND-500 and gives the card 1000 clocks, 2 ms: more than any message in these tests needs.
        /// </summary>
        private void Act50(ushort control = 0x0005)
        {
            Activate(control);
            for (int i = 0; i < 1000; i++)
            {
                nd500IF.Clock();
            }
        }

        /// <summary>
        /// First trace index at or after <paramref name="from"/> matching the
        /// operation (and optionally value/address); -1 if none. Plain loop.
        /// </summary>
        private static int IndexOf(List<Nd3022TraceEntry> trace, int from, Nd3022Op op,
                                   bool matchValue = false, ushort value = 0,
                                   bool matchAddress = false, uint address = 0)
        {
            for (int i = from; i < trace.Count; i++)
            {
                if (trace[i].Op != op)
                {
                    continue;
                }
                if (matchValue && trace[i].Value != value)
                {
                    continue;
                }
                if (matchAddress && trace[i].Address != address)
                {
                    continue;
                }
                return i;
            }
            return -1;
        }

        // ═══════════════════════════════════════════════════════
        // (a) Power-on: attach -> real init path -> IDLE, carved
        //     power-on STATUS at the interface
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// The IDLE window constants must describe the image that is actually loaded.
        /// </summary>
        /// <remarks>
        /// <para>Plan item 10.2. <c>IdleLow</c>/<c>IdleHigh</c> define "the engine is done" for
        /// every activate, and were two hardcoded addresses pinned only by tests that would still
        /// pass if the window pointed at the wrong words - a different control-store image would
        /// silently make every activate look like a hang, or make an unrelated range read as idle.
        /// This asserts the structural fact the window depends on.</para>
        /// <para>In CONT-STORE-10611 the loop is <c>011014</c> (head, trap system on) and
        /// <c>011015</c>, which carries <c>F,JMP ADDR=011014</c> - the back-edge. If the word after
        /// the head does not branch to the head, the window is not a loop and the constants are
        /// describing some other image.</para>
        /// </remarks>
        [Test]
        public void IdleWindow_IsAnActualLoopInTheLoadedImage()
        {
            Assert.That(adapter.ControlStoreLoaded, Is.True, "the real image is loaded in Setup");

            Assert.That(adapter.IdleWindowMatchesImage, Is.True,
                "the word after IdleLow must branch back to IdleLow - otherwise the IDLE window "
                + "is not the microcode's activate poll and every 'reached idle' result is noise");

            // State the back-edge directly too, so a failure says WHICH address is wrong rather
            // than only that the property went false.
            Assert.That(adapter.Cpu.Cache.Words[CpuND500UCAdapter.IdleLow + 1].CsaAddress,
                Is.EqualTo(CpuND500UCAdapter.IdleLow),
                "011015B's F,JMP target must be 011014B");

            // And pin the octal the comments quote, so the constants cannot drift from the prose.
            Assert.That(CpuND500UCAdapter.IdleLow, Is.EqualTo(System.Convert.ToInt32("11014", 8)));
            Assert.That(CpuND500UCAdapter.IdleHigh, Is.EqualTo(System.Convert.ToInt32("11021", 8)));
        }

        [Test]
        public void PowerOn_InitPath_ReachesIdle_InterfaceStatusReady()
        {
            // AttachMicrowordCpu already ran the init path (Setup).
            Assert.That(adapter.LastRunReachedIdle, Is.True, "init path must reach the IDLE loop");
            Assert.That(adapter.EngineIdle, Is.True, "microprogram counter parked in 011014-011021B");
            Assert.That(adapter.Cpu.TickCount, Is.EqualTo(63),
                "the real init path is exactly 63 microwords from CS 0 to the first IDLE word (TICK-MODEL trace; " +
                "was 61 before milestone 5 made the EX,SHR cache-config value real - the D-cache clear strobes " +
                "010320-010321B now execute like their I-side twins)");

            // The carved power-on gate: idle STATUS must read 0 - 5CLOST clear
            // (control store loaded, clock running), not locked, not busy, no
            // finished, no error bits. Anything else hangs SINTRAN's MON-60
            // gateway in "Loading Control Store" (ECSLOAD retry).
            Assert.That(nd500IF.Read(2), Is.Zero, "idle RSTA5 must read 0");

            // RSTA5 polls are side-effect free and must not disturb the engine.
            for (int i = 0; i < 16; i++)
            {
                Assert.That(nd500IF.Read(2), Is.Zero, $"RSTA5 poll {i}");
            }
            Assert.That(adapter.EngineIdle, Is.True, "polling never wakes the engine");
        }

        // ═══════════════════════════════════════════════════════
        // (b) The full mailbox cycle from the ND-100 side
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Act50_3RMICV_RealMicrocode_RunsTheCarvedProtocolInOrder()
        {
            const ushort X5CPU_VALUE = 0x1234;
            BuildMessage((ushort)N5MicroFunction.ReadMicroVersion, X5CPU_VALUE);

            // Word 0 of ND-100 memory is OUTSIDE the MPM window - capture the
            // microcode's DMA writes there (X5CPU live cell + 177777 marker)
            // through the interface's DMA fallback event.
            List<(uint address, ushort value)> word0Writes = new List<(uint, ushort)>();
            nd500IF.OnWriteWordByVirtualAddress += (uint address, ushort data) =>
            {
                word0Writes.Add((address, data));
            };

            List<Nd3022TraceEntry> t = new List<Nd3022TraceEntry>();
            adapter.StrobeTrace = t;

            Act50(control: 0x0005);   // activate + interrupt enable

            // ── 1. busy OR'd into STATUS BEFORE the TAG 5 reset-activate
            //       (007570-007572 read-modify-write, THEN 007573) ──
            int busySet = -1;
            for (int i = 0; i < t.Count; i++)
            {
                if (t[i].Op == Nd3022Op.WriteStatus && (t[i].Value & BIT2_BUSY) != 0)
                {
                    busySet = i;
                    break;
                }
            }
            int resetAct = IndexOf(t, 0, Nd3022Op.ResetActivate);
            Assert.That(busySet, Is.GreaterThanOrEqualTo(0), "STATUS busy was never set");
            Assert.That(resetAct, Is.GreaterThanOrEqualTo(0), "reset-activate never strobed");
            Assert.That(busySet, Is.LessThan(resetAct), "busy must be set BEFORE reset-activate");
            Assert.That(t[busySet].Value & BIT5_5ILOCK, Is.Not.Zero,
                "the busy write is a read-modify-write - the ACT50 lock bit must survive it");

            // ── 2. the fetch marks the message WAITING and copies X5CPU to
            //       ND-100 word 0 (the live 'currently processed' cell) ──
            int statusFetch = IndexOf(t, resetAct, Nd3022Op.DmaWrite, true, 2, true, MSG_WORD + 2);
            Assert.That(statusFetch, Is.GreaterThan(resetAct), "N5STA := 2 (WAITING) DMA write missing");
            int x5cpuOut = IndexOf(t, statusFetch, Nd3022Op.DmaWrite, true, X5CPU_VALUE, true, 0);
            Assert.That(x5cpuOut, Is.GreaterThan(statusFetch), "X5CPU must be DMA-written to ND-100 word 0");

            // ── 3. the answer: version into HW 7, then N5STA := 3 ──
            int versionWrite = IndexOf(t, x5cpuOut, Nd3022Op.DmaWrite, true, MICRO_VERSION, true, MSG_WORD + 7);
            Assert.That(versionWrite, Is.GreaterThan(x5cpuOut), "micro version 24563B into message HW 7 missing");
            int answerWrite = IndexOf(t, versionWrite, Nd3022Op.DmaWrite, true, 3, true, MSG_WORD + 2);
            Assert.That(answerWrite, Is.GreaterThan(versionWrite), "N5STA := 3 (ANSWER) must follow the version write");
            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA), Is.EqualTo((ushort)3), "answered message ends at status 3");
            Assert.That(ReadMsgWord(7), Is.EqualTo(MICRO_VERSION), "version 24563B in HW 7 (real MPM RAM)");

            // ── 4. queue-empty exit: 177777 end marker to word 0, busy cleared
            //       THEN finished set - TWO separate STATUS writes ──
            int marker = IndexOf(t, answerWrite, Nd3022Op.DmaWrite, true, 0xFFFF, true, 0);
            Assert.That(marker, Is.GreaterThan(answerWrite), "the 177777 queue-empty marker must be DMA-written to word 0");
            int busyClear = IndexOf(t, marker, Nd3022Op.WriteStatus);
            Assert.That(busyClear, Is.GreaterThan(marker), "queue-empty busy-clear STATUS write missing");
            Assert.That(t[busyClear].Value & BIT2_BUSY, Is.Zero, "first exit write clears busy");
            int finishedAgain = IndexOf(t, busyClear + 1, Nd3022Op.WriteStatus);
            Assert.That(finishedAgain, Is.GreaterThan(busyClear), "the exit sets finished in a SEPARATE second STATUS write");
            Assert.That(t[finishedAgain].Value & BIT3_FINISHED, Is.Not.Zero, "second exit write sets finished");

            // Both word-0 DMA writes really left the interface through the DMA
            // fallback (word 0 is outside the MPM window).
            Assert.That(word0Writes.Count, Is.EqualTo(2), "exactly two word-0 writes: X5CPU + end marker");
            Assert.That(word0Writes[0], Is.EqualTo(((uint)0, X5CPU_VALUE)), "first = the X5CPU live cell");
            Assert.That(word0Writes[1], Is.EqualTo(((uint)0, (ushort)0xFFFF)), "second = the 177777 end marker");

            // ── 5. the interface end state SINTRAN's RSTA5 poll sees ──
            ushort status = nd500IF.Read(2);
            Assert.That(status & BIT2_BUSY, Is.Zero, "busy down at exit");
            Assert.That(status & BIT3_FINISHED, Is.Not.Zero, "finished up at exit");
            Assert.That(status & BIT5_5ILOCK, Is.Not.Zero,
                "interface stays LOCKED - NO UNLOCK on the mailbox path (2026-08-11 carve)");
            Assert.That(status & BIT9_5CLOST, Is.Zero, "micro clock still running");

            // Completion latched level 12 (CONTROL bit 0 was set by ACT50).
            Assert.That(nd500IF.InterruptBits & (1 << 12), Is.Not.Zero,
                "the finished edge must raise level 12 when interrupts are enabled");

            // ── 6. the engine is parked back in IDLE, activate trap cleared ──
            Assert.That(adapter.LastRunReachedIdle, Is.True, "the activate must run to the IDLE loop");
            Assert.That(adapter.EngineIdle, Is.True);
            Assert.That(adapter.Cpu.Regs.S2, Is.Zero, "TRAPCLR at 007574 cleared the S2 activate bit");

            // ── 7. TERM5 (the SINTRAN driver's terminate): the microprogram
            //       unlocks, and the pending completion stays ──
            nd500IF.Write(7, 0);
            Assert.That(nd500IF.isLocked, Is.True, "the card does not unlock itself");
            ClocksUntilUnlocked();
            Assert.That(nd500IF.isLocked, Is.False, "UNLOCK of the microprogram releases the lock");
            Assert.That(nd500IF.isFinished, Is.True, "the pending completion stays");
        }

        /// <summary>
        /// The ND-500 has a clock of its own: the write that activates it only sets the activate trap, and the microprogram runs with the
        /// time that the card gets afterwards.
        /// </summary>
        [Test]
        public void Activate_RunsInTheTimeOfTheCard_NotInTheWrite()
        {
            BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);
            long words = adapter.Cpu.TickCount;
            Activate(control: 0x0005);
            Assert.That(adapter.Cpu.TickCount, Is.EqualTo(words), "no microword runs in the write itself");
            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA), Is.EqualTo((ushort)N5MessageStatus.ToNd500));

            int clocks = 0;
            while (clocks < 1000 && ReadMsgWord(N5MessageOffsets.N5STA) != 3)
            {
                nd500IF.Clock();
                clocks++;
            }

            Assert.That(clocks, Is.InRange(2, 100), "the answer comes after some clocks of the card");
        }

        /// <summary>
        /// A program that never ends goes on for as long as the card gets time, and it gets no more and no less than that time.
        /// </summary>
        /// <remarks>
        /// One clock of the card is 20 ms divided by 10150. A word of the microprogram takes 200 ns or more, so the time of the CPU is
        /// ahead of the time of the card by less than one word.
        /// </remarks>
        [Test]
        public void EndlessProgram_GoesOnWithTheClocksOfTheCard()
        {
            const ushort Process = 2;
            const uint ProgramBase = 0x2000;
            WriteNd500Word32((Process + 1) * 0x100, ProgramBase);
            nd500IF.WriteSharedMemoryByte(ProgramBase, 0xC0);       // GO:B, to itself
            nd500IF.WriteSharedMemoryByte(ProgramBase + 1, 0x00);
            BuildMessage((ushort)N5MicroFunction.StartProcess, Process);
            long start = adapter.Cpu.State.Nanoseconds;
            long words = adapter.Cpu.TickCount;
            Activate(control: 0x0005);

            const int Clocks = 10150 * 20;                          // 400 ms
            for (int i = 0; i < Clocks; i++)
            {
                nd500IF.Clock();
            }

            Assert.That(adapter.Cpu.TickCount - words, Is.GreaterThan(1_000_000));
            Assert.That(adapter.Cpu.State.Nanoseconds - start, Is.InRange(400_000_000L, 400_000_400L));
            Assert.That(adapter.Cpu.Regs.P, Is.EqualTo(ProgramBase));
            Assert.That(adapter.EngineIdle, Is.False);
            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA), Is.EqualTo((ushort)2), "the process runs, its message is not answered");
        }

        /// <summary>
        /// Gives the card clocks until it is unlocked, at most 1000.
        /// </summary>
        /// <returns>
        /// How many it took.
        /// </returns>
        private int ClocksUntilUnlocked()
        {
            int clocks = 0;
            while (clocks < 1000 && nd500IF.isLocked)
            {
                nd500IF.Clock();
                clocks++;
            }

            return clocks;
        }

        /// <summary>
        /// A terminate while a program runs: the microprogram stops it and unlocks the card. The process stays loaded. The
        /// next activate goes on with the program where it was.
        /// </summary>
        [Test]
        public void Terminate_StopsARunningProgram_AndTheNextActivateGoesOn()
        {
            const ushort Process = 2;
            const uint Context = (Process + 1) * 0x100;
            const uint ProgramBase = 0x2000;
            WriteNd500Word32(Context, ProgramBase);
            WriteNd500Word32(Context + 16, 0);                      // W1
            ReadOnlySpan<byte> program = [0x54, 0x01, 0xC0, 0xFE];  // W1 + 1; GO:B back to it
            for (int i = 0; i < program.Length; i++)
            {
                nd500IF.WriteSharedMemoryByte(ProgramBase + (uint)i, program[i]);
            }

            BuildMessage((ushort)N5MicroFunction.StartProcess, Process);
            Act50(control: 0x0004);
            Assert.That(adapter.EngineIdle, Is.False, "the program runs");
            Assert.That(nd500IF.isLocked, Is.True);

            nd500IF.Write(7, 0);
            Assert.That(nd500IF.isLocked, Is.True, "the card does not unlock itself");
            Assert.That(ClocksUntilUnlocked(), Is.InRange(1, 200));
            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA), Is.EqualTo((ushort)2), "the process has not stopped by itself");
            uint counted = adapter.Cpu.Regs.X[0];
            Assert.That(counted, Is.GreaterThan(100u));
            for (int i = 0; i < 100; i++)
            {
                nd500IF.Clock();
            }

            Assert.That(adapter.EngineIdle, Is.True);
            Assert.That(adapter.Cpu.Regs.X[0], Is.EqualTo(counted), "the program stands still");

            Act50(control: 0x0004);
            nd500IF.Write(7, 0);
            ClocksUntilUnlocked();
            Assert.That(adapter.Cpu.Regs.X[0], Is.GreaterThan(counted + 100), "it went on");
        }

        /// <summary>
        /// With the clock of the microprogram stopped nobody answers a terminate: the card stays locked until a master clear, which is what
        /// SINTRAN does when it has waited too long (XTER500).
        /// </summary>
        [Test]
        public void Terminate_WithTheMicroClockStopped_StaysLockedUntilMasterClear()
        {
            BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);
            Act50(control: 0x0004);
            nd500IF.Write(15, 0x0002);                              // RETG5, stop
            nd500IF.Write(5, 0x0004);                               // an activate locks
            nd500IF.Write(7, 0);
            Assert.That(ClocksUntilUnlocked(), Is.EqualTo(1000));
            Assert.That(nd500IF.isLocked, Is.True);

            nd500IF.Write(6, 0);                                    // MCLR5
            Assert.That(nd500IF.isLocked, Is.False);
        }

        /// <summary>
        /// The microprogram answers a terminate with UNLOCK (011404B). On the card that clears the flip-flop LOCKED and nothing else (3022
        /// sheet 3, 18A), and gives no interrupt (sheet 4, 23G).
        /// </summary>
        [Test]
        public void Unlock_FromTheMicroprogram_DropsOnlyTheLock()
        {
            BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);
            Act50(control: 0x0004);
            Assert.That(nd500IF.isLocked, Is.True, "the answer to a message leaves the interface locked");
            ushort before = nd500IF.MicrowordReadStatus();
            int interrupts = nd500IF.InterruptBits;

            adapter.Cpu.Regs.S2 = 1u << 6;
            adapter.Cpu.Run(200);

            Assert.That(adapter.Cpu.UnlockWriteCount, Is.EqualTo(1));
            Assert.That(nd500IF.MicrowordReadStatus(), Is.EqualTo((ushort)(before & ~BIT5_5ILOCK)));
            Assert.That(nd500IF.InterruptBits, Is.EqualTo(interrupts));
        }

        [Test]
        public void Act50_WithoutIntEnable_Finishes_ButNoLevel12()
        {
            BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);

            Act50(control: 0x0004);   // activate only, CONTROL bit 0 clear

            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA), Is.EqualTo((ushort)3), "message answered");
            Assert.That(nd500IF.isFinished, Is.True, "finished set");
            Assert.That(nd500IF.InterruptBits & (1 << 12), Is.Zero,
                "no level 12 while CONTROL bit 0 is clear (the latch holds until enable/IDENT)");
        }

        [Test]
        public void Act50_UnknownMicfu_RealMicrocode_AnswersStatus4()
        {
            // 36B is inside the 50B bound but its dispatch entry is the real
            // error return - N5STA := 4 (5ERANSWER), no data answer.
            BuildMessage(0x1E /* 36B */);

            Act50();

            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA), Is.EqualTo((ushort)4),
                "undefined MICFU answers N5STA = 4 through the shared answer block");
            Assert.That(ReadMsgWord(7), Is.EqualTo((ushort)0), "no data answer");
            Assert.That(nd500IF.isFinished, Is.True, "exit protocol still ran");
            Assert.That(nd500IF.isLocked, Is.True, "still locked - no UNLOCK");
            Assert.That(adapter.EngineIdle, Is.True, "back in IDLE");
        }

        // ═══════════════════════════════════════════════════════
        // The CS-load window gate + master clear
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Act50_WhileMicroClockStopped_DoesNotRunTheEngine()
        {
            // SINTRAN's WRTAG helper wraps EVERY control-store-load TAG strobe
            // in a LCON5 activate with the micro clock STOPPED (RETG5 stop) -
            // the engine must stay parked or the load window corrupts state.
            BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);
            List<Nd3022TraceEntry> t = new List<Nd3022TraceEntry>();
            adapter.StrobeTrace = t;

            nd500IF.Write(15, 0x0002);          // RETG5 stop -> 5CLOST set
            long ticksBefore = adapter.Cpu.TickCount;

            Act50();

            Assert.That(adapter.Cpu.TickCount, Is.EqualTo(ticksBefore), "no microword may execute");
            Assert.That(t, Is.Empty, "no TAG-OUT strobe may fire");
            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA), Is.EqualTo((ushort)1), "message untouched");

            // RETG5 micro-start (stop bit clear) = the freshly loaded store
            // takes effect: the engine reruns the init path to IDLE.
            nd500IF.Write(15, 0x0000);
            Assert.That(adapter.EngineIdle, Is.True, "micro-start reruns init to IDLE");
            Assert.That((ushort)nd500IF.Read(2) & BIT9_5CLOST, Is.Zero, "5CLOST cleared");
        }

        /// <summary>
        /// Milestone 16 (2026-08-18): a control-store download whose content is
        /// NOT ND500 144-bit microcode must never reach the engine. The
        /// SINTRAN-L packs ship MICRO-5800-B30 (128-bit ND-5000 microcode) as
        /// (SYSTEM)CONTROL-STORE:DATA; synced raw it put garbage at CS 0 and
        /// the init run threw on the ND-100 IOX thread. The sync validates the
        /// 144-bit odd parity every real ND500 word carries and refuses a
        /// store where most words fail it, leaving the engine's image intact.
        /// </summary>
        [Test]
        public void ForeignControlStoreLoad_ParityRefused_EngineImageUntouched()
        {
            ulong word0Hi = adapter.Cpu.Cs.Hi[0];
            ushort word0Arg = adapter.Cpu.Cs.Arg[0];

            // Play SINTRAN's load protocol (the CsLoadAndAdmin idiom: DATAX via
            // LLOW5 = reg 11, strobe via LTAG5 = reg 9) with EVEN-parity
            // (foreign) content: 0x0303 has 4 bits set, parts 1-8 stay 0, so
            // every written word fails the ND500 odd-parity invariant.
            for (ushort wa = 0; wa < 64; wa++)
            {
                nd500IF.Write(11, wa);      // DATAX := CS address
                nd500IF.Write(9, 0x0004);   // WACLK
                nd500IF.Write(11, 0x0303);  // DATAX := data part
                nd500IF.Write(9, 0x0005);   // BRKCLK
                nd500IF.Write(11, 0x0101);  // DATAX := CSCNT load, part 0
                nd500IF.Write(9, 0x0007);   // CNTCLK -> store part
            }
            Assert.That(nd500IF.ControlII.ControlStoreLoadCount, Is.EqualTo(64), "loads registered on the 5015");

            // RETG5 stop then micro-start = the edge where a load takes effect.
            nd500IF.Write(15, 0x0002);
            nd500IF.Write(15, 0x0000);

            // The sync must REFUSE the foreign image: engine store untouched,
            // engine re-runs its own init path and parks in IDLE, no throw.
            Assert.That(adapter.Cpu.Cs.Hi[0], Is.EqualTo(word0Hi), "engine word 0 Hi untouched");
            Assert.That(adapter.Cpu.Cs.Arg[0], Is.EqualTo(word0Arg), "engine word 0 version untouched");
            Assert.That(adapter.EngineIdle, Is.True, "engine still healthy in IDLE");
        }

        [Test]
        public void MasterClear_RestartsTheMicrocodeFromCs0()
        {
            // Run one full cycle first so there is state to clear.
            BuildMessage((ushort)N5MicroFunction.ReadMicroVersion);
            Act50();
            Assert.That(nd500IF.isFinished, Is.True);

            nd500IF.Write(6, 0);                // MCLR5 strobe (not-test decode)

            // MCLR5 = restart microcode at CS 0: the init path runs again
            // (TickCount restarts at the 61-tick init trace) and the interface
            // is back at the carved power-on state.
            Assert.That(adapter.Cpu.TickCount, Is.EqualTo(63), "engine re-ran the init path from CS 0 (63 ticks since milestone 5)");
            Assert.That(adapter.EngineIdle, Is.True);
            Assert.That(nd500IF.Read(2), Is.Zero, "STATUS back to the power-on gate value");
        }

        // ═══════════════════════════════════════════════════════
        // (c) A real macro program computed by the real microcode,
        //     fetched through the adapter's MPM-backed memory seam
        // ═══════════════════════════════════════════════════════

        /// <summary>Write one 32-bit big-endian ND-500 memory cell (MPM window offset).</summary>
        private void WriteNd500Word32(uint byteOffset, uint value)
        {
            nd500IF.WriteSharedMemoryByte(byteOffset + 0, (byte)(value >> 24));
            nd500IF.WriteSharedMemoryByte(byteOffset + 1, (byte)(value >> 16));
            nd500IF.WriteSharedMemoryByte(byteOffset + 2, (byte)(value >> 8));
            nd500IF.WriteSharedMemoryByte(byteOffset + 3, (byte)value);
        }

        /// <summary>Read one 32-bit big-endian ND-500 memory cell back.</summary>
        private uint ReadNd500Word32(uint byteOffset)
        {
            return ((uint)nd500IF.ReadSharedMemoryByte(byteOffset + 0) << 24)
                 | ((uint)nd500IF.ReadSharedMemoryByte(byteOffset + 1) << 16)
                 | ((uint)nd500IF.ReadSharedMemoryByte(byteOffset + 2) << 8)
                 | nd500IF.ReadSharedMemoryByte(byteOffset + 3);
        }

        /// <summary>
        /// MILESTONE 5: the macro program is started the way SINTRAN starts one -
        /// a REAL 3START (MICFU 23B) mailbox activate through the 3022. The
        /// microcode context-LOADS P and the macro registers from the process
        /// context block in the MPM (at (X5CPU+1)*400B - the process-number
        /// increment at CS 007635 and the EX,SHL*400B addressing are the real
        /// microcode's own arithmetic), executes the program fetched from the
        /// MPM, stops on the terminator's illegal-instruction trap (000453B ->
        /// trap force -> sorter 011022B), answers the message IN PLACE with the
        /// carved stop record, and runs the finished/queue-empty protocol.
        /// </summary>
        [Test]
        public void MacroProgram_WAdds_FetchedFromMpm_ComputedByRealMicrocode()
        {
            const ushort X5CPU = 2;
            const uint CtxBase = (uint)(X5CPU + 1) * 0x100;     // context block, MPM offset 0x300
            const uint ProgramBase = 0x2000;                    // ND-500 byte address = MPM offset

            // ── the process context block (load slot order pinned by the JMPREL
            //    table 010422-010457: P, L, B, R, X#0-3, AM#0-3, AL#0-3, S1, ...) ──
            WriteNd500Word32(CtxBase + 0, ProgramBase);         // slot 1: P
            WriteNd500Word32(CtxBase + 16, 0x11111111);         // slot 5: X#0 = macro W1
            WriteNd500Word32(CtxBase + 20, 0x22222222);         // slot 6: X#1 = macro W2
            WriteNd500Word32(CtxBase + 24, 0xDEADBEEF);         // slot 7: X#2 - untouched
            WriteNd500Word32(CtxBase + 28, 0x0BADF00D);         // slot 8: X#3 - untouched
            // TE cells (164B/204B/234B) and the trap-enable mask (170B) stay 0:
            // local traps disabled -> the illegal instruction STOPS the process.

            // "W2 + W1; W1 + 2; <unmapped>" - the milestone-3a program bytes,
            // fetched from the REAL MPM RAM through the adapter's memory seam.
            byte[] program =
            {
                0x55, 0xD0,     // W2 + W1  (opcode 125B, operand = register R1)
                0x54, 0x02,     // W1 + 2   (opcode 124B, short constant 2)
                0x00,           // unmapped opcode -> illegal-instruction trap (terminator)
            };
            for (int i = 0; i < program.Length; i++)
            {
                nd500IF.WriteSharedMemoryByte(ProgramBase + (uint)i, program[i]);
            }

            BuildMessage((ushort)N5MicroFunction.StartProcess, X5CPU);
            List<Nd3022TraceEntry> t = new List<Nd3022TraceEntry>();
            adapter.StrobeTrace = t;

            Act50(control: 0x0005);

            // ── the context loaded and the program ran on it ──
            CpuND500UC cpu = adapter.Cpu;
            Assert.That(adapter.LastRunReachedIdle, Is.True, "start -> run -> stop -> answer -> IDLE");
            Assert.That(cpu.Regs.X[1], Is.EqualTo(0x33333333u), "W2 := ctx.W2 + ctx.W1 - context-loaded, real-microcode add");
            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x11111113u), "W1 := ctx.W1 + 2");
            Assert.That(cpu.Regs.X[2], Is.EqualTo(0xDEADBEEFu), "W3 context-loaded, untouched");
            Assert.That(cpu.Regs.X[3], Is.EqualTo(0x0BADF00Du), "W4 context-loaded, untouched");
            uint stopP = ProgramBase + 4;
            Assert.That(cpu.Regs.P, Is.EqualTo(stopP), "P stopped at the terminator");
            Assert.That(cpu.Regs.Am[8], Is.EqualTo((uint)(X5CPU + 1)), "AM#10 = current process (X5CPU+1)");
            Assert.That(cpu.Regs.TrapForces, Is.EqualTo(1), "one hardware trap force (the terminator)");

            // ── the answer-in-place stop record (carved layout: STOPR at message
            //    HW 11B = 2, restart-P at 12B-13B, P at 14B-15B, TRAPN 41B at 16B) ──
            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA), Is.EqualTo((ushort)3), "N5STA = 3, answered at the STOP");
            Assert.That(ReadMsgWord(9), Is.EqualTo((ushort)2), "STOPR (HW 11B) = 2, trap stop");
            Assert.That(((uint)ReadMsgWord(10) << 16) | ReadMsgWord(11), Is.EqualTo(stopP), "restart P (HW 12B-13B)");
            Assert.That(((uint)ReadMsgWord(12) << 16) | ReadMsgWord(13), Is.EqualTo(stopP), "P (HW 14B-15B)");
            Assert.That(ReadMsgWord(14), Is.EqualTo((ushort)0x21), "TRAPN (HW 16B) = 41B, illegal instruction");
            Assert.That(ReadNd500Word32(CtxBase + 0x94), Is.EqualTo(stopP), "ctx 224B = restart P (writer 011241)");
            Assert.That(ReadNd500Word32(CtxBase + 0xA0), Is.EqualTo(stopP), "ctx 240B = P at the stop (writer 011243)");

            // ── the carved taken-start protocol: busy+lock through the WHOLE
            //    run, the message parked at status 2, answered only at the stop ──
            int resetAct = IndexOf(t, 0, Nd3022Op.ResetActivate);
            int statusFetch = IndexOf(t, resetAct, Nd3022Op.DmaWrite, true, 2, true, MSG_WORD + 2);
            int answerWrite = IndexOf(t, statusFetch, Nd3022Op.DmaWrite, true, 3, true, MSG_WORD + 2);
            Assert.That(statusFetch, Is.GreaterThan(resetAct), "N5STA := 2 at the fetch");
            Assert.That(answerWrite, Is.GreaterThan(statusFetch), "N5STA := 3 only at the stop");
            for (int i = statusFetch + 1; i < answerWrite; i++)
            {
                Assert.That(t[i].Op, Is.Not.EqualTo(Nd3022Op.WriteStatus),
                    "the start path carries ZERO D,TAG orders - no STATUS write during the run");
            }

            // ── the stop's completion protocol at the interface ──
            ushort status = nd500IF.Read(2);
            Assert.That(status & BIT2_BUSY, Is.Zero, "busy down after the queue-empty exit");
            Assert.That(status & BIT3_FINISHED, Is.Not.Zero, "finished up");
            Assert.That(status & BIT5_5ILOCK, Is.Not.Zero, "still locked - no UNLOCK on the start/stop path");
            Assert.That(nd500IF.InterruptBits & (1 << 12), Is.Not.Zero, "the stop's finished edge raised level 12");
            Assert.That(adapter.EngineIdle, Is.True, "engine parked back in IDLE");
        }

        /// <summary>
        /// The milestone-3a DISPATCH SHORTCUT stays covered: staging P + the
        /// macro registers directly and entering at 011377B still drives the
        /// real dispatch words (DP := P / PRF,START / JMPMAP) - the mechanics a
        /// mid-run re-entry (011370 -> 011377-011401) uses without a context
        /// load. The full 3START start is the test above.
        /// </summary>
        [Test]
        public void MacroProgram_DispatchShortcut_StillPinsTheDispatchMechanics()
        {
            const int DispatchEntry = 0x12FF;   // 011377B - DP:=P, PRF,ISAMP
            const int IllegalEntry = 0x12B;     // 000453B - real illegal-code handler
            const uint ProgramBase = 0x2000;    // ND-500 byte address = MPM window offset

            byte[] program =
            {
                0x55, 0xD0,     // W2 + W1
                0x00,           // terminator
            };
            for (int i = 0; i < program.Length; i++)
            {
                nd500IF.WriteSharedMemoryByte(ProgramBase + (uint)i, program[i]);
            }

            CpuND500UC cpu = adapter.Cpu;
            // MicroStart parks the engine ON the first IDLE word without
            // executing it - spin twice so the IDLE head arms TRAPONOFF (the
            // shortcut skips the 011370 re-entry chain that would re-arm it).
            cpu.Run(2);
            cpu.Regs.X[0] = 0x11111111;
            cpu.Regs.X[1] = 0x22222222;
            cpu.Regs.P = ProgramBase;
            cpu.State.Mpc = DispatchEntry;

            cpu.Run(3);                         // 011377/011400/011401: the real dispatch preamble
            Assert.That(cpu.Prefetch.HasInstruction, Is.True, "PRF,START decoded the first instruction FROM THE MPM");

            cpu.Tick();                         // entry 000047B: the whole ADD in one microword
            Assert.That(cpu.Regs.X[1], Is.EqualTo(0x33333333u), "W2 := W2 + W1");
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(IllegalEntry), "terminator dispatched to 000453B");

            // Milestone-5 truth: 000453B executes once (S2 bit 1), then the armed
            // trap system forces the sorter entry (000627B -> 011022B).
            cpu.Tick();
            Assert.That(cpu.Regs.S2 & 2u, Is.Not.Zero, "S2 bit 1 set by the real illegal handler");
            cpu.Tick();
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(0x1212), "the trap force lands in the sorter at 011022B");
        }
    }
}
