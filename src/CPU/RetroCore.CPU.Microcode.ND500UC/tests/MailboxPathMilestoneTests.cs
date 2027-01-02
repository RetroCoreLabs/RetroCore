//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// MILESTONE 2: the REAL activate/mailbox path of CONT-STORE-10611, end to end
    /// for one message. From IDLE, S2 bit 5 + a staged 3RMICV message dispatches
    /// through the activate handler (007570), the queue walk (011413+), the message
    /// header fetch (007615-007630), the MICFU bounds check + JMPREL dispatch
    /// (007632-007636+fn), the fn-1 version answer (011430 / 007777), and the shared
    /// answer block + queue-empty exit (011405-011427) back to IDLE.
    /// </summary>
    /// <remarks>
    /// The carved oracle is <c>ND500-5015-MICROCODE-INTEGRATION.md</c> sections 3-7
    /// and the deep-dive P5 conformance table (2026-08-11 carve): busy BEFORE
    /// reset-activate; message status := 2 at fetch; answer 3 + version 24563B (into
    /// message HW 7 - pinned by MAR auto-increment: the MICFU read at 007631 leaves
    /// MAR = base+7); finished once per answered message; queue-empty = 177777 marker
    /// via MAR:=0, busy cleared THEN finished set as two separate STATUS writes, NO
    /// UNLOCK; back to the 011014/011015 IDLE spin.
    /// </remarks>
    [TestFixture]
    public class MailboxPathMilestoneTests
    {
        private const int IdleLow = 0x120C;         // 011014B
        private const int IdleHigh = 0x1211;        // 011021B
        private const int ActivateEntry = 0xF78;    // 007570B
        private const uint MsgBase = 0x40;          // message block at ND-100 word 100B

        // Message HW offsets (N5MessageOffsets, swapper N500-SYMBOLS.SYMB grade):
        // 0-1 link (32-bit, MOST first), 2 N5STA, 3 SENDE, 4 X5CPU, 5 X5ACT,
        // 6 MICFU, 7 N500A (the version answer slot).
        private const uint OffStatus = 2;
        private const uint OffX5Cpu = 4;
        private const uint OffMicfu = 6;
        private const uint OffAnswerData = 7;

        private const ushort X5CpuValue = 0x1234;   // arbitrary, observable at word 0
        private const ushort MicroVersion = 0x2973; // 24563B = "10611", CS word 0 bits 15-0

        /// <summary>
        /// Boots the real init path to IDLE with a 3022 model attached, stages one
        /// message with the given MICFU in the modeled ND-100 memory, and raises the
        /// activate (3022 MAR + lock + the CPU's S2 bit 5 - the S2 wiring from the
        /// activate line is machine-integration territory, done by hand here).
        /// </summary>
        private static CpuND500UC ActivatedCpu(ushort micfu, out Nd3022Model nd3022)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            nd3022 = new Nd3022Model();
            cpu.IoSink = nd3022;

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path must reach IDLE first");
            cpu.Run(10);                            // settle into the 011014/011015 spin

            // One message, end of chain: link = -1 (both halfwords 177777 - the
            // queue walk's 011413 "AL#21 + 1 == 0" empty test needs all 32 bits set).
            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;                // link MOST
            m[MsgBase + 1] = 0xFFFF;                // link LEAST
            m[MsgBase + OffStatus] = 1;             // N5STA = 1 (MSGN500, new message)
            m[MsgBase + 3] = 0;                     // SENDE
            m[MsgBase + OffX5Cpu] = X5CpuValue;     // X5CPU
            m[MsgBase + 5] = 0;                     // X5ACT
            m[MsgBase + OffMicfu] = micfu;          // MICFU
            m[MsgBase + OffAnswerData] = 0;         // N500A - answer slot, must start clean

            nd3022.Activate(MsgBase);               // MAR := base, lock set, activate line up
            cpu.Regs.S2 = 1u << 5;                  // the activate trap bit (NEC-01 §3.17.3)
            return cpu;
        }

        /// <summary>
        /// Runs the activated engine through the whole mailbox path back into IDLE.
        /// </summary>
        private static void RunMailboxToIdle(CpuND500UC cpu)
        {
            // Leave the spin into the activate handler first (proves the dispatch
            // really took the S2 route), then run until the exit jump lands back in
            // the IDLE range. The whole single-message path is ~130 words.
            bool reachedHandler = false;
            for (int i = 0; i < 20 && !reachedHandler; i++)
            {
                cpu.Tick();
                reachedHandler = cpu.State.Mpc == ActivateEntry;
            }
            Assert.That(reachedHandler, Is.True,
                $"activate never dispatched; at CS {Convert.ToString(cpu.State.Mpc, 8)}B");

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 3000), Is.True,
                $"never returned to IDLE; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B after {cpu.TickCount} ticks");
        }

        /// <summary>
        /// Finds the first trace index at or after <paramref name="from"/> matching
        /// the operation (and value when <paramref name="matchValue"/>); -1 if none.
        /// No LINQ - plain loop per the house rules.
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

        /// <summary>
        /// THE MILESTONE: one 3RMICV (MICFU 1) message is fetched, answered with
        /// status 3 + the micro version 24563B in HW 7, and the STATUS protocol runs
        /// in the carved order.
        /// </summary>
        [Test]
        public void Activate_3RMICV_Runs_The_Real_Mailbox_Path_In_Order()
        {
            CpuND500UC cpu = ActivatedCpu(1, out Nd3022Model nd3022);
            RunMailboxToIdle(cpu);

            List<Nd3022TraceEntry> t = nd3022.Trace;

            // ── 1. STATUS busy (bit 2) set BEFORE the TAG 5 reset-activate ──
            // (007570-007572 read-modify-write, THEN 007573.)
            int busySet = -1;
            for (int i = 0; i < t.Count; i++)
            {
                if (t[i].Op == Nd3022Op.WriteStatus && (t[i].Value & Nd3022Model.StatusBusy) != 0)
                {
                    busySet = i;
                    break;
                }
            }
            int resetAct = IndexOf(t, 0, Nd3022Op.ResetActivate);
            Assert.That(busySet, Is.GreaterThanOrEqualTo(0), "STATUS busy was never set");
            Assert.That(resetAct, Is.GreaterThanOrEqualTo(0), "reset-activate never strobed");
            Assert.That(busySet, Is.LessThan(resetAct), "busy must be set BEFORE reset-activate (007572 before 007573)");
            Assert.That(t[busySet].Value & Nd3022Model.StatusLocked, Is.Not.Zero,
                "the busy write is a read-modify-write - the lock bit read at 007570 must survive");
            Assert.That(nd3022.ActivatePending, Is.False, "TAG 5 must drop the activate line");

            // ── 2. message status word (HW 2) := 2 during the fetch (007623) ──
            int statusFetch = IndexOf(t, resetAct, Nd3022Op.DmaWrite, true, 2, true, MsgBase + OffStatus);
            Assert.That(statusFetch, Is.GreaterThan(resetAct), "N5STA := 2 (WAITING) must be DMA-written during the fetch");

            // The header fetch also copies X5CPU to ND-100 word 0 (007626 via sub
            // 007612 with MAR:=0) - a carve finding, pinned here so a change screams.
            int x5cpuOut = IndexOf(t, statusFetch, Nd3022Op.DmaWrite, true, X5CpuValue, true, 0);
            Assert.That(x5cpuOut, Is.GreaterThan(statusFetch), "X5CPU must be DMA-written to ND-100 word 0 during the fetch (007626)");

            // ── 3. answer: version 24563B into HW 7 (011431), then status 3 into
            //       HW 2 (011405-011406) ──
            int versionWrite = IndexOf(t, x5cpuOut, Nd3022Op.DmaWrite, true, MicroVersion, true, MsgBase + OffAnswerData);
            Assert.That(versionWrite, Is.GreaterThan(x5cpuOut),
                "the fn-1 handler must DMA-write the micro version 24563B into message HW 7");
            int answerWrite = IndexOf(t, versionWrite, Nd3022Op.DmaWrite, true, 3, true, MsgBase + OffStatus);
            Assert.That(answerWrite, Is.GreaterThan(versionWrite), "N5STA := 3 (ANSWER) must follow the version write");
            Assert.That(nd3022.Nd100Memory[MsgBase + OffStatus], Is.EqualTo((ushort)3), "answered message ends at status 3");
            Assert.That(nd3022.Nd100Memory[MsgBase + OffAnswerData], Is.EqualTo(MicroVersion), "version 24563B in HW 7");

            // ── 4. STATUS finished (bit 3) once per answered message, AFTER the
            //       answer DMA (011407 via sub 007607) ──
            int finishedSet = IndexOf(t, answerWrite, Nd3022Op.WriteStatus);
            Assert.That(finishedSet, Is.GreaterThan(answerWrite), "finished STATUS write missing");
            Assert.That(t[finishedSet].Value & Nd3022Model.StatusFinished, Is.Not.Zero, "bit 3 (finished) must be set");
            Assert.That(t[finishedSet].Value & Nd3022Model.StatusBusy, Is.Not.Zero, "busy is still up at the per-message finish");

            // ── 5. queue-empty exit: 177777 marker via MAR:=0 (011421/sub 007612),
            //       busy cleared THEN finished set - TWO separate STATUS writes ──
            int marker = IndexOf(t, finishedSet, Nd3022Op.DmaWrite, true, 0xFFFF, true, 0);
            Assert.That(marker, Is.GreaterThan(finishedSet), "the 177777 queue-empty marker must be DMA-written to word 0");
            int busyClear = IndexOf(t, marker, Nd3022Op.WriteStatus);
            Assert.That(busyClear, Is.GreaterThan(marker), "queue-empty busy-clear STATUS write missing");
            Assert.That(t[busyClear].Value & Nd3022Model.StatusBusy, Is.Zero, "first exit write clears busy (011422-011425)");
            int finishedAgain = IndexOf(t, busyClear + 1, Nd3022Op.WriteStatus);
            Assert.That(finishedAgain, Is.GreaterThan(busyClear), "the exit sets finished in a SEPARATE second STATUS write (011426)");
            Assert.That(t[finishedAgain].Value & Nd3022Model.StatusFinished, Is.Not.Zero, "second exit write sets finished");

            // NO UNLOCK anywhere on this path (2026-08-11 carve: 011404 belongs to
            // terminate/power-fail only) - the lock must still be up.
            Assert.That(cpu.Regs.DselWrites[0x36D], Is.Zero, "UNLOCK (1555B) must NOT fire on the mailbox path");
            Assert.That(nd3022.Status & Nd3022Model.StatusLocked, Is.Not.Zero, "interface stays locked");
            Assert.That(nd3022.Status & Nd3022Model.StatusBusy, Is.Zero, "busy down at exit");
            Assert.That(nd3022.Status & Nd3022Model.StatusFinished, Is.Not.Zero, "finished up at exit");

            // ── 6. back in the 011014/011015 IDLE spin (the activate line is down) ──
            Assert.That(cpu.Regs.S2, Is.Zero, "the reset-activate at 007573 must have dropped the S2 activate line");
            for (int i = 0; i < 100; i++)
            {
                cpu.Tick();
                Assert.That((int)cpu.State.Mpc, Is.InRange(IdleLow, IdleHigh),
                    $"left IDLE to CS {Convert.ToString(cpu.State.Mpc, 8)}B at spin tick {i}");
            }
        }

        /// <summary>
        /// An UNKNOWN MICFU (36B - within the 50B bound, but its dispatch entry
        /// 007674 is a JMP 007740) answers status 4 ("Error return from ND-500",
        /// guide §13.1) through the same shared answer block, with no data answer.
        /// </summary>
        [Test]
        public void Activate_UnknownMicfu_Answers_Status4()
        {
            CpuND500UC cpu = ActivatedCpu(0x1E /* 36B */, out Nd3022Model nd3022);
            RunMailboxToIdle(cpu);

            // Answered with 4, and NOTHING was written into the data slot HW 7
            // (007740 goes straight to 011405 - no handler ran).
            Assert.That(nd3022.Nd100Memory[MsgBase + OffStatus], Is.EqualTo((ushort)4),
                "undefined MICFU must answer N5STA = 4 (5ERANSWER)");
            Assert.That(nd3022.Nd100Memory[MsgBase + OffAnswerData], Is.EqualTo((ushort)0),
                "no data answer for an undefined function");

            // The full exit protocol still ran: marker, busy down, finished up,
            // lock untouched, engine idle.
            List<Nd3022TraceEntry> t = nd3022.Trace;
            Assert.That(IndexOf(t, 0, Nd3022Op.DmaWrite, true, 0xFFFF, true, 0), Is.GreaterThanOrEqualTo(0),
                "queue-empty marker missing");
            Assert.That(nd3022.Status & Nd3022Model.StatusBusy, Is.Zero, "busy down");
            Assert.That(nd3022.Status & Nd3022Model.StatusFinished, Is.Not.Zero, "finished up");
            Assert.That(nd3022.Status & Nd3022Model.StatusLocked, Is.Not.Zero, "still locked - no UNLOCK");
            Assert.That((int)cpu.State.Mpc, Is.InRange(IdleLow, IdleHigh), "back in IDLE");
        }

        /// <summary>
        /// Trace summary for the report/TICK-MODEL: tick count and the distinct
        /// control-store addresses the mailbox path executed (idle spin excluded by
        /// capturing counts before the run).
        /// </summary>
        [Test]
        public void Mailbox_Trace_Summary()
        {
            CpuND500UC cpu = ActivatedCpu(1, out Nd3022Model nd3022);

            // Snapshot the per-address counters after init+spin so the diff below is
            // the mailbox path alone.
            int[] before = new int[ControlStore.WordCount];
            Array.Copy(cpu.ExecCount, before, before.Length);
            long ticksBefore = cpu.TickCount;

            RunMailboxToIdle(cpu);

            int distinct = 0;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int a = 0; a < ControlStore.WordCount; a++)
            {
                int n = cpu.ExecCount[a] - before[a];
                if (n > 0)
                {
                    distinct++;
                    sb.Append(Convert.ToString(a, 8)).Append('x').Append(n).Append(' ');
                }
            }
            TestContext.Out.WriteLine($"mailbox ticks: {cpu.TickCount - ticksBefore}, distinct words: {distinct}, TAG strobes: {nd3022.Trace.Count}");
            TestContext.Out.WriteLine(sb.ToString());

            for (int i = 0; i < nd3022.Trace.Count; i++)
            {
                Nd3022TraceEntry e = nd3022.Trace[i];
                TestContext.Out.WriteLine($"{i,3}: {e.Op,-13} tag={Convert.ToString(e.Tag, 8)}B addr={Convert.ToString(e.Address, 8)}B value={Convert.ToString(e.Value, 8)}B");
            }
            Assert.That(distinct, Is.GreaterThan(40), "the mailbox path is dozens of words");
        }

        /// <summary>
        /// A terminate from the ND-100 (status register 2, bit 6) in IDLE: the microprogram reads the control register (007576B) and unlocks
        /// the interface (011404B). Nothing else on the card changes.
        /// </summary>
        [Test]
        public void Terminate_UnlocksTheInterface()
        {
            CpuND500UC cpu = ActivatedCpu(1, out Nd3022Model nd3022);
            RunMailboxToIdle(cpu);
            ushort before = nd3022.Status;
            Assert.That(before & Nd3022Model.StatusLocked, Is.Not.Zero, "the answer to a message leaves the interface locked");

            cpu.Regs.S2 = 1u << 6;
            cpu.Run(200);

            Assert.That(cpu.UnlockWriteCount, Is.EqualTo(1));
            Assert.That(nd3022.Status, Is.EqualTo((ushort)(before & ~Nd3022Model.StatusLocked)));
        }

        /// <summary>
        /// A terminate that comes while the first of two messages is handled: that one is answered, and the next one in the chain is left alone
        /// (011415B, 011416B, 007576B to 007603B).
        /// </summary>
        [Test]
        public void Terminate_BetweenTwoMessages_LeavesTheSecond()
        {
            CpuND500UC cpu = ActivatedCpu(1, out Nd3022Model nd3022);
            StageSecondMessage(nd3022);
            Assert.That(cpu.RunUntil(MessageTaken, MessageTaken, 3000), Is.True);
            cpu.Regs.S2 |= 1u << 6;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 3000), Is.True);
            cpu.Run(100);

            Assert.That((nd3022.Nd100Memory[MsgBase + OffStatus], nd3022.Nd100Memory[SecondMessage + OffStatus]), Is.EqualTo(((ushort)3, (ushort)1)));
            Assert.That(cpu.ExecCount[NothingRuns], Is.EqualTo(1), "011403B");
            Assert.That((cpu.Regs.S2, cpu.UnlockWriteCount), Is.EqualTo((0u, 1)));
        }

        /// <summary>
        /// INVALID, bit 6 of the control register, uses the line of the terminate, and reading the register does not clear it (3022 sheet 6, 15G and
        /// 15H). The chain is left in the same way, but 007602B goes past 011403B. The processor answers the line again until INVALID is gone.
        /// </summary>
        [Test]
        public void InvalidAddress_BetweenTwoMessages_IsAnsweredUntilItIsGone()
        {
            CpuND500UC cpu = ActivatedCpu(1, out Nd3022Model nd3022);
            StageSecondMessage(nd3022);
            Assert.That(cpu.RunUntil(MessageTaken, MessageTaken, 3000), Is.True);
            nd3022.Control = 1 << 6;
            cpu.Regs.S2 |= 1u << 6;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 3000), Is.True);
            cpu.Run(100);

            Assert.That(nd3022.Nd100Memory[SecondMessage + OffStatus], Is.EqualTo((ushort)1));
            Assert.That(cpu.ExecCount[NothingRuns], Is.Zero, "011403B");
            Assert.That(cpu.UnlockWriteCount, Is.GreaterThan(1));
            nd3022.Control = 0;
            cpu.Run(100);
            Assert.That(cpu.Regs.S2, Is.Zero);
        }

        /// <summary>
        /// A message that reads or writes one word of data memory (guide 13.3 and 13.4) where there is no memory: the message is answered with 4 and
        /// trap 51B, and the process that is not running has no part in it (011257B to 011261B).
        /// </summary>
        /// <param name="function">
        /// 6 reads, 7 writes.
        /// </param>
        [TestCase((ushort)6)]
        [TestCase((ushort)7)]
        public void MemoryFaultInAMessage_IsAnsweredWithTheTrap(ushort function)
        {
            CpuND500UC cpu = ActivatedCpu(function, out Nd3022Model nd3022);
            cpu.Memory = new ArrayMicroMemory(64 * 1024);
            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 7] = 0x00F0;                // the address, F00000H
            m[MsgBase + 8] = 0;
            RunMailboxToIdle(cpu);

            Assert.That((m[MsgBase + OffStatus], m[MsgBase + 14]), Is.EqualTo(((ushort)4, (ushort)0x29)));
            Assert.That(((uint)m[MsgBase + 17] << 16) | m[MsgBase + 18], Is.EqualTo(0x00F00000u), "the address of the fault");
        }

        private const int MessageTaken = 0xF8D;     // 007615B
        private const int NothingRuns = 0x1303;     // 011403B
        private const uint SecondMessage = 0x80;

        private static void StageSecondMessage(Nd3022Model nd3022)
        {
            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0;
            m[MsgBase + 1] = (ushort)SecondMessage;
            m[SecondMessage + 0] = 0xFFFF;
            m[SecondMessage + 1] = 0xFFFF;
            m[SecondMessage + OffStatus] = 1;
            m[SecondMessage + OffX5Cpu] = X5CpuValue;
            m[SecondMessage + OffMicfu] = 1;
        }
    }
}
