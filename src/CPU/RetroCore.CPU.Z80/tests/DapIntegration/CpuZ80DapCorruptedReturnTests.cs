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
    /// Z80 self-modifying-return: SUB overwrites its own pushed return PC before RETting.
    /// </summary>
    /// <remarks>
    /// Pure-tracker contract (ADR 0003) — tracker survives; the divergence test pins the gap explicitly. Mirrors
    /// Cpu8080's CorruptedReturn fixture.
    /// </remarks>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapCorruptedReturnTests
    {
        private const string Fixture = "Z80.DapIntegration";

        [Test]
        public void CorruptedReturnAddress_TrackerHandlesDivergenceCleanly()
        {
            DapTestReporter.BeginTest(Fixture, "Corrupted return address — Z80 RET diverts via pushed-PCL overwrite",
                "Z80 binary-compatible 8080 program: SUB rewrites the stored return PC, RET pulls the " +
                "rewritten address. Tracker must (a) not crash, (b) drain to 0, (c) report A=$EE proving " +
                "the REDIRECT path ran.");

            GenericZ80Machine machine = new GenericZ80Machine();
            byte[] prog = CorruptedReturnProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0007, "REDIRECT");
            symbols.Add(0x0010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Z80.Reset();
            machine.Cpu.ClearStopMode();

            for (int i = 0; i < 50; i++)
            {
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.StopMode != StopMode.NONE) break;
            }

            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0xEE));
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After HALT at REDIRECT — A = $EE, tracker depth = " + tracker.Depth + ".");
            DapTestReporter.EndTest(Fixture,
                "Corrupted-return completed safely ✅, A=$EE (REDIRECT ran) ✅, tracker drained to 0 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        [Test]
        public void CorruptedReturn_TrackerSiliconDivergence_IsExplicitlyPinned()
        {
            DapTestReporter.BeginTest(Fixture, "Corrupted return — tracker vs silicon divergence (pinned)",
                "Stop INSIDE SUB after `LD ($FFFD), A` rewrites the pushed PCL but BEFORE RET. " +
                "Assert: tracker.GetStepOutTarget() = $0006 (recorded at CALL); silicon mem[$FFFD] = $07. " +
                "Explicit Is.Not.EqualTo divergence — pure-tracker contract limit (ADR 0003).");

            GenericZ80Machine machine = new GenericZ80Machine();
            byte[] prog = CorruptedReturnProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0007, "REDIRECT");
            symbols.Add(0x0010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Z80.Reset();
            machine.Cpu.ClearStopMode();

            // Step until PC == $0015 (RET inside SUB, AFTER STA committed).
            for (int i = 0; i < 50; i++)
            {
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.PC == 0x0015) break;
            }
            Assert.That(machine.Z80.Registers.PC, Is.EqualTo((uint)0x0015));

            uint? trackerReturnPc = tracker.GetStepOutTarget();
            Assert.That(trackerReturnPc, Is.EqualTo((uint)0x0006));

            ushort sp = machine.Z80.Registers.SP;
            byte siliconLow = machine.Bus.ReadMemory(sp);
            byte siliconHigh = machine.Bus.ReadMemory((uint)(sp + 1));
            ushort siliconReturnPc = (ushort)(siliconLow | (siliconHigh << 8));
            Assert.That(sp, Is.EqualTo((ushort)0xFFFD));
            Assert.That(siliconLow, Is.EqualTo((byte)0x07));
            Assert.That(siliconReturnPc, Is.EqualTo((ushort)0x0007));

            Assert.That(trackerReturnPc!.Value, Is.Not.EqualTo((uint)siliconReturnPc),
                "Tracker ($0006) and silicon ($0007) disagree — pure-tracker contract limit pinned.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Inside SUB at RET — tracker returnPc=$" + trackerReturnPc.Value.ToString("X4")
                + ", silicon=$" + siliconReturnPc.ToString("X4") + ". DIVERGENCE PINNED.");
            DapTestReporter.EndTest(Fixture,
                "tracker=$0006 ✅, silicon=$0007 ✅, Not.EqualTo divergence proven ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  CD 10 00        CALL $0010
        //   $0006  76              HALT                   ; original landing (NEVER reached)
        //   $0007  3E EE           LD   A, $EE            ; REDIRECT sentinel
        //   $0009  76              HALT
        //   $0010  3E 07           LD   A, $07
        //   $0012  32 FD FF        LD   ($FFFD), A        ; corrupt pushed PCL ($06 -> $07)
        //   $0015  C9              RET                    ; goes to $0007
        private static byte[] CorruptedReturnProgram()
        {
            byte[] p = new byte[0x16];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xCD; p[0x04] = 0x10; p[0x05] = 0x00;
            p[0x06] = 0x76;
            p[0x07] = 0x3E; p[0x08] = 0xEE;
            p[0x09] = 0x76;
            p[0x10] = 0x3E; p[0x11] = 0x07;
            p[0x12] = 0x32; p[0x13] = 0xFD; p[0x14] = 0xFF;
            p[0x15] = 0xC9;
            return p;
        }
    }
}
