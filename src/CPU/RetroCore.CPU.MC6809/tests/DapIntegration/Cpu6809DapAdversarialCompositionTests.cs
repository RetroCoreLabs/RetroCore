//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// Adversarial composition for the 6809 — corrupted-return + nested
    /// unwind + repeated self-modification + SWI interleave. Per ADR 0003 the
    /// tracker contract optimises for robustness (no crash, no infinite loop,
    /// no negative depth) over correctness visibility. These tests pin that
    /// contract under the worst real-world stress.
    /// </summary>
    /// <remarks>
    /// 6809 BE push order on JSR: S--; mem[S]=PCL (high address); S--; mem[S]=PCH
    /// (low address). So after JSR, mem[S]=PCH, mem[S+1]=PCL. To corrupt the
    /// pushed return-PC low byte (PCL) the guest writes at the HIGHER address
    /// (S+offset+1).
    /// </remarks>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapAdversarialCompositionTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        private static void WriteVectorBE(Generic6809Machine m, ushort vectorAddress, ushort handlerAddress)
        {
            m.Bus.WriteMemory(vectorAddress, (byte)((handlerAddress >> 8) & 0xFF));
            m.Bus.WriteMemory((uint)(vectorAddress + 1), (byte)(handlerAddress & 0xFF));
        }

        // ── Test 1: corrupted-return-during-nested-unwind ─────────────────
        //
        // MAIN JSRs SUB1; SUB1 JSRs SUB2; SUB2 rewrites SUB1's pushed PCL
        // (sitting 2 bytes BELOW SUB2's frame on S, low byte at +3) then RTSs
        // cleanly. SUB1's RTS then pulls the rewritten address.
        //
        // S at reset = $FF00. After MAIN JSR (returnPc=$F007): S=$FEFE,
        //   mem[$FEFE]=$F0 (PCH), mem[$FEFF]=$07 (PCL).
        // After SUB1 JSR (returnPc=$F023): S=$FEFC, mem[$FEFC]=$F0, mem[$FEFD]=$23.
        // Inside SUB2: S=$FEFC; SUB1's PCL is at $FEFF = S+3.
        // STA $FEFF rewrites $07 -> $0E so SUB1's RTS pulls $F00E -> REDIRECT.
        //
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  BD F0 20     JSR  $F020 (SUB1)
        //   $F007  12           NOP                       ; original MAIN landing — NEVER reached
        //   $F008..$F00D  12*    NOP pad
        //   $F00E  86 EE        LDA  #$EE                 ; REDIRECT
        //   $F010  20 FE        BRA  *
        //   $F020  BD F0 40     JSR  $F040 (SUB2)         ; returnPc=$F023
        //   $F023  39           RTS                        ; pulls corrupted $F00E
        //   $F040  86 0E        LDA  #$0E
        //   $F042  B7 FE FF     STA  $FEFF                 ; corrupt SUB1's PCL
        //   $F045  39           RTS                        ; clean
        private static byte[] CorruptedNestedUnwindProgram()
        {
            byte[] p = new byte[0x46];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x20;
            p[0x07] = 0x12;
            p[0x08] = 0x12; p[0x09] = 0x12; p[0x0A] = 0x12; p[0x0B] = 0x12; p[0x0C] = 0x12; p[0x0D] = 0x12;
            p[0x0E] = 0x86; p[0x0F] = 0xEE;
            p[0x10] = 0x20; p[0x11] = 0xFE;
            p[0x20] = 0xBD; p[0x21] = 0xF0; p[0x22] = 0x40;
            p[0x23] = 0x39;
            p[0x40] = 0x86; p[0x41] = 0x0E;
            p[0x42] = 0xB7; p[0x43] = 0xFE; p[0x44] = 0xFF;
            p[0x45] = 0x39;
            return p;
        }

        [Test]
        public void CorruptedReturnDuringNestedUnwind_TrackerStaysClean()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — corrupted-return during nested unwind",
                "MAIN -> SUB1 -> SUB2; SUB2 rewrites SUB1's pushed PCL ($07 -> $0E at $FEFF), then " +
                "RTSs cleanly. SUB1's RTS pulls the corrupted PC and lands at REDIRECT. Tracker must " +
                "handle SUB2's clean return + SUB1's diverted return without going negative; end at depth 0.");

            Generic6809Machine machine = new Generic6809Machine();
            machine.MountProgram(CorruptedNestedUnwindProgram());

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF00E, "REDIRECT");
            symbols.Add(0xF020, "SUB1");
            symbols.Add(0xF040, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            int maxDepthSeen = 0;
            for (int i = 0; i < 100; i++)
            {
                machine.MC6809.ExecuteOne();
                if (tracker.Depth > maxDepthSeen) maxDepthSeen = tracker.Depth;
                Assert.That(tracker.Depth, Is.GreaterThanOrEqualTo(0),
                    "Tracker depth must NEVER go negative.");
                if ((uint)machine.MC6809.Registers.PC == 0xF010) break;
            }

            Assert.That(maxDepthSeen, Is.EqualTo(2),
                "Max depth = 2 (MAIN's JSR + SUB1's JSR at the moment SUB2 is innermost).");
            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0xEE),
                "REDIRECT path must have set A = $EE — proves SUB1's diverted RTS landed there.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "Tracker drains to 0 — both RTSs observed, one clean + one redirected.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After both RTSs — A = $" + machine.MC6809.Registers.A.ToString("X2")
                + ", tracker depth = " + tracker.Depth + ", max depth seen = " + maxDepthSeen + ".");
            DapTestReporter.EndTest(Fixture,
                "Depth never went negative OK, max depth = 2 OK, A=$EE (REDIRECT ran) OK, tracker drained to 0 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // ── Test 2: self-modifying-return executed 4 times in a loop ──────
        //
        // Each JSR into SUB does STA into its own pushed PCL ($F008 idempotent
        // value — same as the natural return PCL). Tracker depth oscillates
        // 0 -> 1 -> 0 exactly 4 times.
        //
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  C6 04        LDB  #4
        //   $F006  BD F0 20     JSR  $F020 (SUB)      ; returnPc=$F009
        //   $F009  5A           DECB
        //   $F00A  26 FA        BNE  -6 -> $F006     ; loop until B=0
        //   $F00C  20 FE        BRA  *
        //   $F020  86 09        LDA  #$09             ; idempotent PCL
        //   $F022  B7 FE FF     STA  $FEFF            ; rewrite (no-op)
        //   $F025  86 DA        LDA  #$DA             ; sentinel
        //   $F027  39           RTS
        private static byte[] SelfModifyingReturnLoopProgram()
        {
            byte[] p = new byte[0x29];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xC6; p[0x05] = 0x04;
            p[0x06] = 0xBD; p[0x07] = 0xF0; p[0x08] = 0x20;
            p[0x09] = 0x5A;
            p[0x0A] = 0x26; p[0x0B] = 0xFA;
            p[0x0C] = 0x20; p[0x0D] = 0xFE;
            p[0x20] = 0x86; p[0x21] = 0x09;
            p[0x22] = 0xB7; p[0x23] = 0xFE; p[0x24] = 0xFF;
            p[0x25] = 0x86; p[0x26] = 0xDA;
            p[0x27] = 0x39;
            return p;
        }

        [Test]
        public void SelfModifyingReturn_RepeatedFourTimes_TrackerStable()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — self-modifying return executed 4 times in a loop",
                "A 4-iteration loop where each JSR into SUB does STA into its own pushed return-PCL. " +
                "The corruption is idempotent (PCL stays $09) but the store path runs 4 times. " +
                "Tracker must remain depth-stable: 0 -> 1 -> 0 exactly 4 times.");

            Generic6809Machine machine = new Generic6809Machine();
            machine.MountProgram(SelfModifyingReturnLoopProgram());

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
            for (int i = 0; i < 500; i++)
            {
                machine.MC6809.ExecuteOne();
                int d = tracker.Depth;
                Assert.That(d, Is.GreaterThanOrEqualTo(0));
                Assert.That(d, Is.LessThanOrEqualTo(1), "Single-level call — depth must never exceed 1.");
                if (d > prevDepth) callsSeen++;
                else if (d < prevDepth) retsSeen++;
                prevDepth = d;
                if ((uint)machine.MC6809.Registers.PC == 0xF00C) break;
            }

            Assert.That(machine.MC6809.Registers.B, Is.EqualTo((byte)0), "Loop must run B down to 0.");
            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0xDA),
                "Sentinel A = $DA proves SUB ran on the final iteration.");
            Assert.That(callsSeen, Is.EqualTo(4), "Tracker observed exactly 4 OnCall transitions.");
            Assert.That(retsSeen, Is.EqualTo(4), "Tracker observed exactly 4 OnReturn transitions.");
            Assert.That(tracker.Depth, Is.EqualTo(0), "Tracker fully drained after the loop.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Loop done — calls = " + callsSeen + ", rets = " + retsSeen
                + ", B = " + machine.MC6809.Registers.B + ", A = $"
                + machine.MC6809.Registers.A.ToString("X2") + ".");
            DapTestReporter.EndTest(Fixture,
                "4x call/return cycles observed OK, depth bounded to 0/1 OK, no leak OK, A=$DA + B=0 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // ── Test 3: corrupted-recursion ─────────────────────────────────
        //
        // RECUR recurses 3 deep (A counts 3 -> 0). At the bottom the base case
        // rewrites the OUTERMOST frame's pushed PCL.
        //
        // S at reset = $FF00. After MAIN's JSR (returnPc=$F009): S=$FEFE,
        //   mem[$FEFE]=$F0, mem[$FEFF]=$09 (the byte to corrupt).
        // After RECUR JSR #1 (returnPc=$F02A): S=$FEFC, mem[$FEFC..D]=$F0 $2A.
        // After RECUR JSR #2 (returnPc=$F02A): S=$FEFA, mem[$FEFA..B]=$F0 $2A.
        // At innermost, S=$FEFA. Outermost PCL at $FEFF = S+5.
        // STA $FEFF rewrites $09 -> $11 so outermost RTS pulls $F011 = REDIRECT.
        //
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  86 03        LDA  #3
        //   $F006  BD F0 20     JSR  $F020 (RECUR)    ; returnPc=$F009
        //   $F009  12           NOP                    ; original — NEVER reached
        //   $F00A..$F010  pad
        //   $F011  86 CC        LDA  #$CC              ; REDIRECT
        //   $F013  20 FE        BRA  *
        //   $F020  RECUR:
        //          4A           DECA
        //          27 03        BEQ  +3 -> $F026     ; base case
        //          BD F0 20     JSR  $F020             ; recurse (returnPc=$F02A)
        //          39           RTS                     ; clean return
        //   $F026  base:
        //          86 11        LDA  #$11
        //          B7 FE FF     STA  $FEFF              ; corrupt outermost frame's PCL
        //          39           RTS                      ; innermost RTS — clean (pulls $F02A)
        private static byte[] CorruptedRecursionProgramFixed()
        {
            byte[] p = new byte[0x30];
            // MAIN
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;   // LDS #$FF00
            p[0x04] = 0x86; p[0x05] = 0x03;                                    // LDA #3
            p[0x06] = 0xBD; p[0x07] = 0xF0; p[0x08] = 0x20;                    // JSR $F020 (returnPc=$F009)
            p[0x09] = 0x12;                                                    // NOP — original, NEVER reached
            p[0x0A] = 0x12; p[0x0B] = 0x12; p[0x0C] = 0x12; p[0x0D] = 0x12;    // pad
            p[0x0E] = 0x12; p[0x0F] = 0x12; p[0x10] = 0x12;
            // REDIRECT @ $F011
            p[0x11] = 0x86; p[0x12] = 0xCC;                                    // LDA #$CC
            p[0x13] = 0x20; p[0x14] = 0xFE;                                    // BRA *
            // RECUR @ $F020
            p[0x20] = 0x4A;                                                    // DECA
            p[0x21] = 0x27; p[0x22] = 0x05;                                    // BEQ +5 -> $F028 (base)
            p[0x23] = 0xBD; p[0x24] = 0xF0; p[0x25] = 0x20;                    // JSR $F020 (recursive, returnPc=$F026)
            p[0x26] = 0x39;                                                    // RTS (recursive clean)
            p[0x27] = 0x12;                                                    // pad
            // base @ $F028
            p[0x28] = 0x86; p[0x29] = 0x11;                                    // LDA #$11
            p[0x2A] = 0xB7; p[0x2B] = 0xFE; p[0x2C] = 0xFF;                    // STA $FEFF (corrupt outermost PCL)
            p[0x2D] = 0x39;                                                    // RTS (innermost clean)
            return p;
        }

        [Test]
        public void CorruptedRecursion_DeepUnwindWithCorruptedOuterFrame_StaysClean()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — corrupted-recursion (3-deep + outermost-frame corruption)",
                "RECUR recurses 3 deep. At the bottom the base case rewrites the OUTERMOST frame's " +
                "pushed PCL (at $FEFF = innermost-S + 5) so the final RTS — which should resume MAIN " +
                "— lands at REDIRECT instead. The middle and inner RTSs are clean.");

            Generic6809Machine machine = new Generic6809Machine();
            machine.MountProgram(CorruptedRecursionProgramFixed());

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF011, "REDIRECT");
            symbols.Add(0xF020, "RECUR");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            int maxDepth = 0;
            for (int i = 0; i < 200; i++)
            {
                machine.MC6809.ExecuteOne();
                int d = tracker.Depth;
                if (d > maxDepth) maxDepth = d;
                Assert.That(d, Is.GreaterThanOrEqualTo(0),
                    "Tracker depth must NEVER go negative even with corrupted outer-frame return.");
                if ((uint)machine.MC6809.Registers.PC == 0xF013) break;
            }

            Assert.That(maxDepth, Is.EqualTo(3),
                "Max depth = 3 (MAIN's JSR + RECUR's two recursive JSRs).");
            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0xCC),
                "REDIRECT must have set A = $CC — proves the OUTERMOST RTS diverted through corrupted PCL.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "All three RTSs drain the tracker — 2 clean + 1 corrupted.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After full corrupted-recursion run — A = $" + machine.MC6809.Registers.A.ToString("X2")
                + ", max depth = " + maxDepth + ", final tracker depth = " + tracker.Depth + ".");
            DapTestReporter.EndTest(Fixture,
                "Max depth = 3 OK, depth never negative OK, outermost RTS landed at REDIRECT OK, tracker drained OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // ── Test 4: SWI-during-corrupted-unwind ────────────────────────
        //
        // SUB corrupts its pushed return PC, then issues SWI before RTS.
        // Handler is a single RTI at vector $FFFA -> $F100. Sequence: JSR ->
        // SUB -> STA (corrupt) -> SWI -> RTI -> RTS (pulls corrupted) -> REDIRECT.
        //
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  BD F0 20     JSR  $F020 (SUB)         ; returnPc=$F007
        //   $F007  12           NOP                       ; original — NEVER reached
        //   $F008..$F00D  pad
        //   $F00E  86 DD        LDA  #$DD                 ; REDIRECT
        //   $F010  20 FE        BRA  *
        //   $F020  86 0E        LDA  #$0E
        //   $F022  B7 FE FF     STA  $FEFF                ; corrupt PCL
        //   $F025  3F           SWI                        ; vector $FFFA -> $F100
        //   $F026  39           RTS                        ; pulls corrupted $F00E
        //   $F100  3B           RTI
        private static byte[] SwiDuringCorruptedUnwindProgram()
        {
            byte[] p = new byte[0x101];
            p[0x000] = 0x10; p[0x001] = 0xCE; p[0x002] = 0xFF; p[0x003] = 0x00;
            p[0x004] = 0xBD; p[0x005] = 0xF0; p[0x006] = 0x20;
            p[0x007] = 0x12;
            p[0x008] = 0x12; p[0x009] = 0x12; p[0x00A] = 0x12; p[0x00B] = 0x12; p[0x00C] = 0x12; p[0x00D] = 0x12;
            p[0x00E] = 0x86; p[0x00F] = 0xDD;
            p[0x010] = 0x20; p[0x011] = 0xFE;
            p[0x020] = 0x86; p[0x021] = 0x0E;
            p[0x022] = 0xB7; p[0x023] = 0xFE; p[0x024] = 0xFF;
            p[0x025] = 0x3F;
            p[0x026] = 0x39;
            p[0x100] = 0x3B;
            return p;
        }

        [Test]
        public void SwiDuringCorruptedUnwind_TrackerSurvivesInterleave()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — SWI fires DURING a corrupted-return unwind",
                "SUB corrupts its pushed return PCL, then issues SWI. Handler RTIs back to the RTS " +
                "which pulls the corrupted PC -> REDIRECT. Tracker must handle interleaved push (JSR) " +
                "+ push (SWI) + pop (RTI) + pop (corrupted RTS) without going negative; drain to 0.");

            Generic6809Machine machine = new Generic6809Machine();
            machine.MountProgram(SwiDuringCorruptedUnwindProgram());
            WriteVectorBE(machine, 0xFFFA, 0xF100);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF00E, "REDIRECT");
            symbols.Add(0xF020, "SUB");
            symbols.Add(0xF100, "SWI_HANDLER");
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
                machine.MC6809.ExecuteOne();
                int d = tracker.Depth;
                if (d > maxDepth) maxDepth = d;
                if (d > prevDepth) callCount += (d - prevDepth);
                else if (d < prevDepth) retCount += (prevDepth - d);
                prevDepth = d;
                Assert.That(d, Is.GreaterThanOrEqualTo(0));
                if ((uint)machine.MC6809.Registers.PC == 0xF010) break;
            }

            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0xDD),
                "REDIRECT path set A = $DD — proves corrupted RTS landed there after SWI unwound.");
            Assert.That(maxDepth, Is.EqualTo(2),
                "Max depth = 2 (JSR frame + SWI frame while handler is running).");
            Assert.That(callCount, Is.EqualTo(2),
                "Tracker observed 2 OnCall pushes: JSR + SWI entry.");
            Assert.That(retCount, Is.EqualTo(2),
                "Tracker observed 2 OnReturn pops: RTI + corrupted RTS.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "Final tracker depth = 0 — interleaved JSR/SWI/RTI/corrupted-RTS all balanced.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After full interleave — A = $" + machine.MC6809.Registers.A.ToString("X2")
                + ", calls = " + callCount + ", rets = " + retCount
                + ", max depth = " + maxDepth + ", final tracker depth = " + tracker.Depth + ".");
            DapTestReporter.EndTest(Fixture,
                "SWI serviced mid-SUB OK, 2 pushes + 2 pops observed OK, corrupted-RTS landed at REDIRECT OK, tracker drained OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
