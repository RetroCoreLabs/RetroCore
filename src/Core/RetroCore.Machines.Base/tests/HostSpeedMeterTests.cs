//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>The busy rate and share of a machine that runs at host speed, with slices made up by the test.</summary>
    [TestFixture]
    public sealed class HostSpeedMeterTests
    {
        [Test]
        public void Nothing_is_shown_before_the_first_window()
        {
            HostSpeedMeter meter = new HostSpeedMeter();
            Assert.That((meter.HasReading, meter.Describe()), Is.EqualTo((false, "not measured yet")));
        }

        [Test]
        public void Waiting_lowers_the_share_not_the_rate()
        {
            // Two slices in the last second: the first starts the window, the second lasts 600 ms of which
            // 450 ms were asleep, with 6,000,000 instructions: 150 ms executing = 40 MIPS.
            HostSpeedMeter meter = new HostSpeedMeter();
            long ms = Stopwatch.Frequency / 1000;
            long start = Stopwatch.GetTimestamp();
            meter.SliceEnded(start, 0, 1_000_000);
            while (Stopwatch.GetTimestamp() - start < 600 * ms) { }
            meter.SliceEnded(start, 450 * ms, 7_000_000);
            Assert.That(meter.HasReading, Is.True);
            Assert.That(meter.BusyInstructionsPerSecond, Is.InRange(30_000_000.0, 41_000_000.0));
            Assert.That(meter.BusyShare, Is.InRange(0.2, 0.4));
            Assert.That(meter.WaitSeconds, Is.EqualTo(0.45).Within(0.001));
            Assert.That(meter.Describe(), Does.Contain("MIPS when busy"));
        }
    }
}
