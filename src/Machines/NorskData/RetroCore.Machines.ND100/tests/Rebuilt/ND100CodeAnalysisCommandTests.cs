//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.Debugger.Abstractions;
using RetroCore.SystemBus;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The old code analysis commands on an ND-100: ANALYZE, ANALYZEH and the commands that show
    /// the last result. Numbers are octal. The program in memory:
    /// <code>
    /// 1000  LDA *4      loads the word at 1004
    /// 1001  JPL *4      calls 1005
    /// 1002  JMP *-2     back to 1000
    /// 1003  WAIT
    /// 1004  040502      data
    /// 1005  SAA 1       A = 1
    /// 1006  EXIT        back to 1002
    /// 1007  JMP I *0
    /// </code>
    /// Run from 1000 it goes round 1000, 1001, 1005, 1006, 1002: five instructions a round.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100CodeAnalysisCommandTests
    {
        private static readonly string[] StaticSummary =
        {
            string.Empty,
            "Static Analysis Results:",
            "=======================",
            "Instructions found:     8",
            "Reachable code:         8 addresses",
            "Reachability:           100.0%",
            "Symbols discovered:     1",
            "Control flow edges:     0",
            "Cross-references:       0",
            "Basic blocks:           1",
            "Memory segments:        1",
            "  Code segments:        1",
            "  Data segments:        0",
            "  Unused segments:      0",
            string.Empty,
            "Instruction Statistics:",
            "  Calls:                0",
            "  Conditional branches: 0",
            "  Indirect addressing:  0",
        };

        private ND100Machine _machine = null!;
        private CpuND100 _cpu = null!;
        private SetUpScriptRunner _run = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _cpu = (CpuND100)_machine.cpu;
            _run = new SetUpScriptRunner(_machine);
            _run.RunText("deposit 1000 044004");
            _run.RunText("deposit 134004");
            _run.RunText("deposit 124376");
            _run.RunText("deposit 151000");
            _run.RunText("deposit 040502");
            _run.RunText("deposit 170401");
            _run.RunText("deposit 146142");
            _run.RunText("deposit 125000");
            Assert.That(_run.Errors, Is.Empty);
            _run.Clear();
        }

        // ── ANALYZE ──────────────────────────────────────────────

        [Test]
        public void Analyze_ReadsTheRange_AndPrintsTheSummary()
        {
            _run.RunText("analysis.run 1000 1010");

            Assert.That(_run.Errors, Is.Empty);
            List<string> expected = new List<string>
            {
                "Code analyzer initialized for CpuND100",
                "Performing static analysis from 00001000 to 00001010...",
            };
            expected.AddRange(StaticSummary);
            Assert.That(_run.Lines, Is.EqualTo(expected));
        }

        [Test]
        public void Analyze_DoesNotRunTheMachine()
        {
            long before = _cpu.TotalInstructionsExecuted;
            _cpu.CpuRegisters.PC = 7;

            _run.RunText("analysis.run 1000 1010");

            Assert.That(_run.Lines.Count, Is.EqualTo(21));
            Assert.That(_cpu.TotalInstructionsExecuted, Is.EqualTo(before));
            Assert.That(_cpu.CpuRegisters.PC, Is.EqualTo(7u));
        }

        [Test]
        public void Analyze_WithoutBothAddresses_ShowsTheUsage_AndKeepsNoResult()
        {
            _run.RunText("analysis.run 1000");

            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Code analyzer initialized for CpuND100",
                "Usage: analysis.run <start_addr> <end_addr> [--execute] [--max <instructions>]",
                "Example: analysis.run 0000 1000",
            }));

            _run.Clear();
            _run.RunText("analysis.flow");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "No analysis results available. Run analysis.run first." }));
        }

        [Test]
        public void Analyze_AnEndAtOrBelowTheStart_IsRefused()
        {
            _run.RunText("analysis.run 1000 1000");

            Assert.That(_run.Lines[1], Is.EqualTo("End address must be greater than start address"));
            Assert.That(_run.Lines.Count, Is.EqualTo(2));
        }

        [Test]
        public void Analyze_AnAddressThatIsNoNumber_IsAnError()
        {
            _run.RunText("analysis.run 1000 x");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "'x' is not a number" }));

            _run.Clear();
            _run.RunText("analysis.run y 1010");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "'y' is not a number" }));
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Code analyzer initialized for CpuND100" }));
        }

        // ── the commands that show the result ────────────────────

        [Test]
        public void BeforeAnyAnalysis_EachCommandSaysThereIsNoResult()
        {
            string[] commands = { "analysis.flow", "analysis.xref 1000", "analysis.symbols", "analysis.deadcode", "analysis.strings", "analysis.blocks" };
            for (int i = 0; i < commands.Length; i++)
            {
                _run.Clear();
                _run.RunText(commands[i]);
                Assert.That(_run.Lines, Is.EqualTo(new[] { "No analysis results available. Run analysis.run first." }), commands[i]);
            }

            _run.Clear();
            _run.RunText("analysis.coverage");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "No coverage data available. Run analysis.run --execute first." }));

            _run.Clear();
            _run.RunText("analysis.hotspots");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "No execution data available. Run analysis.run --execute first." }));

            _run.Clear();
            _run.RunText("analysis.indirect");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "No analysis results available. Run analysis.run --execute first." }));
            Assert.That(_run.Errors, Is.Empty);
        }

        [Test]
        public void Symbols_ListsWhatTheAnalysisFound()
        {
            _run.RunText("analysis.run 1000 1010");
            _run.Clear();

            _run.RunText("analysis.symbols");

            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Discovered Symbols:",
                "==================",
                "Address    Name                 Type       Size    ",
                "--------------------------------------------------",
                "00001000   loc_001000           Code       -       ",
                string.Empty,
                "Total symbols: 1",
            }));
        }

        [Test]
        public void Blocks_ListsTheCodeBlocks_WithTheSymbolAsName()
        {
            _run.RunText("analysis.run 1000 1010");
            _run.Clear();

            _run.RunText("analysis.blocks");

            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Basic Blocks:",
                "============",
                string.Empty,
                "loc_001000:",
                "  Range: 00001000 - 00001007",
                "  Instructions: 8",
                string.Empty,
                "Total basic blocks: 1",
            }));
        }

        [Test]
        public void Cfg_Xref_DeadCode_Strings_SayWhatTheyFound()
        {
            _run.RunText("analysis.run 1000 1010");

            _run.Clear();
            _run.RunText("analysis.flow");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Control Flow Graph:", "==================", string.Empty, "Total edges: 0" }));

            _run.Clear();
            _run.RunText("analysis.xref 1005");
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Cross-references for 00001005:",
                "=====================================",
                "  No cross-references found",
            }));

            _run.Clear();
            _run.RunText("analysis.xref");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Usage: analysis.xref <address>" }));

            _run.Clear();
            _run.RunText("analysis.deadcode");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "No dead code found - all instructions are reachable!" }));

            _run.Clear();
            _run.RunText("analysis.strings");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "No string literals found in data segments" }));
            Assert.That(_run.Errors, Is.Empty);
        }

        [Test]
        public void Aopts_TellsTheLastRange_AndWhetherTheCodeWasRun()
        {
            _run.RunText("analysis.options");
            Assert.That(_run.Lines.Count, Is.EqualTo(20));
            Assert.That(_run.Lines[0], Is.EqualTo("Code Analysis Options:"));
            Assert.That(_run.Lines[2], Is.EqualTo("CPU Architecture: CpuND100"));
            Assert.That(_run.Lines[3], Is.EqualTo("Decoder Available: Yes"));
            Assert.That(_run.Lines[5], Is.EqualTo("Supported CPUs:"));
            Assert.That(_run.Lines[19], Is.EqualTo("  analysis.blocks            - Basic blocks"));

            _run.RunText("analysis.run 1000 1010");
            _run.Clear();
            _run.RunText("analysis.options");
            Assert.That(_run.Lines.GetRange(4, 5), Is.EqualTo(new[]
            {
                string.Empty,
                "Last Analysis:",
                "  Range: 00001000 - 00001010",
                "  Instructions: 8",
                "  Type: Static",
            }));

            _run.RunText("analysis.run 1000 1010 --execute --max 24");
            _run.Clear();
            _run.RunText("analysis.options");
            Assert.That(_run.Lines[8], Is.EqualTo("  Type: Hybrid"));
        }

        [Test]
        public void Run_WithAMaximumButNotExecuted_IsAnError_AndReadsNothing()
        {
            _run.RunText("analysis.run 1000 1010 --max 24");

            Assert.That(_run.Errors, Is.EqualTo(new[] { "analysis.run: --max only counts together with --execute" }));
            Assert.That(_run.Lines, Is.Empty);
        }

        // ── ANALYZEH ─────────────────────────────────────────────

        [Test]
        public void AnalyzeH_RunsTheCodeFromTheStart_ForTheGivenNumberOfInstructions_AndPutsTheProgramCounterBack()
        {
            long before = _cpu.TotalInstructionsExecuted;
            _cpu.CpuRegisters.PC = 7;

            // 24 octal = 20 instructions = four rounds of five: the run ends back at 1000.
            _run.RunText("analysis.run 1000 1010 --execute --max 24");

            Assert.That(_run.Errors, Is.Empty);
            List<string> expected = new List<string>
            {
                "Code analyzer initialized for CpuND100",
                "Performing hybrid analysis from 00001000 to 00001010...",
                "Max instructions: 20",
            };
            expected.AddRange(StaticSummary);
            expected.AddRange(new[]
            {
                string.Empty,
                "Hybrid Analysis Results:",
                "=======================",
                "Execution status:       MaxInstructions",
                "Instructions executed:  5",
                "Cycles consumed:        20",
                "Final PC:               00001000",
                string.Empty,
                "Code Coverage:",
                "  Executed:             0/0",
                "  Coverage:             0.0%",
            });
            Assert.That(_run.Lines, Is.EqualTo(expected));

            Assert.That(_cpu.TotalInstructionsExecuted - before, Is.EqualTo(20));
            Assert.That(_cpu.CpuRegisters.PC, Is.EqualTo(7u), "the program counter is put back");
            Assert.That(((Registers)_cpu.CpuRegisters).currentRegisters.A, Is.EqualTo(1), "the code really ran: SAA 1");
            Assert.That(_cpu.Debugger, Is.Null);
        }

        [Test]
        public void AnalyzeH_StopsWhenTheCodeLeavesTheRangeAtItsEnd()
        {
            // Range 1000-1004: the call at 1001 goes to 1005, the first word after the range.
            _run.RunText("analysis.run 1000 1004 --execute");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines[2], Is.EqualTo("Max instructions: 100000"));
            Assert.That(_run.Lines, Does.Contain("Execution status:       BreakpointHit"));
            Assert.That(_run.Lines, Does.Contain("Final PC:               00001005"));
            Assert.That(_cpu.Debugger, Is.Null, "the debugger that was there before the run is put back");
        }

        [Test]
        public void AnalyzeH_KeepsTheUsersOwnBreakPoints_AndPutsTheirDebuggerBack()
        {
            BreakAt user = new BreakAt(514); // 1002 octal
            _cpu.Debugger = user;

            _run.RunText("analysis.run 1000 1010 --execute --max 24");

            Assert.That(_run.Lines, Does.Contain("Execution status:       BreakpointHit"));
            Assert.That(_run.Lines, Does.Contain("Final PC:               00001002"));
            Assert.That(_cpu.Debugger, Is.SameAs(user));
            Assert.That(user.Asked, Is.GreaterThan(1), "the user's debugger was asked at each instruction");
        }

        [Test]
        public void AnalyzeH_SwitchesAnAttachedMemoryRecorderOffAfterTheRun()
        {
            MemoryStreamer recorder = new MemoryStreamer();
            _machine.mem.Bus.MemoryStreamer = recorder;

            _run.RunText("analysis.run 1000 1010 --execute --max 24");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(recorder.IsEnabled, Is.False);
            Assert.That(recorder.AvailableEvents, Is.EqualTo(0), "the run's events were taken out for the analysis");
            Assert.That(recorder.TotalEventsRecorded, Is.GreaterThan(0));
        }

        [Test]
        public void AnalyzeH_WithoutBothAddresses_ShowsTheUsage_AndRunsNothing()
        {
            long before = _cpu.TotalInstructionsExecuted;

            _run.RunText("analysis.run 1000 --execute");

            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Code analyzer initialized for CpuND100",
                "Usage: analysis.run <start_addr> <end_addr> --execute [--max <instructions>]",
                "Example: analysis.run 0000 1000 --execute --max 10000",
            }));
            Assert.That(_cpu.TotalInstructionsExecuted, Is.EqualTo(before));

            _run.Clear();
            _run.RunText("analysis.run 1010 1000 --execute");
            Assert.That(_run.Lines[1], Is.EqualTo("End address must be greater than start address"));

            _run.Clear();
            _run.RunText("analysis.run 1000 1010 --execute --max z");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "'z' is not a number" }));
            Assert.That(_cpu.TotalInstructionsExecuted, Is.EqualTo(before));
        }

        [Test]
        public void Coverage_Hotspots_Indirect_AfterARun_SayWhatTheyFound()
        {
            _run.RunText("analysis.run 1000 1010 --execute --max 24");

            _run.Clear();
            _run.RunText("analysis.hotspots 2");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "No hotspots found with threshold >= 2 executions" }));

            _run.Clear();
            _run.RunText("analysis.hotspots");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "No hotspots found with threshold >= 100 executions" }));

            _run.Clear();
            _run.RunText("analysis.hotspots q");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "'q' is not a number" }));

            _run.Clear();
            _run.RunText("analysis.indirect");
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "All Resolved Indirect Instructions:",
                "===================================",
                "No indirect instructions resolved. Try analysis.run --execute.",
            }));

            _run.Clear();
            _run.RunText("analysis.indirect 1007");
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "No indirect resolution data for 00001007",
                "Make sure this address has an indirect instruction and was run by analysis.run --execute",
            }));

            _run.Clear();
            _run.RunText("analysis.coverage");
            Assert.That(_run.Lines.GetRange(0, 2), Is.EqualTo(new[] { "Code Coverage Analysis:", "======================" }));
            Assert.That(_run.Lines[3], Is.EqualTo("Executed instructions:  0"));
        }

        // A debugger of the user's with one break point.
        private sealed class BreakAt : IDebuggerHost
        {
            private readonly uint _address;

            public BreakAt(uint address)
            {
                _address = address;
            }

            public int Asked { get; private set; }

            public bool ShouldBreak(uint pc)
            {
                Asked++;
                return pc == _address;
            }

            public void OnInstructionExecuted(uint pc, InstructionFlags flags)
            {
            }
        }
    }
}
