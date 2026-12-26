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
using RetroCore.Machines.Generic6502;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.DapIntegration
{
    /// <summary>
    /// 6502 corrupted-return + divergence pinning. The 6502 PC-1 quirk means
    /// the pushed bytes encode `JSR + 2` and RTS adds 1 — corruption math
    /// has to account for both. This fixture mirrors the 8080 / Z80 corrupted-
    /// return contract using 6502-specific stack semantics (page 1, post-
    /// decrement S, JSR pushes PCH first then PCL).
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapCorruptedReturnTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // Post-reset S = $FD. JSR $F010 from $F000 pushes:
        //   mem[$01FD] = $F0 (PCH)         — pushed first, S=$FC after
        //   mem[$01FC] = $02 (PCL of $F002, JSR's last byte) — pushed second, S=$FB after
        // RTS reads PCL+PCH, adds 1 → resume at $F003 (the byte AFTER JSR).
        //
        // SUB overwrites $01FC from $02 to $07 → RTS pulls $F007, +1 = $F008 (REDIRECT).
        //
        //   $F000  20 10 F0     JSR  $F010 (SUB)
        //   $F003  00           BRK              ; original landing — NEVER reached
        //   $F004-$F007  00 00 00 00  BRK pad
        //   $F008  A9 EE        LDA  #$EE        ; REDIRECT sentinel
        //   $F00A  4C 0A F0     JMP  $F00A       ; idle
        //   $F010  A9 07        LDA  #$07        ; SUB: load redirect PCL
        //   $F012  8D FC 01     STA  $01FC       ; corrupt pushed PCL
        //   $F015  60           RTS              ; goes to $F008 (= pulled $F007 + 1)
        private static byte[] CorruptedReturnProgram()
        {
            byte[] p = new byte[0x16];
            p[0x00] = 0x20; p[0x01] = 0x10; p[0x02] = 0xF0;
            p[0x03] = 0x00;
            p[0x04] = 0x00; p[0x05] = 0x00; p[0x06] = 0x00; p[0x07] = 0x00;
            p[0x08] = 0xA9; p[0x09] = 0xEE;
            p[0x0A] = 0x4C; p[0x0B] = 0x0A; p[0x0C] = 0xF0;
            p[0x10] = 0xA9; p[0x11] = 0x07;
            p[0x12] = 0x8D; p[0x13] = 0xFC; p[0x14] = 0x01;
            p[0x15] = 0x60;
            return p;
        }

        [Test]
        public void CorruptedReturnAddress_TrackerHandlesDivergenceCleanly()
        {
            DapTestReporter.BeginTest(Fixture, "Corrupted return — 6502 PCL overwrite redirects RTS",
                "SUB writes $07 to $01FC (the slot holding the pushed PCL). RTS pulls $F007 + 1 = " +
                "$F008 — REDIRECT — instead of original $F003. A=$EE proves the diverted path ran. " +
                "Tracker drains to 0 (forgiving OnReturn pops the SUB frame regardless of toPc mismatch).");

            Generic6502Machine machine = new Generic6502Machine();
            byte[] prog = CorruptedReturnProgram();
            machine.MountProgram(prog);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF008, "REDIRECT");
            symbols.Add(0xF010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            // Run until A=$EE OR until we land at the idle JMP loop at $F00A.
            int safety = 200;
            while (safety-- > 0)
            {
                machine.MOS6502.ExecuteOne();
                if (machine.MOS6502.Registers.A == 0xEE
                    && (uint)machine.MOS6502.Registers.PC >= 0xF00A) break;
            }

            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0xEE),
                "REDIRECT path must have set A=$EE.");
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "Tracker drained — OnReturn with mismatched toPc pops top frame anyway.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After redirect — A=$EE, PC=$" + ((uint)machine.MOS6502.Registers.PC).ToString("X4")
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
                "Stop INSIDE SUB at the RTS instruction ($F015), AFTER the STA $01FC corruption commits. " +
                "Tracker.GetStepOutTarget() = $F003 (recorded at JSR — logical resume PC); silicon " +
                "stack PCL slot at $01FC now holds $07, so RTS will resume at $F008. Explicit " +
                "Is.Not.EqualTo divergence pins the pure-tracker limit (ADR 0003).");

            Generic6502Machine machine = new Generic6502Machine();
            byte[] prog = CorruptedReturnProgram();
            machine.MountProgram(prog);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0xF000, "MAIN");
            symbols.Add(0xF008, "REDIRECT");
            symbols.Add(0xF010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            // Step until PC = $F015 (RTS, AFTER STA committed).
            int safety = 200;
            while (safety-- > 0)
            {
                machine.MOS6502.ExecuteOne();
                if (machine.MOS6502.Registers.PC == 0xF015) break;
            }
            Assert.That((uint)machine.MOS6502.Registers.PC, Is.EqualTo((uint)0xF015));

            uint? trackerReturnPc = tracker.GetStepOutTarget();
            Assert.That(trackerReturnPc, Is.EqualTo((uint)0xF003),
                "Tracker returnPc is the logical resume PC ($F003) — the byte after JSR.");

            // Silicon: read PCL at $01FC and PCH at $01FD. RTS will resume at (pulled + 1).
            byte siliconPcl = machine.Bus.ReadMemory(0x01FC);
            byte siliconPch = machine.Bus.ReadMemory(0x01FD);
            ushort pulled = (ushort)(siliconPcl | (siliconPch << 8));
            ushort siliconResumePc = (ushort)(pulled + 1);
            Assert.That(siliconPcl, Is.EqualTo((byte)0x07),
                "PCL slot at $01FC is corrupted ($02 → $07).");
            Assert.That(siliconPch, Is.EqualTo((byte)0xF0));
            Assert.That(siliconResumePc, Is.EqualTo((ushort)0xF008));

            Assert.That(trackerReturnPc!.Value, Is.Not.EqualTo((uint)siliconResumePc),
                "Tracker ($F003) and silicon ($F008) DISAGREE — pure-tracker contract limit pinned.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Inside SUB at RTS — tracker returnPc=$" + trackerReturnPc.Value.ToString("X4")
                + ", silicon-popped+1=$" + siliconResumePc.ToString("X4") + ". DIVERGENCE PINNED.");
            DapTestReporter.EndTest(Fixture,
                "tracker=$F003 ✅, silicon=$F008 ✅, Not.EqualTo divergence proven ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        // Nested corruption — MAIN→SUB1→SUB2; SUB2 rewrites SUB1's pushed PCL.
        // Post-reset S=$FD.
        // JSR $F020 from $F000: pushes mem[$01FD]=$F0, mem[$01FC]=$02 (JSR's last byte), S=$FB.
        // JSR $F040 from $F020 (call inside SUB1): pushes mem[$01FB]=$F0, mem[$01FA]=$22, S=$F9.
        // SUB2 overwrites $01FC from $02 to $07 → SUB1's RTS pulls $F007, +1 = $F008 (REDIRECT).
        //
        //   $F000  20 20 F0     JSR  $F020 (SUB1)
        //   $F003-$F007  00 00 00 00 00  BRK pad
        //   $F008  A9 CC        LDA  #$CC          ; REDIRECT sentinel
        //   $F00A  4C 0A F0     JMP  $F00A         ; idle
        //   $F020  20 40 F0     JSR  $F040 (SUB2)
        //   $F023  60           RTS                ; SUB1 RET (gets diverted)
        //   $F040  A9 07        LDA  #$07          ; SUB2: load redirect PCL
        //   $F042  8D FC 01     STA  $01FC         ; corrupt SUB1's PCL
        //   $F045  60           RTS                ; SUB2 RET (clean)
        private static byte[] CorruptedNestedUnwindProgram()
        {
            byte[] p = new byte[0x46];
            p[0x00] = 0x20; p[0x01] = 0x20; p[0x02] = 0xF0;
            p[0x08] = 0xA9; p[0x09] = 0xCC;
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
                "MAIN→SUB1→SUB2; SUB2 writes $07 to $01FC, overwriting SUB1's pushed PCL. SUB2 RETs " +
                "cleanly. SUB1's RTS pulls the corrupted PCL, lands at REDIRECT ($F008). Tracker " +
                "depth peaks at 2 (SUB1+SUB2), never goes negative, drains to 0. A=$CC proves the " +
                "redirect path executed.");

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

            int maxDepth = 0;
            int safety = 300;
            while (safety-- > 0)
            {
                machine.MOS6502.ExecuteOne();
                int d = tracker.Depth;
                if (d > maxDepth) maxDepth = d;
                Assert.That(d, Is.GreaterThanOrEqualTo(0),
                    "Depth must NEVER go negative despite corrupted nested unwind.");
                if (machine.MOS6502.Registers.A == 0xCC
                    && (uint)machine.MOS6502.Registers.PC >= 0xF00A) break;
            }

            Assert.That(maxDepth, Is.EqualTo(2));
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0xCC));
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After both RETs (SUB2 clean, SUB1 redirected) — A=$CC, max depth=" + maxDepth
                + ", final tracker depth=" + tracker.Depth);
            DapTestReporter.EndTest(Fixture,
                "max depth = 2 ✅, depth never negative ✅, A=$CC (REDIRECT ran) ✅, drained ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
