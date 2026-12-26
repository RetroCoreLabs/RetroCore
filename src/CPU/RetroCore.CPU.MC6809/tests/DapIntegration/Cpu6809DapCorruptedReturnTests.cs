//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// 6809 corrupted-return + divergence pinning. The 6809 is big-endian and
    /// pushes PCL then PCH (so memory reads PCH at S, PCL at S+1). Corruption
    /// math accounts for the BE layout.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapCorruptedReturnTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // S initial = $FF00 (set by LDS #$FF00).
        // JSR $F010 from $F004 (3-byte BD F0 10): pushes PCL=$07, PCH=$F0 — mem[$FEFE]=$F0, mem[$FEFF]=$07.
        // Wait — JSR is at $F004, so JSR's last byte is $F006. JSR pushes the address AFTER itself, so returnPc=$F007.
        // 6809 push order: S--; mem[S]=PCL=$07. S--; mem[S]=PCH=$F0. Final S=$FEFE, mem[$FEFE]=$F0, mem[$FEFF]=$07.
        //
        // SUB overwrites $FEFF from $07 to $0C → RTS pulls big-endian $F00C (REDIRECT).
        //
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  BD F0 10     JSR  $F010 (SUB)
        //   $F007  12           NOP                 ; original landing — NEVER reached
        //   $F008  12 12 12 12  NOP NOP NOP NOP     ; pad
        //   $F00C  86 EE        LDA  #$EE           ; REDIRECT
        //   $F00E  20 FE        BRA  *              ; idle
        //   $F010  86 0C        LDA  #$0C           ; SUB: load redirect PCL
        //   $F012  B7 FE FF     STA  $FEFF          ; corrupt pushed PCL
        //   $F015  39           RTS                 ; goes to $F00C
        private static byte[] CorruptedReturnProgram()
        {
            byte[] p = new byte[0x16];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x10;
            p[0x07] = 0x12;
            p[0x08] = 0x12; p[0x09] = 0x12; p[0x0A] = 0x12; p[0x0B] = 0x12;
            p[0x0C] = 0x86; p[0x0D] = 0xEE;
            p[0x0E] = 0x20; p[0x0F] = 0xFE;
            p[0x10] = 0x86; p[0x11] = 0x0C;
            p[0x12] = 0xB7; p[0x13] = 0xFE; p[0x14] = 0xFF;
            p[0x15] = 0x39;
            return p;
        }

        [Test]
        public void CorruptedReturnAddress_TrackerHandlesDivergenceCleanly()
        {
            DapTestReporter.BeginTest(Fixture, "Corrupted return — 6809 big-endian PCL overwrite redirects RTS",
                "SUB writes $0C to $FEFF (the PCL slot). RTS pulls big-endian $F00C → REDIRECT — " +
                "instead of original $F007. A=$EE proves the diverted path ran; tracker drains.");

            Generic6809Machine machine = new Generic6809Machine();
            byte[] prog = CorruptedReturnProgram();
            machine.MountProgram(prog);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF00C, "REDIRECT");
            symbols.Add(0xF010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            int safety = 200;
            while (safety-- > 0)
            {
                machine.MC6809.ExecuteOne();
                if (machine.MC6809.Registers.A == 0xEE
                    && (uint)machine.MC6809.Registers.PC >= 0xF00E) break;
            }

            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0xEE));
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After redirect — A=$EE, PC=$" + ((uint)machine.MC6809.Registers.PC).ToString("X4")
                + ", tracker depth = " + tracker.Depth);
            DapTestReporter.EndTest(Fixture,
                "Corrupted-return completed safely ✅, A=$EE (REDIRECT ran) ✅, tracker drained to 0 ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        [Test]
        public void CorruptedReturn_TrackerSiliconDivergence_IsExplicitlyPinned()
        {
            DapTestReporter.BeginTest(Fixture, "Corrupted return — tracker vs silicon divergence (pinned)",
                "Stop at SUB's RTS ($F015), AFTER `STA $FEFF` corruption commits. Tracker.GetStepOutTarget() " +
                "= $F007 (recorded at JSR); silicon mem[$FEFE..$FEFF] = $F0 $0C → RTS will resume at " +
                "$F00C. Explicit Is.Not.EqualTo divergence pins the pure-tracker limit (ADR 0003).");

            Generic6809Machine machine = new Generic6809Machine();
            byte[] prog = CorruptedReturnProgram();
            machine.MountProgram(prog);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF00C, "REDIRECT");
            symbols.Add(0xF010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            int safety = 200;
            while (safety-- > 0)
            {
                machine.MC6809.ExecuteOne();
                if (machine.MC6809.Registers.PC == 0xF015) break;
            }
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo((uint)0xF015));

            uint? trackerReturnPc = tracker.GetStepOutTarget();
            Assert.That(trackerReturnPc, Is.EqualTo((uint)0xF007));

            ushort s = machine.MC6809.Registers.S;
            byte pch = machine.Bus.ReadMemory(s);
            byte pcl = machine.Bus.ReadMemory((uint)(s + 1));
            ushort siliconResume = (ushort)((pch << 8) | pcl);
            Assert.That(s, Is.EqualTo((ushort)0xFEFE));
            Assert.That(pch, Is.EqualTo((byte)0xF0));
            Assert.That(pcl, Is.EqualTo((byte)0x0C));
            Assert.That(siliconResume, Is.EqualTo((ushort)0xF00C));

            Assert.That(trackerReturnPc!.Value, Is.Not.EqualTo((uint)siliconResume),
                "Tracker ($F007) and silicon ($F00C) DISAGREE — divergence pinned.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Inside SUB at RTS — tracker returnPc=$" + trackerReturnPc.Value.ToString("X4")
                + ", silicon-popped=$" + siliconResume.ToString("X4") + ". DIVERGENCE PINNED.");
            DapTestReporter.EndTest(Fixture,
                "tracker=$F007 ✅, silicon=$F00C ✅, Not.EqualTo divergence proven ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // Nested corruption — MAIN→SUB1→SUB2; SUB2 rewrites SUB1's pushed PCL.
        // S = $FF00 initially.
        // JSR $F020 from $F004: pushes mem[$FEFE]=$F0, mem[$FEFF]=$07 (return=$F007).
        // JSR $F040 from $F020: pushes mem[$FEFC]=$F0, mem[$FEFD]=$23 (return=$F023).
        // SUB2 overwrites $FEFF from $07 to $0C → SUB1's RTS resumes at $F00C (REDIRECT).
        //
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  BD F0 20     JSR  $F020 (SUB1)
        //   $F007-$F00B  12 12 12 12 12   NOP pad
        //   $F00C  86 CC        LDA  #$CC          ; REDIRECT
        //   $F00E  20 FE        BRA  *
        //   $F020  BD F0 40     JSR  $F040 (SUB2)
        //   $F023  39           RTS                ; SUB1 RET — gets diverted
        //   $F040  86 0C        LDA  #$0C
        //   $F042  B7 FE FF     STA  $FEFF         ; corrupt SUB1's PCL
        //   $F045  39           RTS                ; SUB2 RET (clean)
        private static byte[] CorruptedNestedUnwindProgram()
        {
            byte[] p = new byte[0x46];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x20;
            p[0x07] = 0x12; p[0x08] = 0x12; p[0x09] = 0x12; p[0x0A] = 0x12; p[0x0B] = 0x12;
            p[0x0C] = 0x86; p[0x0D] = 0xCC;
            p[0x0E] = 0x20; p[0x0F] = 0xFE;
            p[0x20] = 0xBD; p[0x21] = 0xF0; p[0x22] = 0x40;
            p[0x23] = 0x39;
            p[0x40] = 0x86; p[0x41] = 0x0C;
            p[0x42] = 0xB7; p[0x43] = 0xFE; p[0x44] = 0xFF;
            p[0x45] = 0x39;
            return p;
        }

        [Test]
        public void CorruptedReturnDuringNestedUnwind_TrackerStaysClean()
        {
            DapTestReporter.BeginTest(Fixture, "Adversarial — corrupted-return during nested unwind",
                "MAIN→SUB1→SUB2; SUB2 writes $0C to $FEFF, overwriting SUB1's PCL slot. SUB2 RTS clean. " +
                "SUB1's RTS pulls $F00C → REDIRECT. Tracker peaks at depth 2, never negative, drains. " +
                "A=$CC proves the redirect ran.");

            Generic6809Machine machine = new Generic6809Machine();
            byte[] prog = CorruptedNestedUnwindProgram();
            machine.MountProgram(prog);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF00C, "REDIRECT");
            symbols.Add(0xF020, "SUB1");
            symbols.Add(0xF040, "SUB2");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            int maxDepth = 0;
            int safety = 300;
            while (safety-- > 0)
            {
                machine.MC6809.ExecuteOne();
                int d = tracker.Depth;
                if (d > maxDepth) maxDepth = d;
                Assert.That(d, Is.GreaterThanOrEqualTo(0));
                if (machine.MC6809.Registers.A == 0xCC
                    && (uint)machine.MC6809.Registers.PC >= 0xF00E) break;
            }

            Assert.That(maxDepth, Is.EqualTo(2));
            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0xCC));
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After both RTSs — A=$CC, max depth=" + maxDepth + ", final depth=" + tracker.Depth);
            DapTestReporter.EndTest(Fixture,
                "max depth = 2 ✅, depth never negative ✅, A=$CC (REDIRECT ran) ✅, drained ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
