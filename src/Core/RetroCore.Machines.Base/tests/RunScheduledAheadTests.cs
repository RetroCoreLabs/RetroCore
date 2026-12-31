//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.CPU.Base;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// <see cref="MachineBase.RunScheduledAhead{TStep}"/>: the run loop of a CPU that can run many
    /// instructions at once.
    /// </summary>
    [TestFixture]
    public class RunScheduledAheadTests
    {
        /// <summary>
        /// A machine that runs at most <see cref="AtOnce"/> instructions ahead.
        /// </summary>
        private sealed class AheadMachine : MachineBaseTests.ToyMachine
        {
            private readonly MachineBaseTests.CountingCpu _cpu;

            public int AtOnce;
            public int StopAfter = int.MaxValue;
            public int BreakAt = int.MaxValue;
            public int MostSeen;
            public int Ahead;
            public int Alone;

            public AheadMachine(MachineBaseTests.CountingCpu cpu) : base(new MachineBaseTests.NullBus(), cpu)
            {
                _cpu = cpu;
            }

            public override long Run(int maxInstructions) => RunScheduledAhead(new Step(this), maxInstructions);

            private readonly struct Step : IScheduledCpuRunAhead
            {
                private readonly AheadMachine _machine;

                public Step(AheadMachine machine) => _machine = machine;

                public int RunAhead(int most)
                {
                    if (most > _machine.MostSeen) _machine.MostSeen = most;
                    int ran = System.Math.Min(most, _machine.AtOnce);
                    _machine.Ahead += ran;
                    return ran;
                }

                public void Execute()
                {
                    if (_machine.Alone + 1 == _machine.BreakAt)
                    {
                        _machine.Break();
                        return;
                    }
                    _machine.Alone++;
                    if (_machine.Alone == _machine.StopAfter) _machine.Stop();
                }
            }

            public void Break() => _cpu.EnterStopMode(StopMode.PAUSED, "a breakpoint");
        }

        [TestCase(0, 1000, 0, 1000)]
        [TestCase(9, 1000, 900, 100)]
        [TestCase(9, 9, 9, 0)]
        [TestCase(5000, 1000, 1000, 0)]
        public void ItRunsExactlyWhatItIsAskedFor(int atOnce, int most, int ahead, int alone)
        {
            AheadMachine machine = new AheadMachine(new MachineBaseTests.CountingCpu(new MachineBaseTests.NullBus())) { AtOnce = atOnce };
            Assert.That(machine.Run(most), Is.EqualTo(most));
            Assert.That(machine.Ahead, Is.EqualTo(ahead));
            Assert.That(machine.Alone, Is.EqualTo(alone));
            Assert.That(machine.MostSeen, Is.EqualTo(most));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        [Test]
        public void AStopOfTheMachine_EndsIt()
        {
            AheadMachine machine = new AheadMachine(new MachineBaseTests.CountingCpu(new MachineBaseTests.NullBus())) { AtOnce = 9, StopAfter = 3 };
            Assert.That(machine.Run(1000), Is.EqualTo(30));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        [Test]
        public void AStopOfTheCpu_EndsItInFrontOfTheInstruction()
        {
            AheadMachine machine = new AheadMachine(new MachineBaseTests.CountingCpu(new MachineBaseTests.NullBus())) { AtOnce = 9, BreakAt = 1 };
            Assert.That(machine.Run(1000), Is.EqualTo(9));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
        }

        [Test]
        public void ACpuTheDebuggerHolds_RunsNothingUntilItIsLetGo()
        {
            AheadMachine machine = new AheadMachine(new MachineBaseTests.CountingCpu(new MachineBaseTests.NullBus())) { AtOnce = 9 };
            machine.Break();
            Assert.That(machine.Run(1000), Is.Zero);
            Assert.That(machine.Ahead + machine.Alone, Is.Zero);
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));

            machine.Cpu.ClearStopMode();
            Assert.That(machine.Run(1000), Is.EqualTo(1000));
        }
    }
}
