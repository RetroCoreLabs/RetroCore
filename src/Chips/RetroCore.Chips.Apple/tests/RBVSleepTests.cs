//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.Apple.Video;
using RetroCore.Testing;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// The RBV sleeps between the two ends of the vertical blanking and does the same as one that is
    /// clocked on every clock.
    /// </summary>
    [TestFixture]
    public sealed class RBVSleepTests
    {
        // The Mac IIci's scheduler clock: 25 MHz at four clocks an instruction.
        private const double SchedulerHz = 6_250_000.0;
        private const uint Base = 0x50F24000;
        private const uint Length = 0x4000;
        private const uint SlotStatus = Base + 0x2002;

        /// <summary>
        /// Five pictures with the acknowledge, the mask and a reset at random moments: the slot status, the
        /// interrupt line and the picture signal are the same on every tick.
        /// </summary>
        [Test]
        public void Sleeping_ShowsTheSameAsEveryClock()
        {
            RBV sleeper = new RBV(Base, Length);
            RBV awake = new RBV(Base, Length);
            bool sleeperIrq = false;
            bool awakeIrq = false;
            int sleeperPictures = 0;
            int awakePictures = 0;
            sleeper.OnInterruptChanged += asserted => sleeperIrq = asserted;
            awake.OnInterruptChanged += asserted => awakeIrq = asserted;
            sleeper.OnVsync += active => sleeperPictures += active ? 1 : 0;
            awake.OnVsync += active => awakePictures += active ? 1 : 0;
            SleepCheck check = new SleepCheck(SchedulerHz, RBV.SchedulerTickHz, sleeper, awake);
            Random random = new Random(1);
            int nextAccess = 1000;

            for (int tick = 0; tick < 600_000; tick++)
            {
                check.Tick();
                Assert.That(sleeper.SlotIRQStatus, Is.EqualTo(awake.SlotIRQStatus), $"slot status at tick {tick}");
                Assert.That(sleeperIrq, Is.EqualTo(awakeIrq), $"interrupt at tick {tick}");
                Assert.That(sleeperPictures, Is.EqualTo(awakePictures), $"pictures at tick {tick}");
                if (tick != nextAccess) continue;
                nextAccess += random.Next(1, 20_000);

                if (tick > 250_000 && tick < 270_000)
                {
                    sleeper.Reset();
                    awake.Reset();
                }
                Write(sleeper, awake, Base + 0x2013, 0x82);     // any slot
                Write(sleeper, awake, Base + 0x2012, 0xC0);     // the blanking's slot
                if (random.Next(2) == 0) Write(sleeper, awake, SlotStatus, 0x40);
            }

            Assert.That(awakePictures, Is.GreaterThanOrEqualTo(4));
            Assert.That(check.SleeperCalls, Is.LessThan(100), $"calls for {check.Clocks} clocks");
        }

        /// <summary>Writes a register of both chips.</summary>
        /// <param name="sleeper">One.</param>
        /// <param name="awake">The other.</param>
        /// <param name="address">The register.</param>
        /// <param name="value">The byte.</param>
        private static void Write(RBV sleeper, RBV awake, uint address, byte value)
        {
            sleeper.WriteByte(address, value);
            awake.WriteByte(address, value);
        }
    }
}
