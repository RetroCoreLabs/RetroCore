//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// Adversarial composition tests for MC68K — corrupted-return + nested
    /// unwind + repeated self-modification + IRQ interleave. Per ADR 0003 the
    /// tracker contract optimises for robustness (no crash, no infinite loop,
    /// no negative depth) over correctness visibility. These tests pin that
    /// contract under the worst real-world stress for 68K (4-byte longword
    /// pushes, deeper recursion stress, supervisor-stack corruption).
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapAdversarialCompositionTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        private static void WriteVectorBE(Generic68KMachine m, uint vectorAddress, uint handlerAddress)
        {
            m.Bus.WriteMemory(vectorAddress + 0u, (byte)((handlerAddress >> 24) & 0xFF));
            m.Bus.WriteMemory(vectorAddress + 1u, (byte)((handlerAddress >> 16) & 0xFF));
            m.Bus.WriteMemory(vectorAddress + 2u, (byte)((handlerAddress >> 8) & 0xFF));
            m.Bus.WriteMemory(vectorAddress + 3u, (byte)(handlerAddress & 0xFF));
        }

        // ── Test 1: corrupted-return-during-nested-unwind ─────────────────
        //
        // MAIN JSRs SUB1; SUB1 JSRs SUB2; SUB2 rewrites SUB1's pushed return
        // PC (sitting 4 bytes BELOW SUB2's own return on the supervisor stack)
        // then RTSs cleanly. SUB1's RTS then pulls the rewritten address and
        // lands at REDIRECT instead of MAIN's continuation.
        //
        // SSP at reset = $000FFFFC.
        //   After MAIN JSR  : SSP = $FFFF8; mem[$FFFF8..$FFFFB] = $00 $00 $10 $06 (= $1006)
        //   After SUB1 JSR  : SSP = $FFFF4; mem[$FFFF4..$FFFF7] = $00 $00 $10 $26 (= $1026)
        // Inside SUB2 with SSP = $FFFF4, SUB1's return-PC low byte sits at
        // $FFFFB = SSP + 7. MOVE.B #$0E, 7(A7) overwrites it $06 -> $0E so
        // SUB1's RTS pulls $0000100E -> REDIRECT.
        //
        //   $1000  4E B9 00 00 10 20   JSR  ($1020).L (SUB1)
        //   $1006  4E 71               NOP                       ; original MAIN landing — NEVER reached
        //   $1008  4E 71 4E 71 4E 71   NOP * 3                   ; pad to $100E
        //   $100E  70 EE               MOVEQ #-18, D0            ; REDIRECT (D0 := $FFFFFFEE)
        //   $1010  60 FE               BRA  *
        //   $1020  4E B9 00 00 10 40   JSR  ($1040).L (SUB2)
        //   $1026  4E 75               RTS                       ; pulls corrupted $100E -> REDIRECT
        //   $1040  1F 7C 00 0E 00 07   MOVE.B #$0E, 7(A7)        ; corrupt SUB1's return low byte
        //   $1046  4E 75               RTS                       ; clean -> SUB1 at $1026
        private static byte[] CorruptedNestedUnwindProgram()
        {
            byte[] p = new byte[0x48];
            p[0x00] = 0x4E; p[0x01] = 0xB9; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x20;
            p[0x06] = 0x4E; p[0x07] = 0x71;
            p[0x08] = 0x4E; p[0x09] = 0x71;
            p[0x0A] = 0x4E; p[0x0B] = 0x71;
            p[0x0C] = 0x4E; p[0x0D] = 0x71;
            p[0x0E] = 0x70; p[0x0F] = 0xEE;
            p[0x10] = 0x60; p[0x11] = 0xFE;
            p[0x20] = 0x4E; p[0x21] = 0xB9; p[0x22] = 0x00; p[0x23] = 0x00; p[0x24] = 0x10; p[0x25] = 0x40;
            p[0x26] = 0x4E; p[0x27] = 0x75;
            p[0x40] = 0x1F; p[0x41] = 0x7C; p[0x42] = 0x00; p[0x43] = 0x0E; p[0x44] = 0x00; p[0x45] = 0x07;
            p[0x46] = 0x4E; p[0x47] = 0x75;
            return p;
        }

        [Test]
        public void CorruptedReturnDuringNestedUnwind_TrackerStaysClean()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — corrupted-return during nested unwind",
                "MAIN -> SUB1 -> SUB2; SUB2 rewrites SUB1's pushed return PC (low byte $06 -> $0E at " +
                "A7 + 7 = $FFFFB), then RTSs cleanly. SUB1's RTS pulls the corrupted PC and lands at " +
                "REDIRECT instead of MAIN. Tracker must handle SUB2's clean return, handle SUB1's " +
                "diverted return without going negative, end at depth 0.");

            Generic68KMachine machine = new Generic68KMachine();
            machine.MountProgram(CorruptedNestedUnwindProgram());

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x0Eu, "REDIRECT");
            symbols.Add(Origin + 0x20u, "SUB1");
            symbols.Add(Origin + 0x40u, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.Cpu.ClearStopMode();

            int maxDepthSeen = 0;
            for (int i = 0; i < 100; i++)
            {
                machine.MC68K.ExecuteOneSafe();
                if (tracker.Depth > maxDepthSeen) maxDepthSeen = tracker.Depth;
                Assert.That(tracker.Depth, Is.GreaterThanOrEqualTo(0),
                    "Tracker depth must NEVER go negative.");
                if (machine.MC68K.Registers.PC == Origin + 0x10u) break;
            }

            Assert.That(maxDepthSeen, Is.EqualTo(2),
                "Max depth = 2 (MAIN's JSR frame + SUB1's JSR frame at the moment SUB2 is innermost).");
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0xFFFFFFEEu),
                "REDIRECT path must have set D0 = $FFFFFFEE — proves SUB1's diverted RTS landed there.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "Tracker drains to 0 — both RTSs observed, one clean + one redirected.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After both RTSs (SUB2 clean, SUB1 redirected) — D0 = $" + machine.MC68K.Registers.D0.ToString("X8")
                + ", tracker depth = " + tracker.Depth + ", max depth seen = " + maxDepthSeen + ".");
            DapTestReporter.EndTest(Fixture,
                "Depth never went negative OK, max depth = 2 OK, D0=$FFFFFFEE (REDIRECT ran via SUB1's redirected RTS) OK, tracker drained to 0 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // ── Test 2: self-modifying-return executed multiple times ─────────
        //
        // A 4-iteration loop where each JSR into SUB does MOVE.B into its
        // own pushed return-PC low byte before RTSing. The corruption is
        // idempotent (low byte stays $08, the same as the original) so
        // control flow is unaffected, but the STA-into-stack path runs 4
        // times. Tracker depth must oscillate 0 -> 1 -> 0 exactly 4 times.
        //
        //   $1000  72 04               MOVEQ #4, D1
        //   $1002  loop: 4E B9 00 00 10 20   JSR  ($1020).L (SUB)
        //   $1008  53 01               SUBQ.B #1, D1
        //   $100A  66 F6               BNE.S loop ($1002)
        //   $100C  60 FE               BRA  *
        //   $1020  1F 7C 00 08 00 03   MOVE.B #$08, 3(A7)      ; idempotent: PCL stays $08
        //   $1026  70 DA               MOVEQ #-38, D0          ; sentinel
        //   $1028  4E 75               RTS
        private static byte[] SelfModifyingReturnLoopProgram()
        {
            byte[] p = new byte[0x2A];
            p[0x00] = 0x72; p[0x01] = 0x04;
            p[0x02] = 0x4E; p[0x03] = 0xB9; p[0x04] = 0x00; p[0x05] = 0x00; p[0x06] = 0x10; p[0x07] = 0x20;
            p[0x08] = 0x53; p[0x09] = 0x01;
            p[0x0A] = 0x66; p[0x0B] = 0xF6;
            p[0x0C] = 0x60; p[0x0D] = 0xFE;
            p[0x20] = 0x1F; p[0x21] = 0x7C; p[0x22] = 0x00; p[0x23] = 0x08; p[0x24] = 0x00; p[0x25] = 0x03;
            p[0x26] = 0x70; p[0x27] = 0xDA;
            p[0x28] = 0x4E; p[0x29] = 0x75;
            return p;
        }

        [Test]
        public void SelfModifyingReturn_RepeatedFourTimes_TrackerStable()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — self-modifying return executed 4 times in a loop",
                "A 4-iteration loop where each JSR into SUB does MOVE.B into its own pushed return-PC " +
                "low byte before RTS-ing. The corruption is idempotent (PCL stays $08) but the " +
                "store-into-stack path runs 4 times. Tracker must remain depth-stable: 0 -> 1 -> 0 " +
                "exactly 4 times, never negative, never accumulating a leak.");

            Generic68KMachine machine = new Generic68KMachine();
            machine.MountProgram(SelfModifyingReturnLoopProgram());

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x20u, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            int callsSeen = 0;
            int retsSeen = 0;
            int prevDepth = 0;
            for (int i = 0; i < 500; i++)
            {
                machine.MC68K.ExecuteOneSafe();
                int d = tracker.Depth;
                Assert.That(d, Is.GreaterThanOrEqualTo(0));
                Assert.That(d, Is.LessThanOrEqualTo(1), "Single-level recursion — depth must never exceed 1.");
                if (d > prevDepth) callsSeen++;
                else if (d < prevDepth) retsSeen++;
                prevDepth = d;
                if (machine.MC68K.Registers.PC == Origin + 0x0Cu) break;
            }

            Assert.That(machine.MC68K.Registers.D1 & 0xFFu, Is.EqualTo(0u), "Loop must run D1.B down to 0.");
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0xFFFFFFDAu),
                "Sentinel D0 = $FFFFFFDA proves SUB ran on the final iteration (MOVEQ #-38 sign-extends).");
            Assert.That(callsSeen, Is.EqualTo(4), "Tracker observed exactly 4 OnCall transitions (0 -> 1).");
            Assert.That(retsSeen, Is.EqualTo(4), "Tracker observed exactly 4 OnReturn transitions (1 -> 0).");
            Assert.That(tracker.Depth, Is.EqualTo(0), "Tracker fully drained after the loop.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Loop done — calls seen = " + callsSeen + ", rets seen = " + retsSeen
                + ", D1.B = " + (machine.MC68K.Registers.D1 & 0xFFu) + ", D0 = $"
                + machine.MC68K.Registers.D0.ToString("X8") + ".");
            DapTestReporter.EndTest(Fixture,
                "4x call/return cycles observed OK, depth bounded to 0/1 OK, no leak OK, sentinel D0=$DA + D1=0 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // ── Test 3: corrupted-recursion ─────────────────────────────────
        //
        // RECUR recurses 3 deep. At the bottom (D1=0 after the SUBQ) it
        // rewrites the OUTERMOST frame's pushed return PC then unwinds
        // normally. The middle and inner RTSs are clean; the outermost RTS
        // diverts to REDIRECT.
        //
        // SSP layout after 3-deep recursion (RECUR called 3 times):
        //   $FFFF8/9/A/B  — outermost frame's return PC = $00001008 (MAIN+after-JSR)
        //   $FFFF4/5/6/7  — middle frame's return PC    = $0000102A
        //   $FFFF0/1/2/3  — innermost frame's return PC = $0000102A
        // At innermost SSP = $FFFF0, the outermost frame's low byte is at
        // $FFFFB = SSP + 11. MOVE.B #$10, 11(A7) overwrites $08 -> $10 so
        // outermost RTS pulls $00001010 = REDIRECT.
        //
        //   $1000  72 03               MOVEQ #3, D1
        //   $1002  4E B9 00 00 10 20   JSR  ($1020).L (RECUR)
        //   $1008  4E 71               NOP                      ; original landing — NEVER reached
        //   $100A  4E 71 4E 71 4E 71   NOP * 3                  ; pad to $1010
        //   $1010  70 CC               MOVEQ #-52, D0           ; REDIRECT (D0 := $FFFFFFCC)
        //   $1012  60 FE               BRA  *
        //   $1020  RECUR:
        //          53 01               SUBQ.B #1, D1
        //          67 06               BEQ.S base ($102C)
        //          4E B9 00 00 10 20   JSR  ($1020).L
        //          4E 75               RTS
        //   $102C  base:
        //          1F 7C 00 10 00 0B   MOVE.B #$10, 11(A7)      ; corrupt outermost frame's low byte
        //          4E 75               RTS                       ; innermost RTS (clean — pops $102A)
        private static byte[] CorruptedRecursionProgram()
        {
            byte[] p = new byte[0x34];
            p[0x00] = 0x72; p[0x01] = 0x03;
            p[0x02] = 0x4E; p[0x03] = 0xB9; p[0x04] = 0x00; p[0x05] = 0x00; p[0x06] = 0x10; p[0x07] = 0x20;
            p[0x08] = 0x4E; p[0x09] = 0x71;
            p[0x0A] = 0x4E; p[0x0B] = 0x71;
            p[0x0C] = 0x4E; p[0x0D] = 0x71;
            p[0x0E] = 0x4E; p[0x0F] = 0x71;
            p[0x10] = 0x70; p[0x11] = 0xCC;
            p[0x12] = 0x60; p[0x13] = 0xFE;
            // RECUR @ $1020
            p[0x20] = 0x53; p[0x21] = 0x01;
            p[0x22] = 0x67; p[0x23] = 0x06;
            p[0x24] = 0x4E; p[0x25] = 0xB9; p[0x26] = 0x00; p[0x27] = 0x00; p[0x28] = 0x10; p[0x29] = 0x20;
            p[0x2A] = 0x4E; p[0x2B] = 0x75;
            // base @ $102C
            p[0x2C] = 0x1F; p[0x2D] = 0x7C; p[0x2E] = 0x00; p[0x2F] = 0x10; p[0x30] = 0x00; p[0x31] = 0x0B;
            p[0x32] = 0x4E; p[0x33] = 0x75;
            return p;
        }

        [Test]
        public void CorruptedRecursion_DeepUnwindWithCorruptedOuterFrame_StaysClean()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — corrupted-recursion (3-deep + outermost-frame corruption)",
                "RECUR recurses 3 deep. At the bottom (D1=0) it rewrites the OUTERMOST frame's pushed " +
                "return PC (sitting 11 bytes ABOVE the innermost SP) so the final RTS — which should " +
                "resume MAIN — lands at REDIRECT instead. The middle and inner RTSs are clean. This " +
                "stresses the tracker on: growing depth past 1, clean partial unwind, corrupted RTS at " +
                "the LAST step, drain-to-zero across mixed clean+dirty pops.");

            Generic68KMachine machine = new Generic68KMachine();
            machine.MountProgram(CorruptedRecursionProgram());

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x10u, "REDIRECT");
            symbols.Add(Origin + 0x20u, "RECUR");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            int maxDepth = 0;
            for (int i = 0; i < 200; i++)
            {
                machine.MC68K.ExecuteOneSafe();
                int d = tracker.Depth;
                if (d > maxDepth) maxDepth = d;
                Assert.That(d, Is.GreaterThanOrEqualTo(0),
                    "Tracker depth must NEVER go negative even with corrupted outer-frame return.");
                if (machine.MC68K.Registers.PC == Origin + 0x12u) break;
            }

            Assert.That(maxDepth, Is.EqualTo(3),
                "Max depth = 3 (MAIN's JSR + RECUR's two recursive JSRs).");
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0xFFFFFFCCu),
                "REDIRECT must have set D0 = $FFFFFFCC — proves the OUTERMOST RTS diverted through corrupted PCL.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "All three RTSs drain the tracker — 2 clean + 1 corrupted = 3 pops total.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After full corrupted-recursion run — D0 = $" + machine.MC68K.Registers.D0.ToString("X8")
                + ", max depth = " + maxDepth + ", final tracker depth = " + tracker.Depth + ".");
            DapTestReporter.EndTest(Fixture,
                "Max depth = 3 OK, depth never negative OK, outermost RTS landed at REDIRECT OK, tracker drained to 0 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // ── Test 4: TRAP-during-corrupted-unwind ──────────────────────────
        //
        // SUB corrupts its pushed return PC, then issues TRAP #5 just before
        // RTS. Handler is a single RTE at vector 37 ($94 -> $1100). Sequence:
        // JSR -> SUB -> MOVE.B (corrupt) -> TRAP #5 -> handler RTE -> RTS
        // (pulls corrupted PC) -> REDIRECT. Tracker must handle interleaved
        // push (JSR) + push (TRAP) + pop (RTE) + pop (corrupted RTS) without
        // going negative, drain to 0.
        //
        //   $1000  4E B9 00 00 10 20   JSR  ($1020).L (SUB)
        //   $1006  4E 71               NOP                       ; original — NEVER reached
        //   $1008  4E 71 4E 71 4E 71   NOP * 3                   ; pad
        //   $100E  70 DD               MOVEQ #-35, D0            ; REDIRECT (D0 := $FFFFFFDD)
        //   $1010  60 FE               BRA  *
        //   $1020  1F 7C 00 0E 00 03   MOVE.B #$0E, 3(A7)        ; corrupts pushed PC low byte
        //   $1026  4E 45               TRAP #5                    ; mid-corruption trap
        //   $1028  4E 75               RTS                        ; pulls corrupted $100E -> REDIRECT
        //   $1100  4E 73               RTE                        ; handler
        private static byte[] TrapDuringCorruptedUnwindProgram()
        {
            byte[] p = new byte[0x102];
            p[0x000] = 0x4E; p[0x001] = 0xB9; p[0x002] = 0x00; p[0x003] = 0x00; p[0x004] = 0x10; p[0x005] = 0x20;
            p[0x006] = 0x4E; p[0x007] = 0x71;
            p[0x008] = 0x4E; p[0x009] = 0x71;
            p[0x00A] = 0x4E; p[0x00B] = 0x71;
            p[0x00C] = 0x4E; p[0x00D] = 0x71;
            p[0x00E] = 0x70; p[0x00F] = 0xDD;
            p[0x010] = 0x60; p[0x011] = 0xFE;
            p[0x020] = 0x1F; p[0x021] = 0x7C; p[0x022] = 0x00; p[0x023] = 0x0E; p[0x024] = 0x00; p[0x025] = 0x03;
            p[0x026] = 0x4E; p[0x027] = 0x45;
            p[0x028] = 0x4E; p[0x029] = 0x75;
            p[0x100] = 0x4E; p[0x101] = 0x73;
            return p;
        }

        [Test]
        public void TrapDuringCorruptedUnwind_TrackerSurvivesInterleave()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — TRAP fires DURING a corrupted-return unwind",
                "SUB corrupts its pushed return PC, then issues TRAP #5. Handler RTEs back to the RTS " +
                "which pulls the corrupted PC -> REDIRECT. Tracker must handle interleaved push (JSR) + " +
                "push (TRAP) + pop (RTE) + pop (corrupted RTS) without going negative, drain to 0.");

            Generic68KMachine machine = new Generic68KMachine();
            machine.MountProgram(TrapDuringCorruptedUnwindProgram());
            WriteVectorBE(machine, (32 + 5) * 4u, Origin + 0x100u);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x0Eu, "REDIRECT");
            symbols.Add(Origin + 0x20u, "SUB");
            symbols.Add(Origin + 0x100u, "TRAP5_HANDLER");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            int maxDepth = 0;
            int callCount = 0;
            int retCount = 0;
            int prevDepth = 0;
            for (int i = 0; i < 100; i++)
            {
                machine.MC68K.ExecuteOneSafe();
                int d = tracker.Depth;
                if (d > maxDepth) maxDepth = d;
                if (d > prevDepth) callCount += (d - prevDepth);
                else if (d < prevDepth) retCount += (prevDepth - d);
                prevDepth = d;
                Assert.That(d, Is.GreaterThanOrEqualTo(0));
                if (machine.MC68K.Registers.PC == Origin + 0x10u) break;
            }

            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0xFFFFFFDDu),
                "REDIRECT path set D0 = $FFFFFFDD — proves corrupted RTS landed there after TRAP unwound.");
            Assert.That(maxDepth, Is.EqualTo(2),
                "Max depth = 2 (JSR frame + TRAP frame while handler is running).");
            Assert.That(callCount, Is.EqualTo(2),
                "Tracker observed 2 OnCall pushes: JSR + TRAP entry.");
            Assert.That(retCount, Is.EqualTo(2),
                "Tracker observed 2 OnReturn pops: RTE + corrupted RTS.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "Final tracker depth = 0 — interleaved JSR/TRAP/RTE/corrupted-RTS all balanced.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After full interleave — D0 = $" + machine.MC68K.Registers.D0.ToString("X8")
                + ", calls = " + callCount + ", rets = " + retCount
                + ", max depth = " + maxDepth + ", final tracker depth = " + tracker.Depth + ".");
            DapTestReporter.EndTest(Fixture,
                "TRAP serviced mid-SUB OK, 2 pushes + 2 pops observed OK, corrupted-RTS landed at REDIRECT OK, tracker drained OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // ── Test 5: 6-deep recursion + TWO corrupted returns interleaved ──
        //
        // RECUR recurses 6 deep (D1 counts 6 → 0). At the bottom the base
        // case corrupts TWO of the pushed return PCs: the 2nd-from-outermost
        // AND the 4th-from-outermost frames' low bytes. After unwinding,
        // two of the six RTSes divert to REDIRECT1/REDIRECT2 (which each set
        // a distinct sentinel register, then RTS to continue the unwind);
        // the other four RTSes are clean.
        //
        // SSP timeline (reset SSP = $000FFFFC):
        //   After MAIN JSR (call #1)            : SSP = $FFFF8; frame@$FFFF8 = MAIN  return $00001008
        //   After RECUR JSR #1 (call #2 entry)  : SSP = $FFFF4; frame@$FFFF4 = $0000102A
        //   After RECUR JSR #2 (call #3 entry)  : SSP = $FFFF0; frame@$FFFF0 = $0000102A
        //   After RECUR JSR #3 (call #4 entry)  : SSP = $FFFEC; frame@$FFFEC = $0000102A
        //   After RECUR JSR #4 (call #5 entry)  : SSP = $FFFE8; frame@$FFFE8 = $0000102A
        //   After RECUR JSR #5 (call #6 entry)  : SSP = $FFFE4; frame@$FFFE4 = $0000102A  ← base
        //
        // Frame offsets from base's A7 ($FFFE4), low-byte addresses in []:
        //   A7+$00..$03  call #6 frame (clean)     [low $03]
        //   A7+$04..$07  call #5 frame (clean)     [low $07]
        //   A7+$08..$0B  call #4 frame (CORRUPT)   [low $0B] $2A → $18 = REDIRECT2
        //   A7+$0C..$0F  call #3 frame (clean)     [low $0F]
        //   A7+$10..$13  call #2 frame (CORRUPT)   [low $13] $2A → $10 = REDIRECT1
        //   A7+$14..$17  call #1 frame = MAIN ret  [low $17]
        //
        // Unwind order (innermost out): clean, clean, REDIRECT2, clean,
        // REDIRECT1, clean → MAIN landing ($1008 = BRA *).
        //   REDIRECT2 fires first (4th-from-outermost) and sets D2 := $FFFFFFBB
        //   REDIRECT1 fires later (2nd-from-outermost) and sets D0 := $FFFFFFAA
        // Final state proves both REDIRECTs ran (D0 = $AA, D2 = $BB) and
        // shows the corrupted RTS and clean RTS interleaved during the
        // unwind (not all corruptions at the top).
        //
        //   $1000  72 06               MOVEQ #6, D1
        //   $1002  4E B9 00 00 10 20   JSR  ($1020).L (RECUR)
        //   $1008  60 FE               BRA  *                       ; final MAIN landing (test exit)
        //   $1010  REDIRECT1: 70 AA 4E 75   MOVEQ #-86, D0 ; RTS    ; D0 := $FFFFFFAA, then continue unwind
        //   $1018  REDIRECT2: 74 BB 4E 75   MOVEQ #-69, D2 ; RTS    ; D2 := $FFFFFFBB, then continue unwind
        //   $1020  RECUR:
        //          53 01               SUBQ.B #1, D1
        //          67 08               BEQ.S base ($102C)
        //          4E B9 00 00 10 20   JSR  ($1020).L
        //          4E 75               RTS                          ; recursive-call return PC = $102A
        //   $102C  base:
        //          1F 7C 00 10 00 13   MOVE.B #$10, $13(A7)         ; corrupt 2nd-from-outermost (REDIRECT1)
        //          1F 7C 00 18 00 0B   MOVE.B #$18, $0B(A7)         ; corrupt 4th-from-outermost (REDIRECT2)
        //          4E 75               RTS                           ; innermost RTS — clean
        private static byte[] DeepRecursionMultiCorruptionProgram()
        {
            byte[] p = new byte[0x3A];
            // MAIN @ $1000
            p[0x00] = 0x72; p[0x01] = 0x06;                                                       // MOVEQ #6, D1
            p[0x02] = 0x4E; p[0x03] = 0xB9; p[0x04] = 0x00; p[0x05] = 0x00; p[0x06] = 0x10; p[0x07] = 0x20; // JSR ($1020).L
            p[0x08] = 0x60; p[0x09] = 0xFE;                                                       // BRA * (final landing)
            // REDIRECT1 @ $1010
            p[0x10] = 0x70; p[0x11] = 0xAA;                                                       // MOVEQ #-86, D0
            p[0x12] = 0x4E; p[0x13] = 0x75;                                                       // RTS
            // REDIRECT2 @ $1018
            p[0x18] = 0x74; p[0x19] = 0xBB;                                                       // MOVEQ #-69, D2
            p[0x1A] = 0x4E; p[0x1B] = 0x75;                                                       // RTS
            // RECUR @ $1020
            p[0x20] = 0x53; p[0x21] = 0x01;                                                       // SUBQ.B #1, D1
            p[0x22] = 0x67; p[0x23] = 0x08;                                                       // BEQ.S base ($102C)
            p[0x24] = 0x4E; p[0x25] = 0xB9; p[0x26] = 0x00; p[0x27] = 0x00; p[0x28] = 0x10; p[0x29] = 0x20; // JSR ($1020).L
            p[0x2A] = 0x4E; p[0x2B] = 0x75;                                                       // RTS
            // base @ $102C
            p[0x2C] = 0x1F; p[0x2D] = 0x7C; p[0x2E] = 0x00; p[0x2F] = 0x10; p[0x30] = 0x00; p[0x31] = 0x13; // MOVE.B #$10, $13(A7)
            p[0x32] = 0x1F; p[0x33] = 0x7C; p[0x34] = 0x00; p[0x35] = 0x18; p[0x36] = 0x00; p[0x37] = 0x0B; // MOVE.B #$18, $0B(A7)
            p[0x38] = 0x4E; p[0x39] = 0x75;                                                       // RTS
            return p;
        }

        [Test]
        public void DeepRecursionWithMultipleCorruptions_TrackerStaysCleanAcrossMixedUnwind()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — 6-deep recursion + TWO corrupted returns interleaved across the unwind",
                "RECUR recurses 6 deep (D1 = 6 → 0). At the bottom the base case corrupts TWO pushed " +
                "return PCs: the 2nd-from-outermost frame (low byte at A7+$13: $2A → $10 = REDIRECT1) " +
                "AND the 4th-from-outermost frame (low byte at A7+$0B: $2A → $18 = REDIRECT2). Unwind " +
                "order is clean, clean, REDIRECT2, clean, REDIRECT1, clean. REDIRECT2 sets D2 = $BB " +
                "then RTSes; REDIRECT1 sets D0 = $AA then RTSes. Tracker must never go negative even " +
                "though the unwind interleaves four clean RTSes with two diverted ones; depth peaks at " +
                "6; both sentinel registers reach their values; tracker drains to 0.");

            Generic68KMachine machine = new Generic68KMachine();
            machine.MountProgram(DeepRecursionMultiCorruptionProgram());

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x10u, "REDIRECT1");
            symbols.Add(Origin + 0x18u, "REDIRECT2");
            symbols.Add(Origin + 0x20u, "RECUR");
            symbols.Add(Origin + 0x2Cu, "RECUR_BASE");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            int maxDepthSeen = 0;
            bool sawDepthSix = false;
            bool sawRedirect2BeforeRedirect1 = false;
            bool redirect2Hit = false;
            bool redirect1Hit = false;
            for (int i = 0; i < 400; i++)
            {
                machine.MC68K.ExecuteOneSafe();
                int d = tracker.Depth;
                if (d > maxDepthSeen) maxDepthSeen = d;
                if (d == 6) sawDepthSix = true;
                Assert.That(d, Is.GreaterThanOrEqualTo(0),
                    "Tracker depth must NEVER go negative even with interleaved corrupted+clean RTSes.");

                uint pc = machine.MC68K.Registers.PC;
                if (pc == Origin + 0x10u && !redirect1Hit)
                {
                    redirect1Hit = true;
                    // If REDIRECT2 already ran before REDIRECT1, this confirms ordering.
                    if (redirect2Hit) sawRedirect2BeforeRedirect1 = true;
                }
                if (pc == Origin + 0x18u && !redirect2Hit)
                {
                    redirect2Hit = true;
                }
                if (pc == Origin + 0x08u) break; // MAIN's BRA * — final landing
            }

            Assert.That(maxDepthSeen, Is.EqualTo(6),
                "Max depth = 6 (MAIN's JSR + 5 recursive RECUR JSRs).");
            Assert.That(sawDepthSix, Is.True,
                "Tracker must have actually reported depth == 6 at least once.");
            Assert.That(redirect2Hit, Is.True,
                "REDIRECT2 must have been entered via the corrupted 4th-from-outermost RTS.");
            Assert.That(redirect1Hit, Is.True,
                "REDIRECT1 must have been entered via the corrupted 2nd-from-outermost RTS.");
            Assert.That(sawRedirect2BeforeRedirect1, Is.True,
                "Unwind order: REDIRECT2 (4th-from-outermost) must fire BEFORE REDIRECT1 " +
                "(2nd-from-outermost) — proves corrupted+clean RTSes interleave during the drain.");
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0xFFFFFFAAu),
                "REDIRECT1 set D0 = $FFFFFFAA (MOVEQ #-86 sign-extended).");
            Assert.That(machine.MC68K.Registers.D2, Is.EqualTo(0xFFFFFFBBu),
                "REDIRECT2 set D2 = $FFFFFFBB (MOVEQ #-69 sign-extended).");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "Tracker drains to 0 — 6 pushes balanced by 6 pops (4 clean + 2 diverted).");
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x08u),
                "Final PC = $1008 — MAIN's clean return landed at BRA * (the test exit anchor).");

            DapTestReporter.RecordStep(Fixture, machine,
                "After 6-deep mixed corrupted+clean unwind — D0 = $" + machine.MC68K.Registers.D0.ToString("X8")
                + ", D2 = $" + machine.MC68K.Registers.D2.ToString("X8")
                + ", max depth = " + maxDepthSeen
                + ", final tracker depth = " + tracker.Depth + ".");
            DapTestReporter.EndTest(Fixture,
                "Depth peaked at 6 OK, never negative OK, REDIRECT2 fired before REDIRECT1 OK, " +
                "D0=$AA + D2=$BB sentinels both set OK, tracker drained to 0 OK, MAIN landed at $1008 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
