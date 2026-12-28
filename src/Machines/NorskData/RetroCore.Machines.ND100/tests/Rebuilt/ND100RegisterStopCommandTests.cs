//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.CPU.ND100.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The old register stop commands on an ND-100: WR / WatchRegister, RBP / RegisterBreakpoint,
    /// REGBP and RemoveRegisterBreakpoint. Numbers are octal. The program in memory:
    /// <code>
    /// 1000  LDA *4      A = 040502 (hex 4142)
    /// 1001  JPL *4      calls 1005
    /// 1002  JMP *-2     back to 1000
    /// 1003  WAIT
    /// 1004  040502      data
    /// 1005  SAA 1       A = 1
    /// 1006  EXIT        back to 1002
    /// </code>
    /// Run from 1000 with A = 0 it goes round 1000, 1001, 1005, 1006, 1002. A register is looked
    /// at before each instruction, so a stop caused by the instruction at 1000 is seen at 1001 and
    /// one caused by the instruction at 1005 at 1006.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100RegisterStopCommandTests
    {
        private const string RegbpNote = "Note: REGBP is deprecated. Use 'WR' (WatchRegister) instead.";
        private const string RbpNote = "Note: RBP is deprecated. Use 'WR' (WatchRegister) instead.";
        private const string ReadRefused = "A register being read cannot be seen here: the value is looked at between instructions. Use WRITE or CHANGE.";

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
            Assert.That(_run.Errors, Is.Empty);
            _run.Clear();
            _cpu.CpuRegisters.PC = 512; // 1000 octal
        }

        // ── the stop itself ──────────────────────────────────────

        [TestCase("wr A WRITE", 1, 513u)]
        [TestCase("wr A CHANGE", 1, 513u)]
        [TestCase("wr A RW", 1, 513u)]
        [TestCase("wr A", 1, 513u)]
        [TestCase("rbp A", 1, 513u)]
        [TestCase("rbp A WRITE", 1, 513u)]
        [TestCase("regbp add A change", 1, 513u)]
        [TestCase("regbp add A write", 1, 513u)]
        [TestCase("wr add A value 1", 3, 518u)]
        [TestCase("regbp add A value 1", 3, 518u)]
        [TestCase("regbp add A == 1", 3, 518u)]
        [TestCase("regbp add A = 1", 3, 518u)]
        [TestCase("regbp add A value 040502", 1, 513u)]
        [TestCase("regbp add A > 100", 1, 513u)]
        [TestCase("regbp add A > 1", 1, 513u)]
        [TestCase("regbp add A >= 040502", 1, 513u)]
        [TestCase("regbp add A < 2", 3, 518u)]
        [TestCase("regbp add A <= 1", 3, 518u)]
        [TestCase("regbp add A != 0", 1, 513u)]
        [TestCase("regbp add A <> 0", 1, 513u)]
        [TestCase("regbp add A bitset 1", 3, 518u)]
        [TestCase("regbp add A bitset 0x4000", 1, 513u)]
        [TestCase("regbp add A bitclear 0x4000", 3, 518u)]
        public void AStop_PausesTheMachine_WhenTheRegisterComesToMeetIt(string command, int instructions, uint stoppedAt)
        {
            _run.RunText(command);
            Assert.That(_run.Errors, Is.Empty);

            long ran = _machine.Run(100);

            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.PAUSED), command);
            Assert.That(ran, Is.EqualTo(instructions));
            Assert.That(_cpu.CpuRegisters.PC, Is.EqualTo(stoppedAt));
            Assert.That(_cpu.LastRegisterWatchHits, Is.EqualTo(new[] { 1 }));
        }

        [TestCase("regbp add A value 5")]
        [TestCase("regbp add A > 040502")]
        [TestCase("regbp add A >= 040503")]
        [TestCase("regbp add A < 0")]
        [TestCase("regbp add A < 1")]
        [TestCase("regbp add A bitset 0x8000")]
        [TestCase("regbp add A bitclear 0")]
        [TestCase("wr X")]
        [TestCase("regbp add X change")]
        public void AStop_ThatIsNeverMet_LetsTheMachineRun(string command)
        {
            _run.RunText(command);
            Assert.That(_run.Errors, Is.Empty);

            long ran = _machine.Run(100);

            Assert.That(ran, Is.EqualTo(100), command);
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
        }

        [Test]
        public void AValueStop_StopsOnlyWhenTheValueIsReachedAgain_NotWhileItHolds()
        {
            _run.RunText("regbp add A value 1");
            Assert.That(_machine.Run(100), Is.EqualTo(3));

            // Going on: A stays 1 through 1006 and 1002, becomes 040502 at 1000, and 1 again at 1005.
            _cpu.ClearStopMode();
            long ran = _machine.Run(100);

            Assert.That(ran, Is.EqualTo(5));
            Assert.That(_cpu.CpuRegisters.PC, Is.EqualTo(518u));
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
        }

        [Test]
        public void ARemovedStop_NoLongerStops()
        {
            _run.RunText("wr A WRITE");
            _run.RunText("wr add A value 1");
            _run.Clear();

            _run.RunText("wr remove 1");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Removed breakpoint 00000001" }));
            Assert.That(_machine.Run(100), Is.EqualTo(3), "the value stop is still there");
            Assert.That(_cpu.LastRegisterWatchHits, Is.EqualTo(new[] { 2 }));

            _run.Clear();
            _run.RunText("wr clear");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Cleared 1 register breakpoint(s)" }));
            _cpu.ClearStopMode();
            Assert.That(_machine.Run(100), Is.EqualTo(100));
        }

        [Test]
        public void ClearOfOneRegister_TakesOnlyThatRegistersStops()
        {
            _run.RunText("wr X WRITE");
            _run.RunText("wr A WRITE");
            _run.RunText("wr add A value 1");
            _run.Clear();

            _run.RunText("wr A clear");

            Assert.That(_run.Lines, Is.EqualTo(new[] { "Removed all breakpoints from register A" }));
            RegisterWatch[] left = _cpu.GetArmedRegisterWatches();
            Assert.That(left.Length, Is.EqualTo(1));
            Assert.That(left[0].RegisterName, Is.EqualTo("X"));
            Assert.That(_machine.Run(100), Is.EqualTo(100));

            _run.Clear();
            _run.RunText("removeregisterbreakpoint x");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Removed all breakpoints from register X" }));
            Assert.That(_cpu.GetArmedRegisterWatches(), Is.Empty);

            _run.Clear();
            _run.RunText("rbp X clear");
            Assert.That(_run.Lines, Is.EqualTo(new[] { RbpNote, "No any breakpoint found for register X" }));
        }

        // ── what the commands say ────────────────────────────────

        [Test]
        public void Wr_SaysWhatItSet()
        {
            _run.RunText("wr a write");
            _run.RunText("wr A");
            _run.RunText("wr A frob");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Register watchpoint (RegWrite) on A (ID: 1)",
                "Register watchpoint (RegR/W) on A (ID: 2)",
                "Stops when the value changes; a register being read is not seen.",
                "Unknown register access type 'frob' \u2014 using RW",
                "Register watchpoint (RegR/W) on A (ID: 3)",
                "Stops when the value changes; a register being read is not seen.",
            }));
        }

        [Test]
        public void Wr_WithNothing_ShowsTheUsage()
        {
            _run.RunText("wr");

            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Usage: WR <register> [READ|WRITE|RW|CHANGE] [description]",
                "       WR <register> CLEAR",
                "       WR ADD <reg> <condition> [value]",
                "       WR LIST | WR CLEAR | WR REMOVE <id>",
            }));
        }

        [TestCase("wr A READ")]
        [TestCase("wr A r")]
        [TestCase("rbp A READ")]
        [TestCase("regbp add A read")]
        [TestCase("watchregister A read")]
        public void AStopOnARegisterBeingRead_IsRefused(string command)
        {
            _run.RunText(command);

            Assert.That(_run.Errors, Is.EqualTo(new[] { ReadRefused }));
            Assert.That(_cpu.GetArmedRegisterWatches(), Is.Empty);
        }

        [TestCase("wr NOPE")]
        [TestCase("rbp NOPE WRITE")]
        [TestCase("regbp add NOPE value 1")]
        public void ARegisterTheCpuDoesNotHave_IsAnError(string command)
        {
            _run.RunText(command);

            Assert.That(_run.Errors, Is.EqualTo(new[] { "The CPU has no register named 'NOPE'" }));
            Assert.That(_cpu.GetArmedRegisterWatches(), Is.Empty);
        }

        [Test]
        public void Rbp_SaysItIsTheOldName_AndWhatItSet()
        {
            _run.RunText("rbp");
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                RbpNote,
                "Usage: RBP <register> [CLEAR | READ|WRITE|READWRITE] [description]",
                "Examples: RBP PC WRITE, RBP A READWRITE \"A register tracker\", RBP PC CLEAR",
            }));

            _run.Clear();
            _run.RunText("registerbreakpoint A");
            _run.RunText("rbp A WRITE \"my text\"");
            _run.RunText("rbp A frob");
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                RbpNote,
                "Added RegisterReadWrite breakpoint to register A (ID: 1)",
                "Stops when the value changes; a register being read is not seen.",
                RbpNote,
                "Added RegisterWrite breakpoint to register A (ID: 2)",
                RbpNote,
                "Unknown register access type 'frob' - using READWRITE",
                "Added RegisterReadWrite breakpoint to register A (ID: 3)",
                "Stops when the value changes; a register being read is not seen.",
            }));
        }

        [Test]
        public void RegbpAdd_SaysTheConditionItSet()
        {
            string[] commands =
            {
                "regbp add A change", "regbp add A write", "regbp add a value 1", "regbp add A > 100", "regbp add A < 2",
                "regbp add A >= 2", "regbp add A <= 2", "regbp add A != 0", "regbp add A <> 0", "regbp add A = 5",
                "regbp add A bitset 1", "regbp add A bitclear 0x4000",
            };
            string[] said =
            {
                "Added breakpoint 00000001: A changes", "Added breakpoint 00000002: A write", "Added breakpoint 00000003: A == 0x1",
                "Added breakpoint 00000004: A > 0x40", "Added breakpoint 00000005: A < 0x2", "Added breakpoint 00000006: A >= 0x2",
                "Added breakpoint 00000007: A <= 0x2", "Added breakpoint 00000008: A != 0x0", "Added breakpoint 00000009: A != 0x0",
                "Added breakpoint 0000000A: A == 0x5", "Added breakpoint 0000000B: A & 0x1 != 0", "Added breakpoint 0000000C: A & 0x4000 == 0",
            };

            for (int i = 0; i < commands.Length; i++)
            {
                _run.Clear();
                _run.RunText(commands[i]);
                Assert.That(_run.Lines, Is.EqualTo(new[] { RegbpNote, said[i] }), commands[i]);
            }

            Assert.That(_run.Errors, Is.Empty);
        }

        [Test]
        public void RegbpAdd_WithSomethingMissingOrWrong_SaysWhat()
        {
            _run.RunText("regbp add A value");
            Assert.That(_run.Lines, Is.EqualTo(new[] { RegbpNote, "VALUE condition requires a value parameter" }));

            _run.Clear();
            _run.RunText("regbp add A bitset");
            Assert.That(_run.Lines, Is.EqualTo(new[] { RegbpNote, "BITSET condition requires a mask parameter" }));

            _run.Clear();
            _run.RunText("regbp add A <>");
            Assert.That(_run.Lines, Is.EqualTo(new[] { RegbpNote, "!= condition requires a value parameter" }));

            _run.Clear();
            _run.RunText("regbp add A value zz");
            Assert.That(_run.Lines, Is.EqualTo(new[] { RegbpNote, "Invalid value: zz" }));

            _run.Clear();
            _run.RunText("regbp add A bitclear zz");
            Assert.That(_run.Lines, Is.EqualTo(new[] { RegbpNote, "Invalid mask: zz" }));

            _run.Clear();
            _run.RunText("regbp add A frob 1");
            Assert.That(_run.Lines.Count, Is.EqualTo(25));
            Assert.That(_run.Lines[1], Is.EqualTo("Unknown condition type: FROB"));
            Assert.That(_run.Lines[2], Is.EqualTo("Register Breakpoint Commands:"));

            _run.Clear();
            _run.RunText("regbp add A");
            Assert.That(_run.Lines.Count, Is.EqualTo(25));
            Assert.That(_run.Lines[1], Is.EqualTo("Usage: REGBP ADD <register> <condition> [value]"));

            _run.Clear();
            _run.RunText("regbp frob");
            Assert.That(_run.Lines.Count, Is.EqualTo(25));
            Assert.That(_run.Lines[1], Is.EqualTo("Unknown REGBP subcommand: FROB"));

            _run.Clear();
            _run.RunText("regbp");
            Assert.That(_run.Lines.Count, Is.EqualTo(24));
            Assert.That(_run.Lines[1], Is.EqualTo("Register Breakpoint Commands:"));
            Assert.That(_run.Lines[23], Is.EqualTo("  REGBP CLEAR                         - Remove all breakpoints"));

            Assert.That(_cpu.GetArmedRegisterWatches(), Is.Empty);
        }

        [Test]
        public void List_ShowsEveryStopWithItsCondition()
        {
            _run.RunText("wr list");
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Register Breakpoints:",
                "ID       Register  Type        Condition",
                "-------- --------- ----------- ----------------------------------",
                "No register breakpoints set",
            }));

            _run.RunText("wr X WRITE");
            _run.RunText("wr add A value 1");
            _run.RunText("wr add STS bitset 0x8000");
            _run.RunText("wr add A >= 2");
            _run.Clear();

            _run.RunText("regbp l");

            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                RegbpNote,
                "Register Breakpoints:",
                "ID       Register  Type        Condition",
                "-------- --------- ----------- ----------------------------------",
                "00000001 X         Write       Any change",
                "00000002 A         Write       A == 0x1",
                "00000003 STS       Write       STS & 0x8000 != 0x0",
                "00000004 A         Write       A >= 0x2",
                string.Empty,
                "Total: 4 register breakpoint(s)",
            }));
        }

        [Test]
        public void Remove_AndClear_SayWhatTheyDid()
        {
            _run.RunText("wr A WRITE");
            _run.Clear();

            _run.RunText("wr remove");
            _run.RunText("wr remove zz");
            _run.RunText("wr rm 77");
            _run.RunText("wr rem 1");
            _run.RunText("wr c");
            _run.RunText("wr A clear");
            _run.RunText("removeregisterbreakpoint");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Usage: REGBP REMOVE <id>",
                "Invalid breakpoint ID: zz",
                "Breakpoint 00000077 not found",
                "Removed breakpoint 00000001",
                "No register breakpoints to clear",
                "No any breakpoint found for register A",
                "Usage: RemoveRegisterBreakpoint <register> [read|write|readwrite]",
                "Examples: !rbp PC write, !rbp A",
            }));
        }
    }
}
