//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using NUnit.Framework;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// The speed limiter of the C64: the machine does not run ahead of the speed that is set,
    /// however short the slices are that a host asks <see cref="C64Machine.Run"/> for, and the time
    /// in which the video chip holds the processor counts too.
    /// </summary>
    [TestFixture]
    public sealed class C64SpeedLimiterTests
    {
        private const double TicksPerSecond = 985_248;      // the PAL system clock

        // A quarter of real time. At full speed a busy computer can be slower than the C64 by
        // itself, and then a limiter that does nothing would not show.
        private const double Speed = 0.25;

        // What the limiter may still hold back: one batch of 30 000 cycles and one instruction.
        private const double Room = 0.031;

        /// <summary>
        /// Runs one and a half emulated seconds with the text screen on. The video chip holds the
        /// processor about 5 % of that time, more than the room given. A slow computer only makes
        /// the real time longer, so the check cannot fail from load.
        /// </summary>
        /// <param name="sliceInstructions">Instructions per call of <c>Run</c>.</param>
        [TestCase(2_000)]
        [TestCase(200_000)]
        public void Run_InSlices_DoesNotRunAheadOfTheSpeedSet(int sliceInstructions)
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            DeviceScheduler scheduler = c64.DeviceScheduler!;
            c64.Cpu.TurboMode = true;
            while (scheduler.CurrentTick < 3 * TicksPerSecond) c64.Run(20_000);     // to the BASIC prompt
            c64.Cpu.TurboMode = false;
            c64.Cpu.SpeedFactor = Speed;

            long start = scheduler.CurrentTick;
            Stopwatch wall = Stopwatch.StartNew();
            while (scheduler.CurrentTick - start < 1.5 * TicksPerSecond) c64.Run(sliceInstructions);
            wall.Stop();

            double emulated = (scheduler.CurrentTick - start) / TicksPerSecond;
            Assert.That(wall.Elapsed.TotalSeconds, Is.GreaterThanOrEqualTo((emulated - Room) / Speed),
                emulated.ToString("0.000") + " emulated seconds at a quarter of the speed");
        }
    }
}
