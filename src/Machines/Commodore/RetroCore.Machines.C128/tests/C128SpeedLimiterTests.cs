//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// The speed limiter of the C128: with the limiter on (the default) the machine does not
    /// run ahead of the speed that is set, however short the slices are that a host
    /// asks <see cref="C128Machine.Run"/> for.
    /// </summary>
    /// <remarks>
    /// The limiter pauses once per 30 000 processor cycles
    /// (<c>CpuBase.DelayClockSpeedTicks</c>). Until 2026-12-26 the count of cycles since the
    /// last pause was a local variable of <c>Run</c>, so a call that ran fewer than 30 000
    /// cycles never paused and its cycles were forgotten: measured then, 10 emulated seconds
    /// in slices of 20 000 instructions took 5.55 seconds on the wall clock.
    /// </remarks>
    [TestFixture]
    public sealed class C128SpeedLimiterTests
    {
        // Ticks of the device scheduler per emulated second (the PAL system clock).
        private const double TicksPerSecond = 985248.0;

        // The speed the test sets: a tenth of real time, the lowest a host offers
        // (MachineBase.MinSpeedPercent). At full speed a busy computer can be slower than the
        // C128 by itself, and then a limiter that does nothing would not show.
        private const double Speed = 0.1;

        /// <summary>
        /// Runs half an emulated second at a tenth of the speed, in slices of a given number
        /// of instructions, and checks that at least 4.5 seconds passed on the wall clock (5
        /// seconds less one batch of 30 000 cycles the limiter may still hold, with room). A
        /// slow computer only makes the wall time longer, so the check cannot fail from load.
        /// </summary>
        /// <param name="sliceInstructions">Instructions per call of <c>Run</c>.</param>
        [TestCase(2000)]
        [TestCase(20000)]
        [TestCase(200000)]
        public void Run_InSlices_LimiterOn_DoesNotRunAheadOfTheSpeedSet(int sliceInstructions)
        {
            using C128Machine c128 = C128TestSupport.BuildBootMachine();
            Assert.That(c128.Cpu.TurboMode, Is.False, "the limiter is on in a new machine");
            Assert.That(c128.DeviceScheduler, Is.Not.Null, "the C128 runs its chips from the device scheduler");
            RetroCore.Machines.Base.Scheduler.DeviceScheduler scheduler = c128.DeviceScheduler!;
            c128.Cpu.SpeedFactor = Speed;

            long startTick = scheduler.CurrentTick;
            Stopwatch wall = Stopwatch.StartNew();
            while ((scheduler.CurrentTick - startTick) / TicksPerSecond < 0.5)
            {
                c128.Run(sliceInstructions);
            }
            wall.Stop();

            double emulated = (scheduler.CurrentTick - startTick) / TicksPerSecond;
            Assert.That(wall.Elapsed.TotalSeconds, Is.GreaterThanOrEqualTo((emulated - 0.05) / Speed),
                "the machine ran " + emulated.ToString("0.00") + " emulated seconds in "
                + wall.Elapsed.TotalSeconds.ToString("0.00") + " seconds of real time at a tenth of the speed, in slices of "
                + sliceInstructions + " instructions");
        }

        /// <summary>
        /// At the BASIC prompt with the 40-column text screen on, where the video chip holds the 8502
        /// about 5 % of the time, the machine does not run ahead by more than one batch of the limiter.
        /// </summary>
        /// <param name="sliceInstructions">Instructions per call of <c>Run</c>.</param>
        /// <param name="fast">Whether the 8502 runs at 2 MHz; the chips stay at 1 MHz.</param>
        [TestCase(2_000, false)]
        [TestCase(200_000, false)]
        [TestCase(2_000, true)]
        public void Run_AtTheBasicPrompt_CountsTheTimeTheVideoChipTakes(int sliceInstructions, bool fast)
        {
            const double QuarterSpeed = 0.25;
            const double OneBatch = 0.031;
            using C128Machine c128 = C128TestSupport.BuildBootMachine();
            RetroCore.Machines.Base.Scheduler.DeviceScheduler scheduler = c128.DeviceScheduler!;
            c128.Cpu.TurboMode = true;
            while (scheduler.CurrentTick < 4 * TicksPerSecond) c128.Run(20_000);
            if (fast) c128.Bus.WriteMemory(0xD030, 0x01);
            c128.Cpu.TurboMode = false;
            c128.Cpu.SpeedFactor = QuarterSpeed;

            long start = scheduler.CurrentTick;
            Stopwatch wall = Stopwatch.StartNew();
            while (scheduler.CurrentTick - start < 1.5 * TicksPerSecond) c128.Run(sliceInstructions);
            wall.Stop();

            Assert.That(c128.Fast, Is.EqualTo(fast), "the speed of the 8502");
            double emulated = (scheduler.CurrentTick - start) / TicksPerSecond;
            Assert.That(wall.Elapsed.TotalSeconds, Is.GreaterThanOrEqualTo((emulated - OneBatch) / QuarterSpeed),
                emulated.ToString("0.000") + " emulated seconds at a quarter of the speed");
        }

        /// <summary>
        /// The time the Z80 ran is not waited for a second time when the 8502 takes over, as CP/M lets it do for
        /// each disk call. The Z80 runs two emulated seconds without a limit; at a tenth of the speed the 8502
        /// would wait 20 seconds for them.
        /// </summary>
        [Test]
        public void Run_The8502AfterTheZ80_DoesNotWaitForTheZ80sTime()
        {
            const ushort Program = 0x2000;
            using C128Machine c128 = new C128Machine(null, null, new byte[0x4000]);
            c128.Run(1);                          // takes the reset
            c128.Poke(Program, 0x18);             // JR to itself on the Z80
            c128.Poke(Program + 1, 0xFE);
            c128.Poke(0xD505, 0x00);              // the Z80
            c128.Z80.Registers.State.PC = Program;
            c128.Z80.TurboMode = true;
            long start = c128.DeviceScheduler!.CurrentTick;
            while (c128.DeviceScheduler.CurrentTick - start < 2 * TicksPerSecond) c128.Run(10_000);
            c128.Poke(Program, 0xEA);             // NOP on the 8502
            c128.Poke(0xD505, 0x01);
            c128.Cpu.Registers.State.PC = Program;
            c128.Cpu.SpeedFactor = Speed;

            Stopwatch wall = Stopwatch.StartNew();
            c128.Run(1);
            wall.Stop();

            Assert.That(wall.Elapsed.TotalSeconds, Is.LessThan(10));
        }

        /// <summary>
        /// When the program that runs the C128 holds its speed, the limiters of both CPUs are off,
        /// and a speed setting made meanwhile does not switch them on again.
        /// </summary>
        [Test]
        public void HostPaces_SwitchesTheLimitersOfBothCpusOffAndOnAgain()
        {
            using C128Machine c128 = C128TestSupport.BuildBootMachine();

            c128.SetHostPaces(true);
            c128.ApplyRunSpeed(2.0, fullSpeed: false);
            Assert.That(c128.Cpu.HostPaces, Is.True, "8502");
            Assert.That(c128.Z80.HostPaces, Is.True, "Z80");
            Assert.That(c128.Z80.SpeedFactor, Is.EqualTo(2.0));

            c128.SetHostPaces(false);
            Assert.That(c128.Cpu.HostPaces, Is.False, "8502");
            Assert.That(c128.Z80.HostPaces, Is.False, "Z80");
        }
    }
}
