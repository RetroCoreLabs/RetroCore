//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>The speed readout in the bottom row keeps its length while the numbers change.</summary>
    [TestFixture]
    public sealed class SpeedReadoutTests
    {
        /// <summary>From not measured to 100 times the rated clock: the same length.</summary>
        /// <param name="ratedHz">The rated clock.</param>
        [TestCase(985_248.0)]
        [TestCase(1_022_727.0)]
        [TestCase(7_833_600.0)]
        [TestCase(25_000_000.0)]
        [TestCase(0.0)]
        public void Clock_KeepsItsLength(double ratedHz)
        {
            int length = SpeedReadout.Clock(0.0, ratedHz).Length;
            double[] measured = { 1.0, 900.0, 98_000.0, 999_999.0, 1_000_000.0, 9_994_000.0, 9_996_000.0, 50_000_000.0, 98_000_000.0 };
            for (int i = 0; i < measured.Length; i++)
            {
                string text = SpeedReadout.Clock(measured[i], ratedHz);
                Assert.That(text, Has.Length.EqualTo(length), text);
            }
        }

        /// <summary>The numbers and their places.</summary>
        [Test]
        public void Clock_ShowsMeasuredRatedAndPercent()
        {
            Assert.That(SpeedReadout.Clock(10_750_000.0, 25_000_000.0), Is.EqualTo("  10.75 / 25.00 MHz (  43%)"));
            Assert.That(SpeedReadout.Clock(341_000_000.0, 10_000_000.0), Is.EqualTo(" 341.00 / 10.00 MHz (3410%)"));
            Assert.That(SpeedReadout.Clock(0.0, 1_022_727.0), Is.EqualTo("     \u2014 / 1.02 MHz (   \u2014%)"));
        }

        /// <summary>The pictures per second and the reading of a machine at host speed.</summary>
        [Test]
        public void FpsAndHostSpeed_KeepTheirLength()
        {
            Assert.That(SpeedReadout.Fps(0.0), Is.EqualTo("  0.0 fps"));
            Assert.That(SpeedReadout.Fps(59.94), Is.EqualTo(" 59.9 fps"));
            Assert.That(SpeedReadout.Fps(120.0), Is.EqualTo("120.0 fps"));
            Assert.That(SpeedReadout.HostSpeed(true, 52_300_000.0, 0.12), Is.EqualTo("  52.3 MIPS when busy,  12 % busy"));
            int length = SpeedReadout.HostSpeed(false, 0.0, 0.0).Length;
            Assert.That(SpeedReadout.HostSpeed(true, 1_234_500_000.0, 1.0), Has.Length.EqualTo(length));
        }
    }
}
