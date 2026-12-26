//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Base.Tests
{
    /// <summary>
    /// The NE558 quad timer (Philips product specification, 31 August 1994): four one-shots
    /// triggered together, each running for its RC time on the machine's clock.
    /// </summary>
    [TestFixture]
    public class Ne558QuadTimerTests
    {
        private long _now;

        /// <summary>
        /// Starts every test at time 0.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _now = 0;
        }

        /// <summary>
        /// The outputs read 0 at power on, before the first trigger.
        /// </summary>
        [Test]
        public void PowerOn_OutputsReadZero()
        {
            Ne558QuadTimer timer = Microsecond(0);
            timer.SetResistance(0, 1_000);
            Assert.That(timer.Outputs, Is.EqualTo(0));
        }

        /// <summary>
        /// Each section runs for R x C on the machine's clock: with 0.022 uF, 10 K is 220 us and
        /// 150 K is 3300 us, counted here in 1 MHz clock counts.
        /// </summary>
        [Test]
        public void Trigger_EachSectionFallsAfterItsRcTime()
        {
            Ne558QuadTimer timer = Microsecond(0);
            timer.SetResistance(0, 10_000);
            timer.SetResistance(1, 150_000);
            timer.SetResistance(2, 0);
            timer.SetResistance(3, 0);
            Assert.That(timer.PulseClocks(150_000), Is.EqualTo(3_300));

            timer.TriggerAll();
            Assert.That(timer.Outputs, Is.EqualTo(0x03), "sections at 0 ohm end at once");
            _now = 219;
            Assert.That(timer.Outputs, Is.EqualTo(0x03));
            _now = 220;
            Assert.That(timer.Outputs, Is.EqualTo(0x02), "10 K fell at 220 us");
            _now = 3_299;
            Assert.That(timer.IsRunning(1), Is.True);
            _now = 3_300;
            Assert.That(timer.Outputs, Is.EqualTo(0));
        }

        /// <summary>
        /// A trigger while a section runs does not start it again ("output independent of trigger
        /// conditions"); a trigger after it fell starts a whole new time.
        /// </summary>
        [Test]
        public void TriggerWhileRunning_ChangesNothing()
        {
            Ne558QuadTimer timer = Microsecond(0);
            timer.SetResistance(0, 10_000);
            timer.TriggerAll();
            _now = 200;
            timer.TriggerAll();
            _now = 220;
            Assert.That(timer.IsRunning(0), Is.False, "fell 220 us after the first trigger");
            timer.TriggerAll();
            _now = 439;
            Assert.That(timer.IsRunning(0), Is.True, "a new whole time");
        }

        /// <summary>
        /// An input with nothing connected never charges: once triggered it stays 1.
        /// </summary>
        [Test]
        public void OpenInput_StaysHigh()
        {
            Ne558QuadTimer timer = Microsecond(0);
            timer.TriggerAll();
            _now = long.MaxValue - 1;
            Assert.That(timer.Outputs, Is.EqualTo(0x0F));
        }

        /// <summary>
        /// A series resistor and a factor go into the time: IBM's game port, 1.1 x (r + 2.2 K) x
        /// 0.01 uF, gives 24.2 us at 0 ohm.
        /// </summary>
        [Test]
        public void SeriesResistorAndFactor_GiveIbmsTime()
        {
            Ne558QuadTimer timer = new Ne558QuadTimer(() => _now, 1_000_000_000L, 2_200, 10_000, 1_100);
            Assert.That(timer.PulseNanoseconds(0), Is.EqualTo(24_200));
            Assert.That(timer.PulseClocks(100_000), Is.EqualTo(1_124_200));
        }

        // A timer on a 1 MHz clock with a 0.022 uF capacitor and the sheet's t = RC.
        private Ne558QuadTimer Microsecond(long seriesOhms)
        {
            return new Ne558QuadTimer(() => _now, 1_000_000L, seriesOhms, 22_000, 1_000);
        }
    }
}
