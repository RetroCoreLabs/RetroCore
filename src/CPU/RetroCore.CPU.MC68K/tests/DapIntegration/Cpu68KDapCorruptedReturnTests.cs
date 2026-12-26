//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// 68K corrupted-return + tracker / silicon divergence pinning. The 68K
    /// pushes a 32-bit big-endian longword PC on JSR. SUB overwrites only the
    /// lowest (PC7..0) byte of the pushed return-PC at A7+3, so RTS pulls the
    /// modified longword and lands at a different address from where the
    /// tracker recorded the call.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapCorruptedReturnTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // SSP after reset = $000FFFFC. JSR at $1000 pushes returnPc = $1006:
        // memory[$FFFF8..$FFFFB] = $00 $00 $10 $06; A7 = $FFFF8.
        // SUB writes $0E to A7+3 = $FFFFB → memory now [$00 $00 $10 $0E].
        // RTS pulls big-endian longword $0000100E → lands in REDIRECT.
        //
        //   $1000  4E B9 00 00 10 20   JSR  ($1020).L          ; -> SUB; returnPc = $1006
        //   $1006  4E 71               NOP                     ; original landing — NEVER reached
        //   $1008  4E 71 4E 71 4E 71   NOP NOP NOP             ; pad to $100E
        //   $100E  70 EE               MOVEQ #-18, D0          ; REDIRECT
        //   $1010  60 FE               BRA  *
        //   $1020  1F 7C 00 0E 00 03   MOVE.B #$0E, 3(A7)      ; corrupt last byte of pushed return-PC
        //   $1026  4E 75               RTS                     ; pulls $0000100E -> REDIRECT
        private static byte[] CorruptedReturnProgram()
        {
            byte[] p = new byte[0x28];
            // JSR ($1020).L
            p[0x00] = 0x4E; p[0x01] = 0xB9; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x20;
            // NOP pad — return landing at $1006 must point at a sane instruction stream
            // even though execution diverts before fetching it; debugger UI may render it.
            p[0x06] = 0x4E; p[0x07] = 0x71;
            p[0x08] = 0x4E; p[0x09] = 0x71;
            p[0x0A] = 0x4E; p[0x0B] = 0x71;
            p[0x0C] = 0x4E; p[0x0D] = 0x71;
            // REDIRECT @ $100E — MOVEQ sign-extends $EE byte to $FFFFFFEE
            p[0x0E] = 0x70; p[0x0F] = 0xEE;
            // BRA *
            p[0x10] = 0x60; p[0x11] = 0xFE;
            // SUB @ $1020 — MOVE.B #$0E, 3(A7) → corrupts low byte of return-PC.
            p[0x20] = 0x1F; p[0x21] = 0x7C; p[0x22] = 0x00; p[0x23] = 0x0E; p[0x24] = 0x00; p[0x25] = 0x03;
            // RTS
            p[0x26] = 0x4E; p[0x27] = 0x75;
            return p;
        }

        [Test]
        public void CorruptedReturnAddress_TrackerHandlesDivergenceCleanly()
        {
            DapTestReporter.BeginTest(Fixture,
                "Corrupted return — 68K big-endian PC7..0 overwrite redirects RTS",
                "SUB writes $0E to A7+3 (the low byte of the pushed return-PC longword). RTS pulls " +
                "big-endian $0000100E -> REDIRECT, not the original $1006. D0 = $FFFFFFEE proves the " +
                "diverted path ran; tracker drains to depth 0.");

            Generic68KMachine machine = new Generic68KMachine();
            byte[] prog = CorruptedReturnProgram();
            machine.MountProgram(prog);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x0Eu, "REDIRECT");
            symbols.Add(Origin + 0x20u, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            int safety = 200;
            while (safety-- > 0)
            {
                machine.MC68K.ExecuteOne();
                if (machine.MC68K.Registers.D0 == 0xFFFFFFEEu
                    && machine.MC68K.Registers.PC >= Origin + 0x10u) break;
            }

            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0xFFFFFFEEu));
            Assert.That(tracker.Depth, Is.EqualTo(0));

            DapTestReporter.RecordStep(Fixture, machine,
                "After redirect — D0=$FFFFFFEE, PC=$" + machine.MC68K.Registers.PC.ToString("X8")
                + ", tracker depth = " + tracker.Depth);
            DapTestReporter.EndTest(Fixture,
                "Corrupted-return completed safely OK, D0=$FFFFFFEE (REDIRECT ran) OK, tracker drained to 0 OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }

        [Test]
        public void CorruptedReturn_TrackerSiliconDivergence_IsExplicitlyPinned()
        {
            DapTestReporter.BeginTest(Fixture,
                "Corrupted return — tracker vs silicon divergence (pinned)",
                "Stop at SUB's RTS ($1026), AFTER the byte write commits. " +
                "tracker.GetStepOutTarget() = $1006 (recorded at JSR); silicon memory at A7..A7+3 = " +
                "$00 $00 $10 $0E → RTS will resume at $100E. Explicit Is.Not.EqualTo divergence pins " +
                "the pure-tracker limit (ADR 0003).");

            Generic68KMachine machine = new Generic68KMachine();
            byte[] prog = CorruptedReturnProgram();
            machine.MountProgram(prog);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(Origin, "MAIN");
            symbols.Add(Origin + 0x0Eu, "REDIRECT");
            symbols.Add(Origin + 0x20u, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;
            machine.Cpu.ClearStopMode();

            int safety = 200;
            while (safety-- > 0)
            {
                machine.MC68K.ExecuteOne();
                if (machine.MC68K.Registers.PC == Origin + 0x26u) break;
            }
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(Origin + 0x26u));

            uint? trackerReturnPc = tracker.GetStepOutTarget();
            Assert.That(trackerReturnPc, Is.Not.Null);
            Assert.That(trackerReturnPc!.Value, Is.EqualTo(Origin + 0x06u),
                "Tracker holds the JSR-time returnPc ($1006). It cannot see the SUB's STA-corruption.");

            // Silicon view: read the corrupted longword right off the supervisor stack.
            uint sp = machine.MC68K.Registers.SSP;
            byte b0 = machine.Bus.ReadMemory(sp + 0u);
            byte b1 = machine.Bus.ReadMemory(sp + 1u);
            byte b2 = machine.Bus.ReadMemory(sp + 2u);
            byte b3 = machine.Bus.ReadMemory(sp + 3u);
            uint siliconResume = ((uint)b0 << 24) | ((uint)b1 << 16) | ((uint)b2 << 8) | b3;
            Assert.That(siliconResume, Is.EqualTo(Origin + 0x0Eu),
                "Silicon resume target = corrupted longword $0000100E.");

            Assert.That(trackerReturnPc.Value, Is.Not.EqualTo(siliconResume),
                "ADR 0003: tracker stepOut target ≠ silicon RTS resume after data-driven corruption.");

            DapTestReporter.RecordStep(Fixture, machine,
                "At SUB RTS — tracker says " + trackerReturnPc.Value.ToString("X8")
                + ", silicon will resume at " + siliconResume.ToString("X8"));
            DapTestReporter.EndTest(Fixture,
                "tracker=$" + trackerReturnPc.Value.ToString("X8")
                + " silicon=$" + siliconResume.ToString("X8") + " (divergence pinned)");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
