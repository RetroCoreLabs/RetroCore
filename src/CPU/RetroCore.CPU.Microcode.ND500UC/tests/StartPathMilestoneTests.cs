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
    /// MILESTONE 5: a REAL 3START (MICFU 23B) process activate runs END TO END
    /// through the real microcode - no dispatch shortcut. From IDLE, the staged
    /// message dispatches through the activate handler and the MICFU table
    /// (007661 -> 010201), the start path arms the limits (007604-007606
    /// HL := LL / SETLIM / ICRDY), context-switches (011473: no current process,
    /// so no save), CONTEXT-LOADS P/L/B/R/X#/AM#/AL#/S1/LL from the process
    /// context block at (X5CPU+1)*400B in ND-500 memory (load driver 010337+,
    /// JMPREL slot table 010422-010457, the P slot routing through AD,NPC/AD,PC
    /// at 010460/010461), reads the TE cells (164B/204B/234B), re-enters macro
    /// dispatch (010202 -> 011370 -> 011377-011401 JMPMAP), executes the macro
    /// program, and STOPS on the terminator's illegal-instruction trap: 000453
    /// sets S2 bit 1, the armed trap system forces 000627 -> the micro-trap
    /// sorter 011022, the trap writer (011271+) answers the message IN PLACE
    /// (STOPR 2, restart-P, P, TRAPN 41B), and the shared answer block +
    /// queue-empty exit (011405-011427) runs the carved STATUS protocol back to
    /// IDLE.
    /// </summary>
    /// <remarks>
    /// The carved oracle: the taken-start facts in
    /// <c>ND500-5015-MICROCODE-INTEGRATION.md</c> section 7 (the start path has
    /// ZERO D,TAG orders - busy and the lock stay up for the WHOLE run; the
    /// message stays at status 2 and is answered only at the stop) plus the trap
    /// record layout carved 2026-08-11 (STOPR at message HW 11B, restart-P at
    /// 12B-13B, P at 14B-15B, TRAPN at 16B; trap 41B = "other stop trap" = no
    /// fault parameters). Message offsets (X5CPU at HW 4, MICFU at HW 6) are
    /// VERIFIED against the microcode's own header fetch 007615-007631 (the same
    /// staging the green milestone-2 tests use).
    /// </remarks>
    [TestFixture]
    public class StartPathMilestoneTests
    {
        private const int IdleLow = 0x120C;         // 011014B
        private const int IdleHigh = 0x1211;        // 011021B
        private const uint MsgBase = 0x40;          // message block at ND-100 word 100B

        private const ushort X5Cpu = 2;             // process number in the message
        // The microcode increments X5CPU at 007635 (AM#22 := X5CPU + 1) and shifts
        // it left by 8 (EX,SHL at 011477/011527): context block = (X5CPU+1)*400B.
        private const uint CtxBase = (uint)(X5Cpu + 1) * 0x100;

        private const uint ProgramBase = 0x600;     // ND-500 byte address of the macro program
        private const uint LlSeed = 0x00012345;     // context 120B cell - the LL slot
        private const uint HlSeed = 0x00543210;     // context 124B cell - the stop path's HL reload

        /// <summary>
        /// Boots the real init path to IDLE, stages the process context block and
        /// the macro program in ND-500 memory, stages the 3START message in the
        /// modeled ND-100 memory, and raises the activate.
        /// </summary>
        private static CpuND500UC ActivatedStart(out Nd3022Model nd3022, out ArrayMicroMemory nd500Mem)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            nd3022 = new Nd3022Model();
            cpu.IoSink = nd3022;

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path must reach IDLE first");
            cpu.Run(10);                            // settle into the 011014/011015 spin

            // ── ND-500 memory: context block + macro program ──
            nd500Mem = new ArrayMicroMemory(8192);
            cpu.Memory = nd500Mem;

            // Context slots are 32-bit big-endian cells at ctx + 4*(slot-1); the
            // load table order (010423-010457) is P, L, B, R, X#0-3, AM#0-3,
            // AL#0-3, S1, AL#16, AL#17, AM#7, LL, ...
            nd500Mem.Write(CtxBase + 0, 4, ProgramBase);        // slot 1: P
            nd500Mem.Write(CtxBase + 4, 4, 0x00001111);         // slot 2: L
            nd500Mem.Write(CtxBase + 8, 4, 0x00002222);         // slot 3: B
            nd500Mem.Write(CtxBase + 12, 4, 0x00003333);        // slot 4: R
            nd500Mem.Write(CtxBase + 16, 4, 0x11111111);        // slot 5: X#0 = macro W1
            nd500Mem.Write(CtxBase + 20, 4, 0x22222222);        // slot 6: X#1 = macro W2
            nd500Mem.Write(CtxBase + 24, 4, 0xDEADBEEF);        // slot 7: X#2 = macro W3
            nd500Mem.Write(CtxBase + 28, 4, 0x0BADF00D);        // slot 8: X#3 = macro W4
            nd500Mem.Write(CtxBase + 32, 4, 0xA1A1A1A1);        // slot 9: AM#0 = macro A1
            nd500Mem.Write(CtxBase + 48, 4, 0xE1E1E1E1);        // slot 13: AL#0 = macro E1
            // Slot 17: S1 with the K flag (bit 8 - milestone 7, Registers.S1K)
            // set: the context load must deliver K and the stop-path context
            // save must round-trip it - K survives a context switch ONLY
            // because it lives inside the S1 slot (survey doc §2.1 evidence 6).
            nd500Mem.Write(CtxBase + 64, 4, Registers.S1K);     // slot 17: S1 (K = bit 8)
            nd500Mem.Write(CtxBase + 80, 4, LlSeed);            // slot 21 (ctx 120B): LL
            nd500Mem.Write(CtxBase + 84, 4, HlSeed);            // ctx 124B: HL (read at the stop, 012550)
            // TE cells (011576/011600/011602 chain) and the local-trap-enable
            // mask (ctx 170B) stay 0: local traps disabled -> the terminator's
            // illegal instruction STOPS the process (the answer-in-place model).

            // "W2 + W1; W1 + 2; <unmapped>" - the milestone-3a program, now
            // started the REAL way.
            nd500Mem.Bytes[ProgramBase + 0] = 0x55;             // W2 + W1 (opcode 125B, register R1)
            nd500Mem.Bytes[ProgramBase + 1] = 0xD0;
            nd500Mem.Bytes[ProgramBase + 2] = 0x54;             // W1 + 2 (opcode 124B, short constant)
            nd500Mem.Bytes[ProgramBase + 3] = 0x02;
            nd500Mem.Bytes[ProgramBase + 4] = 0x00;             // unmapped -> illegal trap (terminator)

            // ── ND-100 memory: one end-of-chain 3START message ──
            // Offsets verified against the header fetch 007615-007631: link at
            // 0-1 (32-bit), N5STA at 2, SENDE at 3, X5CPU at 4, X5ACT at 5,
            // MICFU at 6.
            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;                // link MOST = -1 (end of chain)
            m[MsgBase + 1] = 0xFFFF;                // link LEAST
            m[MsgBase + 2] = 1;                     // N5STA = 1 (MSGN500)
            m[MsgBase + 3] = 0;                     // SENDE
            m[MsgBase + 4] = X5Cpu;                 // X5CPU
            m[MsgBase + 5] = 0;                     // X5ACT
            m[MsgBase + 6] = 0x13;                  // MICFU = 23B 3START
            for (uint i = 7; i < 16; i++)
            {
                m[MsgBase + i] = 0;                 // answer/stop-record area, clean
            }

            nd3022.Activate(MsgBase);               // MAR := base, lock set, activate line up
            cpu.Regs.S2 = 1u << 5;                  // the activate trap bit (NEC-01 §3.17.3)
            return cpu;
        }

        /// <summary>
        /// Ticks the activated engine OUT of the IDLE spin (it parks INSIDE the
        /// RunUntil target range) into the activate handler, then runs the whole
        /// 3START cycle back to IDLE.
        /// </summary>
        private static void RunStartCycleToIdle(CpuND500UC cpu)
        {
            const int ActivateEntry = 0xF78;        // 007570B
            bool reachedHandler = false;
            for (int i = 0; i < 20 && !reachedHandler; i++)
            {
                cpu.Tick();
                reachedHandler = cpu.State.Mpc == ActivateEntry;
            }
            Assert.That(reachedHandler, Is.True,
                $"activate never dispatched; at CS {Convert.ToString(cpu.State.Mpc, 8)}B");
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 5000), Is.True,
                $"the 3START cycle must run back to IDLE; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B after {cpu.TickCount} ticks");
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

        /// <summary>
        /// THE MILESTONE: the whole 3START -> context load -> macro run -> trap
        /// stop -> answer-in-place cycle, real microcode start to finish, with
        /// the carved STATUS order and the carved stop record.
        /// </summary>
        [Test]
        public void Real3Start_ContextLoads_Runs_Stops_AndAnswersInPlace()
        {
            CpuND500UC cpu = ActivatedStart(out Nd3022Model nd3022, out ArrayMicroMemory nd500Mem);
            RunStartCycleToIdle(cpu);

            // ── 1. the context LOADED and the program RAN on it ──
            Assert.That(cpu.Regs.X[1], Is.EqualTo(0x33333333u), "W2 := ctx.W2 + ctx.W1 - context-loaded operands, real microcode add");
            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x11111113u), "W1 := ctx.W1 + 2");
            Assert.That(cpu.Regs.X[2], Is.EqualTo(0xDEADBEEFu), "W3 context-loaded, untouched by the program");
            Assert.That(cpu.Regs.X[3], Is.EqualTo(0x0BADF00Du), "W4 context-loaded, untouched");
            Assert.That(cpu.Regs.L, Is.EqualTo(0x00001111u), "L context-loaded (D,L - load slot 2)");
            Assert.That(cpu.Regs.B, Is.EqualTo(0x00002222u), "B context-loaded");
            Assert.That(cpu.Regs.R, Is.EqualTo(0x00003333u), "R context-loaded");
            Assert.That(cpu.Regs.Am[0], Is.EqualTo(0xA1A1A1A1u), "A1 (AM#0) context-loaded");
            Assert.That(cpu.Regs.Al[0], Is.EqualTo(0xE1E1E1E1u), "E1 (AL#0) context-loaded");
            Assert.That(cpu.Regs.P, Is.EqualTo(ProgramBase + 4), "P stopped at the terminator instruction");
            Assert.That(cpu.Regs.Am[8], Is.EqualTo((uint)(X5Cpu + 1)), "AM#10 = current process = X5CPU+1 (011500)");
            Assert.That(cpu.Regs.TrapForces, Is.EqualTo(1), "exactly one hardware trap force (the terminator)");
            Assert.That(cpu.Regs.S2, Is.Zero, "the sorter cleared the serviced trap bit");

            // ── K round-trip (milestone 7): the context S1 slot seeded K=1;
            // the load delivered it, the program's ST,SAVA saves (which clear
            // only the DATA-status group, never bit 8) left it alone, and the
            // stop's context save wrote it back to the S1 cell. ──
            Assert.That(cpu.Regs.S1 & Registers.S1K, Is.Not.Zero,
                "K (S1 bit 8) context-loaded and preserved across the run's ST,SAVA saves");
            Assert.That(nd500Mem.Read(CtxBase + 64, 4) & Registers.S1K, Is.Not.Zero,
                "K round-tripped into the stop's context save via the S1 slot");

            // The stop path reloads the limit pair from the context (012546-012550:
            // LL := ctx[120B], HL := ctx[124B]).
            Assert.That(cpu.Regs.Ll, Is.EqualTo(LlSeed), "LL from the context 120B cell");
            Assert.That(cpu.Regs.Hl, Is.EqualTo(HlSeed), "HL from the context 124B cell (stop-path reload)");

            // ── 2. the answered message: N5STA 3 + the carved stop record ──
            ushort[] m = nd3022.Nd100Memory;
            uint stopP = ProgramBase + 4;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "N5STA = 3 (ANSWER) - answered in place at the stop");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)2), "STOPR (message HW 11B) = 2, the trap-stop reason");
            Assert.That(((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11], Is.EqualTo(stopP),
                "restart P (HW 12B-13B) = the context 224B cell the writer stored at the stop");
            Assert.That(((uint)m[MsgBase + 12] << 16) | m[MsgBase + 13], Is.EqualTo(stopP),
                "P (HW 14B-15B) = the context 240B cell");
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x21),
                "TRAPN (HW 16B) = 41B - S2 bit 1 (illegal instruction) through the UCTF exponent extraction");

            // ── 3. the stop record's context-side cells ──
            Assert.That(nd500Mem.Read(CtxBase + 0x94, 4), Is.EqualTo(stopP), "ctx 224B = restart P");
            Assert.That(nd500Mem.Read(CtxBase + 0xA0, 4), Is.EqualTo(stopP), "ctx 240B = P at the stop");
            Assert.That(nd500Mem.Read(CtxBase + 0x98, 4), Is.EqualTo(0u),
                "ctx 230B (continuation flag) written at the stop, then cleared by the 010203 chain");

            // ── 4. the carved STATUS protocol: busy+lock for the WHOLE run ──
            List<Nd3022TraceEntry> t = nd3022.Trace;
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
            Assert.That(busySet, Is.GreaterThanOrEqualTo(0), "busy set");
            Assert.That(busySet, Is.LessThan(resetAct), "busy BEFORE reset-activate (007572 before 007573)");

            // The taken start path carries ZERO D,TAG orders: between the fetch's
            // N5STA := 2 and the stop's answer there is NO STATUS write at all -
            // busy and the lock stay up for the whole program run.
            int statusFetch = IndexOf(t, resetAct, Nd3022Op.DmaWrite, true, 2, true, MsgBase + 2);
            Assert.That(statusFetch, Is.GreaterThan(resetAct), "N5STA := 2 (WAITING) at the fetch");
            int answerWrite = IndexOf(t, statusFetch, Nd3022Op.DmaWrite, true, 3, true, MsgBase + 2);
            Assert.That(answerWrite, Is.GreaterThan(statusFetch), "N5STA := 3 only at the stop");
            for (int i = statusFetch; i < answerWrite; i++)
            {
                Assert.That(t[i].Op, Is.Not.EqualTo(Nd3022Op.WriteStatus),
                    $"NO STATUS write during the run (trace {i}) - the start path has zero D,TAG orders");
                if (t[i].Op == Nd3022Op.DmaWrite && t[i].Address == MsgBase + 2 && i > statusFetch)
                {
                    Assert.Fail("the message must stay at status 2 for the whole run");
                }
            }

            // ── 5. the stop's finished + queue-empty exit (carved order) ──
            int finishedSet = IndexOf(t, answerWrite, Nd3022Op.WriteStatus);
            Assert.That(finishedSet, Is.GreaterThan(answerWrite), "finished STATUS write after the answer");
            Assert.That(t[finishedSet].Value & Nd3022Model.StatusFinished, Is.Not.Zero, "finished set");
            Assert.That(t[finishedSet].Value & Nd3022Model.StatusBusy, Is.Not.Zero, "busy still up at the per-message finish");

            int marker = IndexOf(t, finishedSet, Nd3022Op.DmaWrite, true, 0xFFFF, true, 0);
            Assert.That(marker, Is.GreaterThan(finishedSet), "177777 queue-empty marker at word 0");
            int busyClear = IndexOf(t, marker, Nd3022Op.WriteStatus);
            Assert.That(busyClear, Is.GreaterThan(marker), "queue-empty busy-clear write");
            Assert.That(t[busyClear].Value & Nd3022Model.StatusBusy, Is.Zero, "busy cleared first");
            int finishedAgain = IndexOf(t, busyClear + 1, Nd3022Op.WriteStatus);
            Assert.That(finishedAgain, Is.GreaterThan(busyClear), "finished set in a SEPARATE second write");
            Assert.That(t[finishedAgain].Value & Nd3022Model.StatusFinished, Is.Not.Zero);

            Assert.That(cpu.Regs.DselWrites[0x36D], Is.Zero, "no UNLOCK anywhere on the start/stop path");
            Assert.That(nd3022.Status & Nd3022Model.StatusLocked, Is.Not.Zero, "interface still locked");
            Assert.That(nd3022.Status & Nd3022Model.StatusBusy, Is.Zero, "busy down at exit");
            Assert.That(nd3022.Status & Nd3022Model.StatusFinished, Is.Not.Zero, "finished up at exit");

            // The X5CPU live cell was written at the header fetch (007626).
            Assert.That(IndexOf(t, resetAct, Nd3022Op.DmaWrite, true, X5Cpu, true, 0), Is.GreaterThan(resetAct),
                "X5CPU DMA-written to ND-100 word 0 at the fetch");

            // ── 6. IDLE again, and it stays there ──
            for (int i = 0; i < 50; i++)
            {
                cpu.Tick();
                Assert.That((int)cpu.State.Mpc, Is.InRange(IdleLow, IdleHigh),
                    $"left IDLE to CS {Convert.ToString(cpu.State.Mpc, 8)}B at spin tick {i}");
            }
        }

        /// <summary>
        /// Trace summary for the report/TICK-MODEL: ticks, distinct words and TAG
        /// strobes of the full 3START cycle.
        /// </summary>
        [Test]
        public void StartPath_Trace_Summary()
        {
            CpuND500UC cpu = ActivatedStart(out Nd3022Model nd3022, out _);

            int[] before = new int[ControlStore.WordCount];
            Array.Copy(cpu.ExecCount, before, before.Length);
            long ticksBefore = cpu.TickCount;

            RunStartCycleToIdle(cpu);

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
            TestContext.Out.WriteLine($"3START cycle ticks: {cpu.TickCount - ticksBefore}, distinct words: {distinct}, TAG strobes: {nd3022.Trace.Count}");
            TestContext.Out.WriteLine(sb.ToString());
            Assert.That(distinct, Is.GreaterThan(150), "the start+stop path is hundreds of words");
        }
    }
}
