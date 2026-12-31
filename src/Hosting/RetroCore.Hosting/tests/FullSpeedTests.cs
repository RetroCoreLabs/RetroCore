//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.Hosting.Tests.Fakes;
using RetroCore.Machines.Base;
using RetroCore.Testing;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// <see cref="EmulationEngine.FullSpeed"/>: off, the engine holds a machine to its rated clock;
    /// on, it runs the machine as fast as the host can.
    /// </summary>
    /// <remarks>
    /// Ronny, 2026-10-29: "can we have cpus that are more than 10mhz, i want full speed". The
    /// 10 MHz RISC-V machines were held at 10 MHz only by the engine waiting out each frame. The
    /// fake machine here costs almost nothing per instruction, so any host can run it far above
    /// its rated clock - which makes the difference between the two modes large and plain.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class FullSpeedTests
    {
        /// <summary>The fake machine's rated clock.</summary>
        private const double RatedHz = 600_000.0;

        /// <summary>
        /// A rated clock far above the 120 MHz that one 2-million-cycle slice per frame allows at
        /// 60 frames a second.
        /// </summary>
        private const double FastRatedHz = 600_000_000.0;

        /// <summary>How long each mode runs, in milliseconds.</summary>
        private const int RunMs = 1_000;

        /// <summary>
        /// At normal speed the engine gives the machine its rated clock and no more.
        /// </summary>
        [Test]
        public void Normal_HoldsTheMachineToItsRatedClock()
        {
            long cycles = RunFor(fullSpeed: false);

            // One second at 600 kHz is 600,000 cycles. The upper bound is the point: without the
            // engine's wait the fake would run many millions.
            Assert.That(cycles, Is.LessThan((long)(RatedHz * 1.5)),
                "at normal speed the machine ran faster than its rated clock");
            Assert.That(cycles, Is.GreaterThan((long)(RatedHz * 0.3)),
                "at normal speed the machine hardly ran at all");
        }

        /// <summary>
        /// At normal speed a machine rated far above 120 MHz still gets its rated clock: the engine
        /// runs a frame bigger than one slice as several slices, rather than one slice and a wait.
        /// </summary>
        /// <remarks>
        /// The 1 GHz RISC-V Debian machines were held to 120 MHz by the old clamp whenever the guest
        /// waited in WFI, so every timer wait in the guest took eight times as long in the app.
        /// </remarks>
        [Test]
        public void Normal_GivesAMachineAbove120MHzItsRatedClock()
        {
            long cycles = RunFor(fullSpeed: false, FastRatedHz);

            Assert.That(cycles, Is.GreaterThan((long)(FastRatedHz * 0.5)),
                "at normal speed a 600 MHz machine ran " + cycles + " cycles in " + RunMs + " ms");
            Assert.That(cycles, Is.LessThan((long)(FastRatedHz * 1.5)),
                "at normal speed the machine ran faster than its rated clock");
        }

        /// <summary>
        /// At full speed the engine stops waiting and the machine runs far past its rated clock.
        /// </summary>
        [Test]
        public void Full_RunsTheMachineFarPastItsRatedClock()
        {
            long cycles = RunFor(fullSpeed: true);

            Assert.That(cycles, Is.GreaterThan((long)(RatedHz * 5)),
                "at full speed the machine still ran near its rated clock: " + cycles + " cycles in "
                + RunMs + " ms");
        }

        /// <summary>
        /// A machine that keeps its own real time is run like full speed with the setting off.
        /// </summary>
        [Test]
        public void Normal_RunsAMachineThatKeepsItsOwnTimeFarPastItsRatedClock()
        {
            long cycles = RunFor(fullSpeed: false, hostSpeed: true);

            Assert.That(cycles, Is.GreaterThan((long)(RatedHz * 5)));
        }

        /// <summary>
        /// At 200 % the engine gives the machine twice its rated clock.
        /// </summary>
        [Test]
        public void Speed200_RunsTwiceTheRatedClock()
        {
            long cycles = RunFor(fullSpeed: false, RatedHz, 200);

            Assert.That(cycles, Is.GreaterThan((long)(RatedHz * 2 * 0.6)),
                "at 200 % the machine ran " + cycles + " cycles in " + RunMs + " ms");
            Assert.That(cycles, Is.LessThan((long)(RatedHz * 2 * 1.5)),
                "at 200 % the machine ran faster than twice its rated clock");
        }

        /// <summary>
        /// At 50 % the engine gives the machine half its rated clock.
        /// </summary>
        [Test]
        public void Speed50_RunsHalfTheRatedClock()
        {
            long cycles = RunFor(fullSpeed: false, RatedHz, 50);

            Assert.That(cycles, Is.LessThan((long)(RatedHz * 0.5 * 1.5)),
                "at 50 % the machine ran " + cycles + " cycles in " + RunMs + " ms");
            Assert.That(cycles, Is.GreaterThan((long)(RatedHz * 0.5 * 0.3)),
                "at 50 % the machine hardly ran at all");
        }

        /// <summary>
        /// The speed setting reaches the machine's own CPU throttle, both when it changes and when
        /// a machine is attached after it was set; full speed switches that throttle off.
        /// </summary>
        [Test]
        public void SpeedSetting_ReachesTheMachinesCpuThrottle()
        {
            using EmulationEngine engine = new EmulationEngine();
            engine.SpeedPercent = 250;
            CountingMachine machine = new CountingMachine();
            engine.AttachMachine(machine);

            Assert.That(machine.Cpu.SpeedFactor, Is.EqualTo(2.5));
            Assert.That(machine.Cpu.TurboMode, Is.False);

            engine.FullSpeed = true;
            Assert.That(machine.Cpu.TurboMode, Is.True);

            engine.FullSpeed = false;
            engine.SpeedPercent = 50;
            Assert.That(machine.Cpu.TurboMode, Is.False);
            Assert.That(machine.Cpu.SpeedFactor, Is.EqualTo(0.5));
        }

        /// <summary>
        /// A speed outside 10-1000 % is held to the nearest end.
        /// </summary>
        [Test]
        public void SpeedSetting_IsHeldToTheAllowedRange()
        {
            using EmulationEngine engine = new EmulationEngine();

            engine.SpeedPercent = 1;
            Assert.That(engine.SpeedPercent, Is.EqualTo(MachineBase.MinSpeedPercent));

            engine.SpeedPercent = 50_000;
            Assert.That(engine.SpeedPercent, Is.EqualTo(MachineBase.MaxSpeedPercent));
        }

        /// <summary>
        /// A web page has no engine thread and calls <see cref="EmulationEngine.TickFrame"/> itself. Full
        /// speed there also runs the machine for the whole frame, not for one slice.
        /// </summary>
        [Test]
        public void Full_RunsTheWholeFrame_AlsoWhenTheHostDrivesTheFrames()
        {
            const int Frames = 5;
            using EmulationEngine engine = new EmulationEngine();
            CountingMachine machine = new CountingMachine();
            engine.AttachMachine(machine);
            engine.FullSpeed = true;

            for (int i = 0; i < Frames; i++) engine.TickFrame();

            // One slice is a sixtieth of the rated clock.
            Assert.That(machine.Cpu.TotalCycles, Is.GreaterThan((long)(RatedHz / 60 * Frames * 10)));
        }

        /// <summary>
        /// With the speed limit off, a machine that does not run gets the frames of the normal speed, so the engine
        /// sleeps between them. Paused, it took a whole processor core before.
        /// </summary>
        /// <param name="why">Why the machine does not run.</param>
        [TestCase("paused")]
        [TestCase("halted")]
        [TestCase("no machine")]
        public void Full_WaitsBetweenFrames_WhileNothingRuns(string why)
        {
            const double Second = 1000.0;
            int frames = 0;
            SimulatedClock clock = new SimulatedClock(Second, Second, static _ => { });
            using EmulationEngine engine = new EmulationEngine { Clock = clock };
            if (why != "no machine") engine.AttachMachine(new CountingMachine());
            engine.FullSpeed = true;
            if (why == "paused") engine.SetAutoRun(false);
            if (why == "halted") ((CountingMachine)engine.CurrentMachine!).Halt();
            engine.AddFrameServiceHook(() => { if (clock.NowMs < Second) frames++; });

            engine.Start();
            try
            {
                Assert.That(clock.WaitForEnd(20_000), Is.True);
            }
            finally
            {
                engine.Stop();
            }

            Assert.That(frames, Is.InRange(why == "no machine" ? 0 : 50, 62));
            Assert.That(clock.SleptMs, Is.GreaterThan(Second * 0.9));
        }

        /// <summary>
        /// Full speed still lets another thread take control between frames, so a power-off or a
        /// machine swap is not shut out by a machine that never stops running.
        /// </summary>
        [Test]
        public void Full_StillLetsControlIn()
        {
            using EmulationEngine engine = new EmulationEngine();
            CountingMachine machine = new CountingMachine();
            engine.AttachMachine(machine);
            engine.FullSpeed = true;
            engine.Start();
            try
            {
                Thread.Sleep(200);
                bool ran = false;
                Thread control = new Thread(() => engine.Invoke(() => ran = true));
                control.IsBackground = true;
                control.Start();
                Assert.That(control.Join(2_000), Is.True, "control did not get in within 2 s at full speed");
                Assert.That(ran, Is.True);
            }
            finally
            {
                engine.Stop();
            }
        }

        /// <summary>
        /// A machine marked with <c>StartsAtFullSpeed</c> is attached at full speed; the next machine
        /// is not, and a user who asked for a speed to hold gets it.
        /// </summary>
        [Test]
        public void AMachineThatStartsAtFullSpeed_DoesSo_AndTheNextOneDoesNot()
        {
            using EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new FreeRunningMachine());
            Assert.That(engine.FullSpeed, Is.True);

            CountingMachine next = new CountingMachine();
            engine.AttachMachine(next);
            Assert.That(engine.FullSpeed, Is.False);
            Assert.That(next.Cpu.TurboMode, Is.False);

            engine.MachineMayStartAtFullSpeed = false;
            engine.AttachMachine(new FreeRunningMachine());
            Assert.That(engine.FullSpeed, Is.False);
        }

        /// <summary>Runs the fake machine in the engine for <see cref="RunMs"/>.</summary>
        /// <param name="fullSpeed">The engine's speed setting.</param>
        /// <param name="ratedHz">The machine's rated clock.</param>
        /// <param name="speedPercent">The speed setting, in percent of the rated clock.</param>
        /// <returns>The cycles the machine ran.</returns>
        private static long RunFor(bool fullSpeed, double ratedHz = RatedHz, int speedPercent = 100, bool hostSpeed = false)
        {
            using EmulationEngine engine = new EmulationEngine();
            CountingMachine machine = new CountingMachine(ratedHz) { HostSpeed = hostSpeed };
            engine.AttachMachine(machine);
            engine.FullSpeed = fullSpeed;
            engine.SpeedPercent = speedPercent;
            engine.Start();
            try
            {
                Thread.Sleep(RunMs);
            }
            finally
            {
                engine.Stop();
            }
            return machine.Cpu.TotalCycles;
        }

        /// <summary>The same machine, marked as one that starts at full speed.</summary>
        [RetroCore.Abstractions.Machines.Machine(Id = "free-running-test", DisplayName = "Free running test machine", StartsAtFullSpeed = true)]
        private sealed class FreeRunningMachine : CountingMachine
        {
        }

        /// <summary>
        /// A machine whose Run retires the asked-for instructions at once, one cycle each.
        /// </summary>
        private class CountingMachine : MachineBase
        {
            /// <summary>The CPU whose cycle counter the machine advances.</summary>
            private readonly CountingCpu _cpu;

            /// <summary>Gets or sets what <see cref="RunsAtHostSpeed"/> says.</summary>
            public bool HostSpeed { get; set; }

            /// <inheritdoc/>
            public override bool RunsAtHostSpeed => HostSpeed;

            /// <summary>Creates the machine at <see cref="RatedHz"/>.</summary>
            public CountingMachine() : this(RatedHz)
            {
            }

            /// <summary>Creates the machine at a rated clock.</summary>
            /// <param name="ratedHz">The rated clock.</param>
            public CountingMachine(double ratedHz) : this(new NullBus(), ratedHz)
            {
            }

            /// <summary>Creates the machine over a bus.</summary>
            /// <param name="bus">The bus the CPU sits on; never read.</param>
            /// <param name="ratedHz">The rated clock.</param>
            private CountingMachine(ISystemBus bus, double ratedHz) : this(bus, new CountingCpu(bus), ratedHz)
            {
            }

            /// <summary>Creates the machine over a bus and its CPU.</summary>
            /// <param name="bus">The bus.</param>
            /// <param name="cpu">The counting CPU.</param>
            /// <param name="ratedHz">The rated clock.</param>
            private CountingMachine(ISystemBus bus, CountingCpu cpu, double ratedHz) : base(bus, cpu)
            {
                _cpu = cpu;
                CpuClockHz = ratedHz;
            }

            /// <summary>Halts the machine.</summary>
            public void Halt() => EnterHalted();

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

            /// <summary>Retires <paramref name="cycles"/> cycles.</summary>
            /// <param name="cycles">How many.</param>
            public void Retire(long cycles)
            {
                TotalCycles += cycles;
            }
        }
    }
}
