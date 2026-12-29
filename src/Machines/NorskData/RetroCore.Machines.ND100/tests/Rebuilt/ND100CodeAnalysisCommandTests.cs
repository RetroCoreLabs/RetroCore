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
using RetroCore.Buses.NDBus.OldFramework.Machine;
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
    /// Read as instructions, the data word 1004 is MIN 102,B (it skips) and 1007 jumps through itself.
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
            "Reachable code:         5 addresses",
            "Reachability:           62.5%",
            "Symbols discovered:     5",
            "Control flow edges:     10",
            "Cross-references:       3",
            "Basic blocks:           6",
            "Memory segments:        5",
            "  Code segments:        2",
            "  Data segments:        1",
            "  Unused segments:      2",
            string.Empty,
            "Instruction Statistics:",
            "  Calls:                1",
            "  Conditional branches: 1",
            "  Indirect addressing:  1",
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
            // From word 1000 octal: 044004 134004 124376 151000 040502 170401 146142 125000.
            ushort[] program = { 0x4804, 0xB804, 0xA8FE, 0xD200, 0x4142, 0xF101, 0xCC62, 0xAA00 };
            for (uint i = 0; i < program.Length; i++) _machine.mem.Bus.WriteMemory16((512 + i) << 1, program[i]);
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
                "00001004   dat_001004           Data       -       ",
                "00001005   loc_001005           Code       -       ",
                "00001006   loc_001006           Code       -       ",
                "00125000   unk_125000           Unknown    -       ",
                string.Empty,
                "Total symbols: 5",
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
                "  Range: 00001000 - 00001001",
                "  Instructions: 2",
                "  Successors:",
                "    -> 00001005 (loc_001005)",
                "    -> 00001002",
                string.Empty,
                "Block_00001002:",
                "  Range: 00001002 - 00001002",
                "  Instructions: 1",
                "  Successors:",
                "    -> 00001000 (loc_001000)",
                string.Empty,
                "Block_00001003:",
                "  Range: 00001003 - 00001004",
                "  Instructions: 2",
                "  Successors:",
                "    -> 00001006 (loc_001006)",
                "    -> 00001005 (loc_001005)",
                string.Empty,
                "loc_001005:",
                "  Range: 00001005 - 00001005",
                "  Instructions: 1",
                "  Successors:",
                "    -> 00001006 (loc_001006)",
                string.Empty,
                "loc_001006:",
                "  Range: 00001006 - 00001006",
                "  Instructions: 1",
                string.Empty,
                "Block_00001007:",
                "  Range: 00001007 - 00001007",
                "  Instructions: 1",
                "  Successors:",
                "    -> 00125000 (unk_125000)",
                string.Empty,
                "Total basic blocks: 6",
            }));
        }

        [Test]
        public void Cfg_Xref_DeadCode_Strings_SayWhatTheyFound()
        {
            _run.RunText("analysis.run 1000 1010");

            _run.Clear();
            _run.RunText("analysis.flow");
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Control Flow Graph:",
                "==================",
                string.Empty,
                "00001000:",
                "  -> 00001001 [Sequential]",
                string.Empty,
                "00001001:",
                "  -> 00001005 (loc_001005) [Call]",
                "  -> 00001002 [Sequential]",
                string.Empty,
                "00001002:",
                "  -> 00001000 (loc_001000) [Jump]",
                string.Empty,
                "00001003:",
                "  -> 00001004 (dat_001004) [Sequential]",
                string.Empty,
                "00001004:",
                "  -> 00001006 (loc_001006) [ConditionalJump]",
                "  -> 00001005 (loc_001005) [Sequential]",
                string.Empty,
                "00001005:",
                "  -> 00001006 (loc_001006) [Sequential]",
                string.Empty,
                "00001006:",
                "  -> RETURN [Return]",
                string.Empty,
                "00001007:",
                "  -> 00125000 (unk_125000) [IndirectJump]",
                string.Empty,
                "Total edges: 10",
            }));

            _run.Clear();
            _run.RunText("analysis.xref 1005");
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Cross-references for 00001005:",
                "=====================================",
                string.Empty,
                "Referenced BY:",
                "  00001001:     001001     00000134004                 JPL *4 [Call]",
            }));

            _run.Clear();
            _run.RunText("analysis.xref");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Usage: analysis.xref <address>" }));

            _run.Clear();
            _run.RunText("analysis.deadcode");
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Unreachable Code (Dead Code):",
                "============================",
                "  00001003 - 00001004: 2 instructions",
                "  00001007:     001007     00000125000                 JMP I *0",
                string.Empty,
                "Total dead instructions: 3 (37.5%)",
            }));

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
                "Instructions executed:  20",
                "Cycles consumed:        20",
                "Final PC:               00001000",
                string.Empty,
                "Code Coverage:",
                "  Executed:             5/8",
                "  Coverage:             62.5%",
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
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Execution Hotspots (>= 2 executions):",
                "==========================================",
                "Address    Count      Instruction",
                "--------------------------------------------------",
                "00001000   4              001000     00000044004                 LDA *4",
                "00001001   4              001001     00000134004                 JPL *4",
                "00001005   4              001005     00000170401                 SAA 1",
                "00001006   4              001006     00000146142                 EXIT",
                "00001002   4              001002     00000124376                 JMP *-2",
                string.Empty,
                "Total hotspots: 5",
            }));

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
            Assert.That(_run.Lines[3], Is.EqualTo("Executed instructions:  5"));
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
