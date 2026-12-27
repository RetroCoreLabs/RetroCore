//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Threading;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.Hosting.Tests.Fakes;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// The engine holds an attached machine's speed, and holds it alone: the machine's own CPU
    /// throttle is off meanwhile, and the engine's waits add up to the right time.
    /// </summary>
    /// <remarks>
    /// Both used to wait, each by its own count. On the C128 the sound buffer then never filled
    /// (measured 2026-12-27: about 1000 samples of the 3072 it should hold, and gaps in the sound).
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class EnginePaceTests
    {
        /// <summary>The fake machine's rated clock.</summary>
        private const int RatedHz = 600_000;

        /// <summary>
        /// Five seconds' worth of cycles pass the throttle of an attached machine at once. A slow
        /// computer cannot make this fail: it only has to be done before the five seconds are over.
        /// </summary>
        [Test]
        public void AttachedMachine_IsNotHeldByItsOwnThrottle()
        {
            using EmulationEngine engine = new EmulationEngine();
            ThrottledMachine machine = new ThrottledMachine();
            engine.AttachMachine(machine);

            Stopwatch wall = Stopwatch.StartNew();
            machine.Cpu.DelayClockSpeedTicks(5 * RatedHz);

            Assert.That(wall.Elapsed.TotalSeconds, Is.LessThan(4.0), "the machine's own throttle still waits");
        }

        /// <summary>
        /// A machine taken off the engine has its own throttle back, for a program that runs it by itself.
        /// </summary>
        [Test]
        public void DetachedMachine_HasItsOwnThrottleBack()
        {
            using EmulationEngine engine = new EmulationEngine();
            ThrottledMachine machine = new ThrottledMachine();
            engine.AttachMachine(machine);
            engine.DetachMachine();

            Stopwatch wall = Stopwatch.StartNew();
            machine.Cpu.DelayClockSpeedTicks(RatedHz / 2);

            Assert.That(wall.Elapsed.TotalSeconds, Is.GreaterThan(0.45), "the machine's own throttle does not wait");
        }

        /// <summary>
        /// The machine never gets ahead of the wall clock by more than two frames, at any speed setting.
        /// </summary>
        /// <param name="speedPercent">The speed setting.</param>
        /// <remarks>
        /// The engine dropped the part of a millisecond a sleep cannot do at every frame, so a machine
        /// without sound ran about 4 % too fast. A busy computer only makes the machine slower, so the
        /// check cannot fail from load.
        /// </remarks>
        [TestCase(100)]
        [TestCase(200)]
        [TestCase(50)]
        public void Machine_DoesNotRunAheadOfTheWallClock(int speedPercent)
        {
            using EmulationEngine engine = new EmulationEngine();
            ThrottledMachine machine = new ThrottledMachine();
            engine.AttachMachine(machine);
            engine.SpeedPercent = speedPercent;

            Stopwatch wall = Stopwatch.StartNew();
            engine.Start();
            Thread.Sleep(3_000);
            engine.Stop();
            double seconds = wall.Elapsed.TotalSeconds;

            double emulated = machine.Cpu.TotalCycles / (RatedHz * speedPercent / 100.0);
            Assert.That(emulated, Is.LessThan(seconds + (2.0 / 60.0)),
                "the machine ran " + emulated.ToString("0.000") + " s in " + seconds.ToString("0.000") + " s");
            Assert.That(emulated, Is.GreaterThan(seconds * 0.3), "the machine hardly ran at all");
        }

        /// <summary>
        /// A machine that runs its cycles at once and has a CPU throttle, like the C64 and others.
        /// </summary>
        private sealed class ThrottledMachine : MachineBase
        {
            /// <summary>The CPU whose cycle counter the machine advances.</summary>
            private readonly CountingCpu _cpu;

            /// <summary>Creates the machine at <see cref="RatedHz"/>.</summary>
            public ThrottledMachine() : this(new NullBus())
            {
            }

            /// <summary>Creates the machine over a bus.</summary>
            /// <param name="bus">The bus the CPU sits on; never read.</param>
            private ThrottledMachine(ISystemBus bus) : this(bus, new CountingCpu(bus))
            {
            }

            /// <summary>Creates the machine over a bus and its CPU.</summary>
            /// <param name="bus">The bus.</param>
            /// <param name="cpu">The counting CPU.</param>
            private ThrottledMachine(ISystemBus bus, CountingCpu cpu) : base(bus, cpu)
            {
                _cpu = cpu;
                _cpu.ClockSpeed = RatedHz;
                CpuClockHz = RatedHz;
            }

            /// <inheritdoc/>
            public override long Run(int maxInstructions)
            {
                _cpu.Retire(maxInstructions);
                return maxInstructions;
            }

            /// <inheritdoc/>
            public override void Reset()
            {
            }
        }

        /// <summary>A CPU that only counts cycles.</summary>
        private sealed class CountingCpu : CpuBase
        {
            /// <summary>Creates the CPU over a bus.</summary>
            /// <param name="bus">The bus; never read.</param>
            public CountingCpu(ISystemBus bus) : base(bus)
            {
            }

            /// <summary>Retires cycles.</summary>
            /// <param name="cycles">How many.</param>
            public void Retire(long cycles)
            {
                TotalCycles += cycles;
            }
        }
    }
}
