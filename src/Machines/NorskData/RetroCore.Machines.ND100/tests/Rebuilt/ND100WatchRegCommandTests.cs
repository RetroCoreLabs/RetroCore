//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Debugger.Dap.Server;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The shared commands <c>watch.reg.set</c>, <c>watch.reg.list</c> and <c>watch.reg.clear</c> on
    /// the ND-100, through the debugger session, with the program and the expected stops of
    /// <see cref="ND100RegisterStopCommandTests"/>; and the shared watch and break point commands
    /// beside them, which must leave the register stops in place.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100WatchRegCommandTests
    {
        private ND100Machine _machine = null!;
        private CpuND100 _cpu = null!;
        private DapDebugSession _session = null!;
        private SetUpScriptRunner _run = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _cpu = (CpuND100)_machine.cpu;
            _session = new DapDebugSession();
            _session.Attach(_machine);
            _run = new SetUpScriptRunner(_machine, _session);
            _run.RunText("mem.write --physical --words 1000 044004 134004 124376 151000 040502 170401 146142");
            Assert.That(_run.Errors, Is.Empty);
            _run.Clear();
            _cpu.CpuRegisters.PC = 512; // 1000 octal
        }

        [TearDown]
        public void TearDown()
        {
            _session.Dispose();
        }

        [TestCase("watch.reg.set A", 1, 513u)]
        [TestCase("watch.reg.set a change", 1, 513u)]
        [TestCase("watch.reg.set A write", 1, 513u)]
        [TestCase("watch.reg.set A value 1", 3, 518u)]
        [TestCase("watch.reg.set A == 1", 3, 518u)]
        [TestCase("watch.reg.set A = 1", 3, 518u)]
        [TestCase("watch.reg.set A == 040502", 1, 513u)]
        [TestCase("watch.reg.set A > 100", 1, 513u)]
        [TestCase("watch.reg.set A >= 040502", 1, 513u)]
        [TestCase("watch.reg.set A < 2", 3, 518u)]
        [TestCase("watch.reg.set A <= 1", 3, 518u)]
        [TestCase("watch.reg.set A != 0", 1, 513u)]
        [TestCase("watch.reg.set A <> 0", 1, 513u)]
        [TestCase("watch.reg.set A bitset 1", 3, 518u)]
        [TestCase("watch.reg.set A bitset 0x4000", 1, 513u)]
        [TestCase("watch.reg.set A bitclear 0x4000", 3, 518u)]
        public void AStop_PausesTheMachine_WhenTheRegisterComesToMeetIt(string command, int instructions, uint stoppedAt)
        {
            _run.RunText(command);
            Assert.That(_run.Errors, Is.Empty);

            long ran = _machine.Run(100);

            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.PAUSED), command);
            Assert.That(ran, Is.EqualTo(instructions));
            Assert.That(_cpu.CpuRegisters.PC, Is.EqualTo(stoppedAt));
        }

        // IOX 10 reads the clock card, IOX 13 writes its control register: an even address reads, an odd one writes.
        [TestCase("watch.set io:010", true)]
        [TestCase("watch.set io:010 --mode=read", true)]
        [TestCase("watch.set io:010 --mode=write", false)]
        [TestCase("watch.set io:013 --mode=write", true)]
        [TestCase("watch.set io:011", false)]
        [TestCase("watch.set 010", false)]
        public void AStopOnAnIoAddress_PausesTheMachine_WhenIoxUsesIt(string command, bool stops)
        {
            _run.RunText("mem.write --physical --words 1000 164010 164013 124000");
            _run.RunText(command);
            Assert.That(_run.Errors, Is.Empty);

            _machine.Run(100);

            Assert.That(_cpu.StopMode, Is.EqualTo(stops ? StopMode.PAUSED : StopMode.NONE), command);
        }

        [TestCase("watch.reg.set A == 5")]
        [TestCase("watch.reg.set A > 040502")]
        [TestCase("watch.reg.set A >= 040503")]
        [TestCase("watch.reg.set A < 1")]
        [TestCase("watch.reg.set A bitset 0x8000")]
        [TestCase("watch.reg.set A bitclear 0")]
        [TestCase("watch.reg.set X")]
        public void AStop_ThatIsNeverMet_LetsTheMachineRun(string command)
        {
            _run.RunText(command);
            Assert.That(_run.Errors, Is.Empty);

            Assert.That(_machine.Run(100), Is.EqualTo(100), command);
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
        }

        // SAA 1, SAA 1, COPY SA DT, JMP back to the first; A and T are 1 already, so no value ever changes.
        [TestCase("watch.reg.set A write", 1, 513u)]
        [TestCase("watch.reg.set A readwrite", 1, 513u)]
        [TestCase("watch.reg.set A read", 3, 515u)]
        [TestCase("watch.reg.set T write", 3, 515u)]
        [TestCase("watch.reg.set T rw", 3, 515u)]
        [TestCase("watch.reg.set T read", 100, 0u)]
        [TestCase("watch.reg.set A change", 100, 0u)]
        [TestCase("watch.reg.set X readwrite", 100, 0u)]
        public void AUseOfTheRegister_StopsAfterTheInstruction_AlsoWhenTheValueStays(string command, int instructions, uint stoppedAt)
        {
            _run.RunText("mem.write --physical --words 1000 170401 170401 146156 124375");
            _cpu.CpuRegisters.PC = 512;
            _run.RunText("cpu.reg.set A 1");
            _run.RunText("cpu.reg.set T 1");
            _run.RunText(command);
            Assert.That(_run.Errors, Is.Empty);

            Assert.That(_machine.Run(100), Is.EqualTo(instructions));
            Assert.That(_cpu.StopMode, Is.EqualTo(stoppedAt == 0 ? StopMode.NONE : StopMode.PAUSED));
            if (stoppedAt != 0) Assert.That(_cpu.CpuRegisters.PC, Is.EqualTo(stoppedAt));
        }

        [Test]
        public void TheList_SaysWhatEachStopWaitsFor()
        {
            _run.RunText("watch.reg.set A read");
            _run.RunText("watch.reg.set A write");
            _run.RunText("watch.reg.set A readwrite");
            _run.RunText("watch.reg.set A change");
            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines[0], Does.EndWith(": A is read"));
            Assert.That(_run.Lines[1], Does.EndWith(": A is written"));
            Assert.That(_run.Lines[2], Does.EndWith(": A is read or written"));
            Assert.That(_run.Lines[3], Does.EndWith(": A changes"));

            _run.Clear();
            _run.RunText("watch.reg.list");
            Assert.That(_run.Tables, Has.Count.EqualTo(1));
            string[] expected = { "it is read", "it is written", "it is read or written", "it changes" };
            for (int i = 0; i < expected.Length; i++) Assert.That(_run.Tables[0].Cell(i, 2), Is.EqualTo(expected[i]));
            Assert.That(_cpu.GetArmedRegisterWatches(), Has.Length.EqualTo(4), "a new stop leaves the others as they are");
            Assert.That(_cpu.GetArmedRegisterWatches()[0].Access, Is.EqualTo(RegisterWatchAccess.Read));
        }

        [Test]
        public void AValueStop_StopsOnlyWhenTheValueIsReachedAgain_NotWhileItHolds()
        {
            _run.RunText("watch.reg.set A == 1");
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
            _run.RunText("watch.reg.set A write");
            _run.RunText("watch.reg.set A == 1");
            RegisterWatch[] armed = _cpu.GetArmedRegisterWatches();

            _run.RunText("watch.reg.clear --id=" + armed[0].Id);
            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_machine.Run(100), Is.EqualTo(3), "the value stop is still there");
            Assert.That(_cpu.LastRegisterWatchHits, Is.EqualTo(new[] { armed[1].Id }));

            _run.RunText("watch.reg.clear");
            _cpu.ClearStopMode();
            Assert.That(_machine.Run(100), Is.EqualTo(100));
        }

        [Test]
        public void SettingOtherStops_LeavesTheRegisterStopWhereItIs()
        {
            _run.RunText("watch.reg.set A == 1");
            int number = _cpu.GetArmedRegisterWatches()[0].Id;

            _run.RunText("watch.set 0x5000");
            _run.RunText("watch.reg.set X");
            _run.RunText("break.set 0x4000");

            Assert.That(_run.Errors, Is.Empty);
            RegisterWatch[] armed = _cpu.GetArmedRegisterWatches();
            Assert.That(armed, Has.Length.EqualTo(2));
            Assert.That(armed[0].Id, Is.EqualTo(number), "it is the same stop, not a new one");
            Assert.That(_machine.Run(100), Is.EqualTo(3));
        }

        [Test]
        public void Clear_TakesOneRegister_OneNumber_OrAll_AndLeavesTheMemoryWatch()
        {
            _run.RunText("watch.set 0x5000");
            _run.RunText("watch.reg.set A");
            _run.RunText("watch.reg.set A == 1");
            _run.RunText("watch.reg.set X");
            _run.RunText("watch.reg.set T");
            Assert.That(_run.Errors, Is.Empty);
            RegisterWatch[] armed = _cpu.GetArmedRegisterWatches();
            Assert.That(armed, Has.Length.EqualTo(4));

            _run.RunText("watch.reg.clear --id=" + armed[1].Id);
            Assert.That(_cpu.GetArmedRegisterWatches(), Has.Length.EqualTo(3));
            Assert.That(_cpu.GetArmedRegisterWatches()[0].Id, Is.EqualTo(armed[0].Id));

            _run.RunText("watch.reg.clear x");
            Assert.That(_cpu.GetArmedRegisterWatches(), Has.Length.EqualTo(2));

            _run.Clear();
            _run.RunText("watch.reg.clear");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Cleared 2 register stop(s)." }));
            Assert.That(_cpu.GetArmedRegisterWatches(), Is.Empty);

            _run.Clear();
            _run.RunText("watch.reg.clear");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "No such register stop." }));

            _run.Clear();
            _run.RunText("watch.reg.list");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "(no register stops)" }));
            _run.Clear();
            _run.RunText("watch.list");
            Assert.That(_run.Lines, Is.Not.EqualTo(new[] { "(no watchpoints)" }), "the watch on memory is still there");
        }

        [TestCase("watch.reg.set NOPE", "Not set: Unknown register: NOPE")]
        [TestCase("watch.reg.set P read", "Not set: This processor does not tell when register P is read.")]
        [TestCase("watch.reg.set A frob 1", "watch.reg.set: unknown condition 'frob': use change, read, write, readwrite, ==, !=, <, >, <=, >=, bitset or bitclear.")]
        [TestCase("watch.reg.set A ==", "watch.reg.set: '==' needs a value.")]
        [TestCase("watch.reg.set A == zz", "watch.reg.set: cannot read the value: zz")]
        [TestCase("watch.reg.set A change 5", "watch.reg.set: 'change' takes no value: 5")]
        [TestCase("watch.reg.clear --id=x", "watch.reg.clear: not a number: x")]
        [TestCase("break.set 0x4000 --if \"A $ 1\"", null)]
        public void SomethingThatCannotBeSet_IsAnError_AndSetsNothing(string command, string? error)
        {
            _run.RunText(command);

            Assert.That(_run.Errors, Has.Count.EqualTo(1));
            if (error != null) Assert.That(_run.Errors[0], Is.EqualTo(error));
            Assert.That(_cpu.GetArmedRegisterWatches(), Is.Empty);
            Assert.That(_session.HasBreakpoints, Is.False);
        }

        [Test]
        public void ABreakPoint_SwitchedOffByItsNumber_StaysOff_WhenAnotherIsSet()
        {
            _run.RunText("break.set 1002");
            int number = _session.Breakpoints.GetId(514);

            _run.Clear();
            _run.RunText("break.off " + number);
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Breakpoint " + number + " is off." }));
            _run.RunText("break.set 0x4000");
            Assert.That(_session.Breakpoints.GetId(514), Is.EqualTo(number));
            Assert.That(_machine.Run(100), Is.EqualTo(100));

            _run.RunText("break.on " + number);
            _machine.Run(100);
            Assert.That(_cpu.CpuRegisters.PC, Is.EqualTo(514u));
            Assert.That(_run.Errors, Is.Empty);

            _run.RunText("break.off 999");
            Assert.That(_run.Errors, Has.Count.EqualTo(1));
        }

        [Test]
        public void ABreakPoint_WithACountOfHits_StopsAtThatArrival()
        {
            _run.RunText("break.set 1002 --hits ==3");
            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines[0], Does.EndWith(" when hits ==3"));

            // 1000, 1001, 1005, 1006 and then 1002 for the first time; five instructions a round.
            Assert.That(_machine.Run(100), Is.EqualTo(14));
            Assert.That(_cpu.CpuRegisters.PC, Is.EqualTo(514u));
        }
    }
}
