//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using NUnit.Framework;
using RetroCore.CPU.Base;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// The shared speed limiter. Where real time is measured the check is that at least so much
    /// passed; a busy computer only makes it longer.
    /// </summary>
    [TestFixture]
    public sealed class SpeedLimiterTests
    {
        private const int Cycles = 300_000;
        private const double Seconds = 0.3;

        private sealed class PlainCpu : CpuBase
        {
            public PlainCpu() : base(new MachineBaseTests.NullBus())
            {
                ClockSpeed = 1_000_000;
            }
        }

        /// <summary>Cycles that come in small steps are not lost.</summary>
        [Test]
        public void Add_InSmallSteps_HoldsTheSpeed()
        {
            SpeedLimiter limiter = new SpeedLimiter(new PlainCpu());
            Stopwatch wall = Stopwatch.StartNew();
            for (int i = 0; i < Cycles / 100; i++) limiter.Add(100);
            Assert.That(wall.Elapsed.TotalSeconds, Is.GreaterThanOrEqualTo(Seconds - 0.001));
        }

        /// <summary>The clock is followed by its difference, and a clock that starts again adds nothing.</summary>
        [Test]
        public void FollowClock_CountsTheDifference_AndTakesANewStart()
        {
            SpeedLimiter limiter = new SpeedLimiter(new PlainCpu { HostPaces = true });
            limiter.FollowClock(20_000);
            limiter.FollowClock(25_000);
            Assert.That(limiter.CyclesInBatch, Is.EqualTo(25_000));
            limiter.FollowClock(0);         // power-on: the clock starts again
            limiter.FollowClock(1_000);
            Assert.That(limiter.CyclesInBatch, Is.EqualTo(26_000));
            limiter.FollowClock(5_000);
            Assert.That(limiter.CyclesInBatch, Is.Zero, "a full batch was handed on");
        }

        /// <summary>With the host holding the speed the limiter does not wait: an hour of cycles passes at once.</summary>
        [Test]
        public void HostPaces_NothingWaits()
        {
            PlainCpu cpu = new PlainCpu { HostPaces = true };
            SpeedLimiter limiter = new SpeedLimiter(cpu);
            Stopwatch wall = Stopwatch.StartNew();
            for (int i = 0; i < 3600; i++) limiter.Add(1_000_000);
            Assert.That(wall.Elapsed.TotalSeconds, Is.LessThan(60));
        }
    }
}
