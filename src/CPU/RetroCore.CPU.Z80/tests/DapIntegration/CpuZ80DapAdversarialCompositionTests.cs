//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.GenericZ80;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests.DapIntegration
{
    /// <summary>
    /// Z80 adversarial composition: corrupted-nested-unwind, self-modifying-
    /// loop, NMI-during-corrupted-unwind, corrupted-recursion. Z80 NMI
    /// (vector $0066) is the closest analog to 8080 TRAP — always-serviced,
    /// non-maskable, pushes PC, jumps to fixed vector.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapAdversarialCompositionTests
    {
        private const string Fixture = "Z80.DapIntegration";

        [Test]
        public void CorruptedReturnDuringNestedUnwind_TrackerStaysClean()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — corrupted-return during nested unwind",
                "MAIN→SUB1→SUB2; SUB2 rewrites SUB1's pushed return PC, then RETs cleanly. SUB1's RET " +
                "diverts to REDIRECT. Tracker must never go negative, peak at depth 2, drain to 0.");

            GenericZ80Machine machine = new GenericZ80Machine();
            byte[] prog = CorruptedNestedUnwindProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN"); symbols.Add(0x0007, "REDIRECT");
            symbols.Add(0x0020, "SUB1"); symbols.Add(0x0040, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Z80.Reset();
            machine.Cpu.ClearStopMode();

            int maxDepth = 0;
            for (int i = 0; i < 100; i++)
            {
                machine.Z80.ExecuteOne();
                if (tracker.Depth > maxDepth) maxDepth = tracker.Depth;
                Assert.That(tracker.Depth, Is.GreaterThanOrEqualTo(0));
                if (machine.Z80.Registers.StopMode != StopMode.NONE) break;
            }

            Assert.That(maxDepth, Is.EqualTo(2));
            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0xEE));
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After both RETs — A = $EE, max depth = " + maxDepth + ", final depth = " + tracker.Depth);
            DapTestReporter.EndTest(Fixture,
                "max depth = 2 ✅, depth never negative ✅, A=$EE ✅, drained ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        [Test]
        public void SelfModifyingReturn_RepeatedFourTimes_TrackerStable()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — self-modifying return executed 4 times",
                "4-iteration loop where each CALL writes its own pushed-return PCL. Corruption is " +
                "idempotent ($08 stays $08). Tracker oscillates 0→1→0 exactly 4 times, no leak.");

            GenericZ80Machine machine = new GenericZ80Machine();
            byte[] prog = SelfModifyingReturnLoopProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN"); symbols.Add(0x0020, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Z80.Reset();
            machine.Cpu.ClearStopMode();

            int callsSeen = 0, retsSeen = 0, prevDepth = 0;
            for (int i = 0; i < 500; i++)
            {
                machine.Z80.ExecuteOne();
                int d = tracker.Depth;
                Assert.That(d, Is.GreaterThanOrEqualTo(0));
                Assert.That(d, Is.LessThanOrEqualTo(1));
                if (d > prevDepth) callsSeen++;
                else if (d < prevDepth) retsSeen++;
                prevDepth = d;
                if (machine.Z80.Registers.StopMode != StopMode.NONE) break;
            }

            Assert.That(machine.Z80.Registers.B, Is.EqualTo((byte)0x00));
            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0xDA));
            Assert.That(callsSeen, Is.EqualTo(4));
            Assert.That(retsSeen, Is.EqualTo(4));
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "Loop done — calls=" + callsSeen + ", rets=" + retsSeen + ", B=0, A=$DA, depth=0.");
            DapTestReporter.EndTest(Fixture,
                "4× call/return cycles ✅, depth ∈ {0,1} ✅, no leak ✅, A=$DA + B=0 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        [Test]
        public void NmiDuringCorruptedUnwind_TrackerSurvivesInterleave()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — NMI during corrupted-return unwind",
                "Z80 analog of the 8080 TRAP-during-corruption test. SUB corrupts its return PC, NMI " +
                "fires (vector $0066), handler RETs, SUB's corrupted RET lands at REDIRECT. Tracker " +
                "must never go negative and drain to 0.");

            GenericZ80Machine machine = new GenericZ80Machine();
            byte[] prog = NmiDuringCorruptedUnwindProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN"); symbols.Add(0x0007, "REDIRECT");
            symbols.Add(0x0030, "SUB"); symbols.Add(0x0066, "NMIH");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Z80.Reset();
            machine.Cpu.ClearStopMode();

            bool nmid = false;
            int callCount = 0, retCount = 0, prevDepth = 0;
            for (int i = 0; i < 80; i++)
            {
                machine.Z80.ExecuteOne();
                int d = tracker.Depth;
                if (d > prevDepth) callCount += d - prevDepth;
                else if (d < prevDepth) retCount += prevDepth - d;
                prevDepth = d;
                Assert.That(d, Is.GreaterThanOrEqualTo(0));
                if (!nmid && machine.Z80.Registers.PC == 0x0035)
                {
                    machine.Z80.SetNMI();
                    nmid = true;
                }
                if (machine.Z80.Registers.StopMode != StopMode.NONE) break;
            }

            Assert.That(nmid, Is.True);
            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0xDD));
            Assert.That(callCount, Is.GreaterThanOrEqualTo(1));
            Assert.That(retCount, Is.GreaterThanOrEqualTo(1));
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After interleave — A=$DD (REDIRECT ran), calls=" + callCount + ", rets=" + retCount
                + ", final depth = " + tracker.Depth);
            DapTestReporter.EndTest(Fixture,
                "NMI serviced mid-SUB ✅, corrupted-RET landed at REDIRECT (A=$DD) ✅, depth ≥ 0 ✅, drained ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        [Test]
        public void CorruptedRecursion_DeepUnwindWithCorruptedOuterFrame_StaysClean()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — corrupted-recursion (3-deep + outermost-frame corruption)",
                "RECUR recurses 3 deep. Innermost call corrupts the OUTERMOST frame's pushed PCL. " +
                "Middle+inner RETs clean; outermost RET diverts to REDIRECT. Max depth=3, never negative.");

            GenericZ80Machine machine = new GenericZ80Machine();
            byte[] prog = CorruptedRecursionProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN"); symbols.Add(0x0009, "REDIRECT");
            symbols.Add(0x0020, "RECUR");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Z80.Reset();
            machine.Cpu.ClearStopMode();

            int maxDepth = 0;
            for (int i = 0; i < 200; i++)
            {
                machine.Z80.ExecuteOne();
                int d = tracker.Depth;
                if (d > maxDepth) maxDepth = d;
                Assert.That(d, Is.GreaterThanOrEqualTo(0));
                if (machine.Z80.Registers.StopMode != StopMode.NONE) break;
            }

            Assert.That(maxDepth, Is.EqualTo(3));
            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0xCC));
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After corrupted-recursion — A=$CC, max depth=" + maxDepth + ", final depth=" + tracker.Depth);
            DapTestReporter.EndTest(Fixture,
                "Max depth = 3 ✅, depth never negative ✅, A=$CC (REDIRECT) ✅, drained ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // Test 1: corrupted-nested-unwind. Same logic as 8080's version,
        // since CALL/RET are byte-compatible.
        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  CD 20 00        CALL $0020 (SUB1)
        //   $0006  76              HALT
        //   $0007  3E EE           LD   A, $EE          ; REDIRECT
        //   $0009  76              HALT
        //   $0020  CD 40 00        CALL $0040 (SUB2)
        //   $0023  C9              RET
        //   $0040  3E 07           LD   A, $07
        //   $0042  32 FD FF        LD   ($FFFD), A      ; corrupt SUB1's PCL
        //   $0045  C9              RET
        private static byte[] CorruptedNestedUnwindProgram()
        {
            byte[] p = new byte[0x46];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xCD; p[0x04] = 0x20; p[0x05] = 0x00;
            p[0x06] = 0x76;
            p[0x07] = 0x3E; p[0x08] = 0xEE;
            p[0x09] = 0x76;
            p[0x20] = 0xCD; p[0x21] = 0x40; p[0x22] = 0x00;
            p[0x23] = 0xC9;
            p[0x40] = 0x3E; p[0x41] = 0x07;
            p[0x42] = 0x32; p[0x43] = 0xFD; p[0x44] = 0xFF;
            p[0x45] = 0xC9;
            return p;
        }

        // Test 2: self-modifying-return loop.
        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  06 04           LD   B, 4
        //   $0005  CD 20 00        CALL $0020
        //   $0008  05              DEC  B
        //   $0009  C2 05 00        JP   NZ, $0005
        //   $000C  76              HALT
        //   $0020  3E 08           LD   A, $08
        //   $0022  32 FD FF        LD   ($FFFD), A      ; idempotent corruption
        //   $0025  3E DA           LD   A, $DA
        //   $0027  C9              RET
        private static byte[] SelfModifyingReturnLoopProgram()
        {
            byte[] p = new byte[0x28];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0x06; p[0x04] = 0x04;
            p[0x05] = 0xCD; p[0x06] = 0x20; p[0x07] = 0x00;
            p[0x08] = 0x05;
            p[0x09] = 0xC2; p[0x0A] = 0x05; p[0x0B] = 0x00;
            p[0x0C] = 0x76;
            p[0x20] = 0x3E; p[0x21] = 0x08;
            p[0x22] = 0x32; p[0x23] = 0xFD; p[0x24] = 0xFF;
            p[0x25] = 0x3E; p[0x26] = 0xDA;
            p[0x27] = 0xC9;
            return p;
        }

        // Test 3: NMI-during-corrupted-unwind. Z80 NMI vector = $0066.
        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  CD 30 00        CALL $0030 (SUB)
        //   $0006  76              HALT                ; original — never reached
        //   $0007  3E DD           LD   A, $DD         ; REDIRECT
        //   $0009  76              HALT
        //   $0030  3E 07           LD   A, $07
        //   $0032  32 FD FF        LD   ($FFFD), A     ; corrupt
        //   $0035  C9              RET
        //   $0066  C9              RET                 ; NMI handler at vector $0066
        private static byte[] NmiDuringCorruptedUnwindProgram()
        {
            byte[] p = new byte[0x67];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xCD; p[0x04] = 0x30; p[0x05] = 0x00;
            p[0x06] = 0x76;
            p[0x07] = 0x3E; p[0x08] = 0xDD;
            p[0x09] = 0x76;
            p[0x30] = 0x3E; p[0x31] = 0x07;
            p[0x32] = 0x32; p[0x33] = 0xFD; p[0x34] = 0xFF;
            p[0x35] = 0xC9;
            p[0x66] = 0xC9;                              // NMI handler at $0066
            return p;
        }

        // Test 4: corrupted-recursion.
        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  06 03           LD   B, 3
        //   $0005  CD 20 00        CALL $0020 (RECUR)
        //   $0008  76              HALT                 ; original — never reached
        //   $0009  3E CC           LD   A, $CC          ; REDIRECT sentinel
        //   $000B  76              HALT
        //   $0020  3D              DEC  A
        //   $0021  05              DEC  B
        //   $0022  CA 30 00        JP   Z, $0030
        //   $0025  CD 20 00        CALL $0020 (recurse)
        //   $0028  C9              RET
        //   $0030  3E 09           LD   A, $09          ; load redirect PCL
        //   $0032  32 FD FF        LD   ($FFFD), A      ; corrupt outermost return
        //   $0035  C9              RET
        private static byte[] CorruptedRecursionProgram()
        {
            byte[] p = new byte[0x36];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0x06; p[0x04] = 0x03;
            p[0x05] = 0xCD; p[0x06] = 0x20; p[0x07] = 0x00;
            p[0x08] = 0x76;
            p[0x09] = 0x3E; p[0x0A] = 0xCC;
            p[0x0B] = 0x76;
            p[0x20] = 0x3D;
            p[0x21] = 0x05;
            p[0x22] = 0xCA; p[0x23] = 0x30; p[0x24] = 0x00;
            p[0x25] = 0xCD; p[0x26] = 0x20; p[0x27] = 0x00;
            p[0x28] = 0xC9;
            p[0x30] = 0x3E; p[0x31] = 0x09;
            p[0x32] = 0x32; p[0x33] = 0xFD; p[0x34] = 0xFF;
            p[0x35] = 0xC9;
            return p;
        }
    }
}
