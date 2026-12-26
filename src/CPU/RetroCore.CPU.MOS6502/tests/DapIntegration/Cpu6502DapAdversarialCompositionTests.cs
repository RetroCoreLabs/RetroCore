//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6502;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.DapIntegration
{
    /// <summary>
    /// Adversarial composition tests for the 6502 tracker — corrupted-return
    /// interleaved with nested unwind, recursion, and NMI-mid-corruption.
    /// Per ADR 0003 the tracker contract optimises for robustness (no crash,
    /// no infinite loop, no negative depth) over correctness visibility.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapAdversarialCompositionTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // ── Test 1: corrupted-return-during-nested-unwind ─────────────────
        // MAIN→SUB1→SUB2. SUB2 corrupts SUB1's pushed PCL then RTSs cleanly.
        // SUB1's RTS then pulls the corrupted PCL, lands at REDIRECT.
        //
        // Post-reset SP=$FD.
        // JSR $F020 at $F000: pushes mem[$01FD]=$F0, mem[$01FC]=$02 (PCL of $F002), SP=$FB.
        // JSR $F040 at $F020: pushes mem[$01FB]=$F0, mem[$01FA]=$22 (PCL of $F022), SP=$F9.
        // SUB2 writes $07 to $01FC → SUB1's RTS pulls $F007, +1 = $F008 (REDIRECT).
        //
        //   $F000  20 20 F0     JSR  $F020 (SUB1)
        //   $F003-$F007  EA pad
        //   $F008  A9 EE        LDA  #$EE          ; REDIRECT
        //   $F00A  4C 0A F0     JMP  $F00A         ; idle
        //   $F020  20 40 F0     JSR  $F040 (SUB2)
        //   $F023  60           RTS                ; SUB1 RTS (diverted)
        //   $F040  A9 07        LDA  #$07
        //   $F042  8D FC 01     STA  $01FC         ; corrupt SUB1's PCL
        //   $F045  60           RTS                ; SUB2 RTS (clean)
        private static byte[] CorruptedNestedUnwindProgram()
        {
            byte[] p = new byte[0x46];
            p[0x00] = 0x20; p[0x01] = 0x20; p[0x02] = 0xF0;
            p[0x03] = 0xEA; p[0x04] = 0xEA; p[0x05] = 0xEA; p[0x06] = 0xEA; p[0x07] = 0xEA;
            p[0x08] = 0xA9; p[0x09] = 0xEE;
            p[0x0A] = 0x4C; p[0x0B] = 0x0A; p[0x0C] = 0xF0;
            p[0x20] = 0x20; p[0x21] = 0x40; p[0x22] = 0xF0;
            p[0x23] = 0x60;
            p[0x40] = 0xA9; p[0x41] = 0x07;
            p[0x42] = 0x8D; p[0x43] = 0xFC; p[0x44] = 0x01;
            p[0x45] = 0x60;
            return p;
        }

        [Test]
        public void CorruptedReturnDuringNestedUnwind_TrackerStaysClean()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — corrupted-return during nested unwind",
                "MAIN→SUB1→SUB2; SUB2 rewrites SUB1's pushed PCL at $01FC, then RTSs cleanly to SUB1. " +
                "SUB1's RTS then pulls the corrupted PCL and lands at REDIRECT ($F008). Tracker must " +
                "(a) handle SUB2's clean return, (b) handle SUB1's diverted return without going " +
                "negative, (c) end at depth 0.");

            Generic6502Machine machine = new Generic6502Machine();
            byte[] prog = CorruptedNestedUnwindProgram();
            machine.MountProgram(prog);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF008, "REDIRECT");
            symbols.Add(0xF020, "SUB1");
            symbols.Add(0xF040, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            int maxDepthSeen = 0;
            for (int i = 0; i < 300; i++)
            {
                machine.MOS6502.ExecuteOne();
                if (tracker.Depth > maxDepthSeen) maxDepthSeen = tracker.Depth;
                Assert.That(tracker.Depth, Is.GreaterThanOrEqualTo(0),
                    "Tracker depth must NEVER go negative.");
                if (machine.MOS6502.Registers.A == 0xEE
                    && (uint)machine.MOS6502.Registers.PC == 0xF00A) break;
            }

            Assert.That(maxDepthSeen, Is.EqualTo(2));
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0xEE),
                "REDIRECT must have set A=$EE — SUB1's diverted RTS landed there.");
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After both RTSs (SUB2 clean, SUB1 redirected) — A=$EE, max depth=" + maxDepthSeen
                + ", final tracker depth=" + tracker.Depth);

            DapTestReporter.EndTest(Fixture,
                "Depth never negative ✅, max depth = 2 (MAIN→SUB1→SUB2) ✅, A=$EE ✅, drained ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // ── Test 2: self-modifying-return executed multiple times ─────────
        // 4-iteration loop where SUB stores into its own pushed PCL slot
        // (idempotent — same value). Tracker depth must oscillate 0→1→0
        // exactly 4 times.
        //
        // Post-reset SP=$FD. JSR pushes mem[$01FC]=PCL_of_(returnPc-1). The
        // return PC = address after JSR; if JSR is at $F005, return = $F008,
        // and the pushed PCL = $07 (low byte of $F007).
        //
        // We'll do: SUB writes $07 to $01FC — but only when JSR is at $F005.
        // For each loop iteration this is the same.
        //
        //   $F000  A2 04        LDX #$04           ; counter
        //   $F002  EA           NOP                ; (filler so JSR sits at $F005)
        //   $F003  EA           NOP
        //   $F004  EA           NOP                ; PC reaches here = $F005 next instruction
        //   ...too brittle. Let's restructure:
        //
        //   $F000  A2 04        LDX  #$04
        //   $F002  20 20 F0     JSR  $F020 (SUB)   ; return PC = $F005
        //   $F005  CA           DEX
        //   $F006  D0 FA        BNE  $F002        (offset -6: $F008 + (-6) = $F002)
        //   $F008  4C 08 F0     JMP  $F008        ; idle (sentinel: A=$DA)
        //
        //   $F020  A9 04        LDA #$04           ; redirect PCL = $04 (low of $F004 → +1 = $F005, no change)
        //   $F022  8D FC 01     STA  $01FC         ; idempotent (PCL slot already $04 from JSR-PC-1)
        //   $F025  A9 DA        LDA #$DA           ; sentinel
        //   $F027  60           RTS
        //
        // Wait — JSR is at $F002; return PC = $F005; pushed = PCL of $F004 = $04.
        // So mem[$01FC] starts as $04. STA writes $04 (same value). RTS pulls
        // $F004, +1 = $F005. Loop continues.
        private static byte[] SelfModifyingReturnLoopProgram()
        {
            byte[] p = new byte[0x28];
            p[0x00] = 0xA2; p[0x01] = 0x04;
            p[0x02] = 0x20; p[0x03] = 0x20; p[0x04] = 0xF0;
            p[0x05] = 0xCA;
            p[0x06] = 0xD0; p[0x07] = 0xFA;
            p[0x08] = 0x4C; p[0x09] = 0x08; p[0x0A] = 0xF0;
            p[0x20] = 0xA9; p[0x21] = 0x04;
            p[0x22] = 0x8D; p[0x23] = 0xFC; p[0x24] = 0x01;
            p[0x25] = 0xA9; p[0x26] = 0xDA;
            p[0x27] = 0x60;
            return p;
        }

        [Test]
        public void SelfModifyingReturn_RepeatedFourTimes_TrackerStable()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — self-modifying return executed 4 times in a loop",
                "A 4-iteration loop where each JSR into SUB does STA into its own pushed PCL slot " +
                "before RTSing. The control flow is unaffected (corruption is idempotent — PCL stays " +
                "$04) but the STA-into-stack path runs 4 times. Tracker must remain depth-stable: " +
                "0→1→0 exactly 4 times, never negative, never accumulating a leak.");

            Generic6502Machine machine = new Generic6502Machine();
            byte[] prog = SelfModifyingReturnLoopProgram();
            machine.MountProgram(prog);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF020, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.Cpu.ClearStopMode();

            int callsSeen = 0;
            int retsSeen = 0;
            int prevDepth = 0;
            for (int i = 0; i < 1000; i++)
            {
                machine.MOS6502.ExecuteOne();
                int d = tracker.Depth;
                Assert.That(d, Is.GreaterThanOrEqualTo(0));
                Assert.That(d, Is.LessThanOrEqualTo(1), "Single-level — depth must never exceed 1.");
                if (d > prevDepth) callsSeen++;
                else if (d < prevDepth) retsSeen++;
                prevDepth = d;
                if (machine.MOS6502.Registers.X == 0
                    && machine.MOS6502.Registers.A == 0xDA
                    && (uint)machine.MOS6502.Registers.PC == 0xF008) break;
            }

            Assert.That(machine.MOS6502.Registers.X, Is.EqualTo((byte)0x00), "Loop must run X down to 0.");
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0xDA), "Sentinel A=$DA.");
            Assert.That(callsSeen, Is.EqualTo(4), "Tracker observed exactly 4 OnCall transitions.");
            Assert.That(retsSeen, Is.EqualTo(4), "Tracker observed exactly 4 OnReturn transitions.");
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "Loop done — calls=" + callsSeen + ", rets=" + retsSeen
                + ", X=" + machine.MOS6502.Registers.X + ", A=$" + machine.MOS6502.Registers.A.ToString("X2"));

            DapTestReporter.EndTest(Fixture,
                "4× call/return cycles ✅, depth bounded 0/1 ✅, no leak ✅, sentinels match ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // ── Test 3: corrupted-recursion ───────────────────────────────────
        // RECUR is recursive. At the bottom (X=0) it rewrites the OUTERMOST
        // frame's pushed PCL — so the final RTS lands at REDIRECT instead of
        // resuming MAIN.
        //
        // Post-reset SP=$FD.
        // MAIN's JSR (at $F005) pushes return $F008 → mem[$01FD]=$F0, mem[$01FC]=$07, SP=$FB.
        // Each inner JSR (in RECUR) pushes return $F02A → mem[$01FB]=$F0, mem[$01FA]=$29, SP=$F9.
        // ...further recursion fills lower stack slots.
        //
        // At deepest (X=0) corrupt mem[$01FC]=$07 → $08. SUB1's RTS will pull
        // $F008+1 = $F009 (REDIRECT). Yes — flip $07 to $08.
        //
        //   $F000  A2 03        LDX  #$03          ; recursion depth = 3
        //   $F002  A9 00        LDA  #$00          ; clear A
        //   $F004  EA           NOP                ; filler so JSR sits at $F005
        //   $F005  20 20 F0     JSR  $F020 (RECUR)
        //   $F008  EA           NOP                ; original MAIN landing — corrupted
        //   $F009  A9 CC        LDA  #$CC          ; REDIRECT
        //   $F00B  4C 0B F0     JMP  $F00B         ; idle
        //
        //   $F020  CA           DEX                ; X--
        //   $F021  F0 06        BEQ  $F029         ; X==0 → corrupt + return
        //   $F023  20 20 F0     JSR  $F020         ; recurse
        //   $F026  4C 30 F0     JMP  $F030         ; jump to RTS
        //   $F029  A9 08        LDA  #$08          ; redirect PCL = $08
        //   $F02B  8D FC 01     STA  $01FC         ; corrupt outermost PCL ($07 → $08)
        //   $F02E  60           RTS                ; base-case exit
        //   $F030  60           RTS                ; recursive-branch exit (JMP target from $F026)
        //
        // Verify the program offsets: BEQ at $F021 with operand $06. Branch
        // taken: PC after BEQ = $F023, +6 = $F029. Good.
        // JMP at $F026 to $F030. Good.
        private static byte[] CorruptedRecursionProgram()
        {
            byte[] p = new byte[0x31];
            p[0x00] = 0xA2; p[0x01] = 0x03;
            p[0x02] = 0xA9; p[0x03] = 0x00;
            p[0x04] = 0xEA;
            p[0x05] = 0x20; p[0x06] = 0x20; p[0x07] = 0xF0;
            p[0x08] = 0xEA;
            p[0x09] = 0xA9; p[0x0A] = 0xCC;
            p[0x0B] = 0x4C; p[0x0C] = 0x0B; p[0x0D] = 0xF0;
            p[0x20] = 0xCA;
            p[0x21] = 0xF0; p[0x22] = 0x06;
            p[0x23] = 0x20; p[0x24] = 0x20; p[0x25] = 0xF0;
            p[0x26] = 0x4C; p[0x27] = 0x30; p[0x28] = 0xF0;
            p[0x29] = 0xA9; p[0x2A] = 0x08;
            p[0x2B] = 0x8D; p[0x2C] = 0xFC; p[0x2D] = 0x01;
            p[0x2E] = 0x60;       // RTS for the X=0 branch
            p[0x30] = 0x60;       // RTS for the recursive branch (via JMP at $F026)
            return p;
        }

        [Test]
        public void CorruptedRecursion_DeepUnwindWithCorruptedOuterFrame_StaysClean()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — corrupted-recursion (3-deep + outermost-frame corruption)",
                "RECUR recurses 3 deep. At the bottom (X=0) it rewrites the OUTERMOST frame's pushed " +
                "PCL slot at $01FC ($07 → $08) so the final RTS — which should resume MAIN at $F008 " +
                "— lands at REDIRECT ($F009 = pulled $F008 + 1). Middle and inner RTSs are clean.");

            Generic6502Machine machine = new Generic6502Machine();
            byte[] prog = CorruptedRecursionProgram();
            machine.MountProgram(prog);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF009, "REDIRECT");
            symbols.Add(0xF020, "RECUR");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state — X will be loaded to 3.");

            int maxDepth = 0;
            for (int i = 0; i < 500; i++)
            {
                machine.MOS6502.ExecuteOne();
                int d = tracker.Depth;
                if (d > maxDepth) maxDepth = d;
                Assert.That(d, Is.GreaterThanOrEqualTo(0));
                if (machine.MOS6502.Registers.A == 0xCC
                    && (uint)machine.MOS6502.Registers.PC == 0xF00B) break;
            }

            Assert.That(maxDepth, Is.EqualTo(3),
                "Maximum depth = 3 (MAIN's JSR + 2 recursive RECUR JSRs).");
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0xCC),
                "REDIRECT must have set A=$CC — proves outermost RTS diverted.");
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After corrupted-recursion run — A=$CC, max depth=" + maxDepth
                + ", final tracker depth=" + tracker.Depth);

            DapTestReporter.EndTest(Fixture,
                "Max depth = 3 ✅, depth never negative ✅, A=$CC (REDIRECT) ✅, drained ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // ── Test 4: NMI-during-corrupted-unwind ──────────────────────────
        // SUB corrupts its own pushed PCL, NMI fires just before SUB's RTS,
        // handler RTIs back into SUB at the RTS, RTS lands at REDIRECT.
        //
        // Post-reset SP=$FD. JSR at $F003 pushes mem[$01FC]=$05 (PCL of $F005, JSR-last-byte), mem[$01FD]=$F0.
        // RTS pulls $F005, +1 = $F006. So original return = $F006.
        // To corrupt: write $07 to $01FC → RTS pulls $F007, +1 = $F008 (REDIRECT).
        //
        //   $F000  EA           NOP                ; pad so JSR is at $F003 producing return $F006
        //   Actually we don't need fixed positions. Use:
        //   $F000  20 20 F0     JSR  $F020 (SUB)   ; JSR at $F000, return PC = $F003
        //   $F003  EA           NOP                ; original — never reached
        //   $F004  EA           NOP
        //   $F005  A9 DD        LDA  #$DD          ; REDIRECT
        //   $F007  4C 07 F0     JMP  $F007         ; idle
        //   $F020  A9 04        LDA  #$04          ; redirect PCL (so RTS goes to $F005)
        //                                          ; pushed PCL was $02 (PCL of $F002). +1 = $F003.
        //                                          ; We want RTS → $F005 → pulled = $F004 → write $04.
        //   $F022  8D FC 01     STA  $01FC         ; corrupt
        //   $F025  60           RTS                ; pulls $F004, +1 = $F005 (REDIRECT)
        //   $F040  40           RTI                ; NMI handler — single RTI
        //
        // NMI vector at $FFFA/$FFFB → $F040.
        private static byte[] NmiDuringCorruptedUnwindProgram()
        {
            byte[] p = new byte[0x41];
            p[0x00] = 0x20; p[0x01] = 0x20; p[0x02] = 0xF0;
            p[0x03] = 0xEA;
            p[0x04] = 0xEA;
            p[0x05] = 0xA9; p[0x06] = 0xDD;
            p[0x07] = 0x4C; p[0x08] = 0x07; p[0x09] = 0xF0;
            p[0x20] = 0xA9; p[0x21] = 0x04;
            p[0x22] = 0x8D; p[0x23] = 0xFC; p[0x24] = 0x01;
            p[0x25] = 0x60;
            p[0x40] = 0x40;
            return p;
        }

        [Test]
        public void NmiDuringCorruptedUnwind_TrackerSurvivesInterleave()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — NMI fires DURING a corrupted-return unwind",
                "SUB corrupts its pushed PCL, then NMI fires before the RTS. NMI handler is a single " +
                "RTI at $F040. Sequence: JSR→SUB→STA→NMI→handler-RTI→corrupted-RTS→REDIRECT. Tracker " +
                "must handle the interleaved push (JSR frame) + push (NMI frame) + pop (RTI) + pop " +
                "(corrupted RTS) without going negative, and drain to 0.");

            Generic6502Machine machine = new Generic6502Machine();
            byte[] prog = NmiDuringCorruptedUnwindProgram();
            machine.MountProgram(prog);
            machine.Bus.WriteMemory(0xFFFA, 0x40);
            machine.Bus.WriteMemory(0xFFFB, 0xF0);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF005, "REDIRECT");
            symbols.Add(0xF020, "SUB");
            symbols.Add(0xF040, "NMIH");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Run until SUB's RTS is the next instruction (PC = $F025), then
            // raise NMI. We need to wait until AFTER the STA at $F022 commits.
            int safety = 100;
            bool trapped = false;
            int prevDepth = 0;
            int callCount = 0;
            int retCount = 0;
            while (safety-- > 0)
            {
                machine.MOS6502.ExecuteOne();
                int d = tracker.Depth;
                if (d > prevDepth) callCount += (d - prevDepth);
                else if (d < prevDepth) retCount += (prevDepth - d);
                prevDepth = d;
                Assert.That(d, Is.GreaterThanOrEqualTo(0));
                uint pc = machine.MOS6502.Registers.PC;
                if (!trapped && pc == 0xF025)
                {
                    // About to execute RTS; raise NMI now so it fires before RTS.
                    machine.Cpu.RaiseInterrupt(IrqType.NMI);
                    trapped = true;
                }
                if (machine.MOS6502.Registers.A == 0xDD
                    && (uint)machine.MOS6502.Registers.PC == 0xF007) break;
            }

            Assert.That(trapped, Is.True, "Test must have raised NMI at $F025.");
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0xDD),
                "REDIRECT must have set A=$DD — corrupted RTS landed there after NMI returned.");
            Assert.That(callCount, Is.GreaterThanOrEqualTo(1),
                "Tracker observed at least the SUB JSR push.");
            Assert.That(retCount, Is.GreaterThanOrEqualTo(1),
                "Tracker observed at least the SUB corrupted-RTS pop.");
            // Per the 2026-05-29 fix, ServiceRTI now calls OnReturn.
            // Sequence: +1 JSR push, +1 NMI push, -1 RTI pop, -1 corrupted-RTS pop.
            // Net depth = 0.
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "RTI now notifies the tracker — JSR + NMI = 2 pushes, RTI + corrupted-RTS = 2 pops, net = 0.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After full interleave — A=$DD, calls=" + callCount
                + ", rets=" + retCount + ", final tracker depth=" + tracker.Depth);

            DapTestReporter.EndTest(Fixture,
                "NMI serviced mid-SUB ✅, calls + rets observed ✅, "
                + "corrupted-RTS landed at REDIRECT (A=$DD) ✅, tracker drained ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
