//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base.Scheduler;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// The ICM7170's 1/100-second interrupt fires 100 times a second of machine time on every
    /// Sun-3 variant, whatever its CPU clock.
    /// </summary>
    /// <remarks>
    /// The chip's hundredth-of-a-second period was the constant 166_700 scheduler ticks, right
    /// only for the 16.67 MHz variants; the variants then set to 25 MHz got 150 Hz, so the kernel's
    /// clock, and the keyboard repeat timer that runs off it, went 1.5 times fast.
    /// </remarks>
    [TestFixture]
    public class Sun3RtcRateTests
    {
        /// <summary>Intersil RTC OBIO base on Sun-3 (matches Sun3Machine wiring).</summary>
        private const uint RtcOBio = 0x0006_0000u;

        [TestCase("60")]
        [TestCase("160")]
        [TestCase("260")]
        public void HundredthSecondInterrupt_FiresOneHundredTimesAMachineSecond(string variant)
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create(variant);
            machine.Reset();

            int raised = 0;
            machine.Rtc.OnInterrupt += asserted =>
            {
                if (asserted) raised++;
            };

            // Interrupt mask = 1/100 s (bit 1); command = interrupts enabled, running, 24 h.
            machine.Rtc.Write(RtcOBio + 0x10, 0x02);
            machine.Rtc.Write(RtcOBio + 0x11, 0x10 | 0x08 | 0x04);

            DeviceScheduler scheduler = machine.DeviceScheduler!;
            long ticksPerSecond = machine.Config.CpuClockHz;
            for (long i = 0; i < ticksPerSecond; i++)
            {
                scheduler.ProcessTick();
                // Reading the interrupt register acknowledges it, as the kernel's handler does.
                if (machine.Rtc.InterruptPending) machine.Rtc.ReadByte(RtcOBio + 0x10);
            }

            Assert.That(raised, Is.InRange(99, 100));
        }
    }
}
