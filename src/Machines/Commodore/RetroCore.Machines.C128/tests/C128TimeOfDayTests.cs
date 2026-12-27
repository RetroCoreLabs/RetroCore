//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// The time-of-day clocks of the two CIAs keep the machine's time: one second on the clock
    /// for one second of the machine.
    /// </summary>
    /// <remarks>
    /// A CIA counts the pulses on its TOD pin, which the board feeds with the mains frequency
    /// (50 Hz on this PAL machine); CRA bit 7 says that five of them make a tenth of a second
    /// (MOS 6526 data sheet, control register A, TODIN). Until 2026-12-27 the C128 gave its
    /// CIAs no pin rate, and the chip then counts a tenth for every 100 000 of its clocks:
    /// with the 985 248 clocks a second of the PAL machine that clock lost 1.5 seconds in
    /// every 100. GEOS takes its time from CIA 1 (GEOS source, kernal/time/time1.s).
    /// </remarks>
    [TestFixture]
    public sealed class C128TimeOfDayTests
    {
        // Ticks of the device scheduler per emulated second (the PAL system clock).
        private const long TicksPerSecond = 985248;

        /// <summary>
        /// Sets the clock of a CIA to 1:00:00.0 with 50 Hz selected, runs 120 emulated
        /// seconds and reads 1:02:00.0 (one tenth either way allowed for where in a tenth
        /// the start fell).
        /// </summary>
        /// <param name="second">False for CIA 1, true for CIA 2.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void TimeOfDay_50HzSelected_KeepsTheMachinesTime(bool second)
        {
            // At the BASIC prompt the I/O area is in view (bank 15), so the registers are
            // read and written through the bus, as a program does.
            using C128Machine c128 = C128TestSupport.BuildBootMachine();

            // Without the speed limiter: the test measures the machine's own time, and with
            // the limiter 120 emulated seconds take 120 real ones.
            c128.Cpu.TurboMode = true;
            c128.Run(2_000_000);
            uint at = second ? 0xDD00u : 0xDC00u;

            // CRA bit 7 set = 50 Hz on the pin; CRB bit 7 clear = the writes set the clock, not
            // the alarm. Hours first (stops the clock), tenths last (starts it): data sheet.
            c128.Poke(at + 14, (byte)(c128.Peek(at + 14) | 0x80));
            c128.Poke(at + 15, (byte)(c128.Peek(at + 15) & 0x7F));
            c128.Poke(at + 11, 0x01);
            c128.Poke(at + 10, 0x00);
            c128.Poke(at + 9, 0x00);
            c128.Poke(at + 8, 0x00);
            Assert.That(c128.Peek(at + 14) & 0x80, Is.EqualTo(0x80), "CRA bit 7 took the write");

            Assert.That(c128.DeviceScheduler, Is.Not.Null);
            long target = c128.DeviceScheduler!.CurrentTick + 120 * TicksPerSecond;
            while (c128.DeviceScheduler.CurrentTick < target)
            {
                c128.Run(2000);
            }

            Assert.That(c128.Peek(at + 14) & 0x80, Is.EqualTo(0x80), "CRA bit 7 is still set after the run");

            // Hours first (holds the four registers still), tenths last (lets them go): data sheet.
            byte hours = c128.Peek(at + 11);
            byte minutes = c128.Peek(at + 10);
            byte seconds = c128.Peek(at + 9);
            byte tenthsRead = c128.Peek(at + 8);
            int tenths = Bcd(minutes) * 600 + Bcd(seconds) * 10 + Bcd(tenthsRead);
            string shown = hours.ToString("X2") + ":" + minutes.ToString("X2") + ":" + seconds.ToString("X2") + "." + tenthsRead.ToString("X");
            Assert.That(hours & 0x1F, Is.EqualTo(0x01), "the hour is still 1. Clock: " + shown);
            Assert.That(tenths, Is.InRange(1199, 1201), "after 120 emulated seconds the clock shows " + shown + " where 01:02:00.0 is right");
        }

        // The number a BCD byte holds.
        private static int Bcd(byte value)
        {
            return (value >> 4) * 10 + (value & 0x0F);
        }
    }
}
