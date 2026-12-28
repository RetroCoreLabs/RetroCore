//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Locks in the Phase 5 MSM58321 RTC: a cold-booted Commodore LCD must render the picker clock
    /// from the REAL wall clock — the live weekday / AM-PM / month / day / year, NOT the frozen
    /// uninitialised default "12:59:59 AM SUNDAY / DECEMBER 31,2083" that showed before the RTC was
    /// emulated.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdClockTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        [Test]
        public void ColdBoot_PickerClockShowsTheInjectedDateAndTime()
        {
            // A FIXED start time for the RTC, so every run sees the same times: Friday 14 March 2025,
            // 15:09:26 = 03:09:26 PM. From there the clock moves with the machine's time.
            DateTime start = new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local);

            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => start);
            machine.Run(30_000_000);
            DateTime when = start.AddTicks(machine.DeviceScheduler!.CurrentTime.Nanoseconds / 100);

            string row0 = DecodeRow(machine, 0);
            string row1 = DecodeRow(machine, 1);

            // Row 0: "03:09:26 PM FRIDAY ..." — weekday, AM/PM and the 12-hour HH:MM the RTC fed it.
            string weekday = when.DayOfWeek.ToString().ToUpperInvariant();   // FRIDAY
            string ampm = when.Hour < 12 ? "AM" : "PM";                      // PM
            Assert.That(row0, Does.Contain(weekday), $"Row 0 should show the weekday.\nrow0=\"{row0}\"");
            Assert.That(row0, Does.Contain(ampm), $"Row 0 should show AM/PM.\nrow0=\"{row0}\"");
            // The picker draws the clock now and then, so the time on the screen may be up to two
            // seconds old. It is never ahead of the machine.
            bool read = DateTime.TryParseExact(row0.TrimStart().Substring(0, 8), "hh:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime shown);
            Assert.That(read, Is.True, $"Row 0 should start with the time.\nrow0=\"{row0}\"");
            double age = (when.TimeOfDay - shown.TimeOfDay).TotalSeconds % (12 * 3600);
            Assert.That(age, Is.InRange(0.0, 2.0), $"Row 0 should show the machine's time {when:HH:mm:ss}.\nrow0=\"{row0}\"");

            // Row 1: "MARCH 14,2025" — check components, robust to the separator glyph.
            string month = when.ToString("MMMM", CultureInfo.InvariantCulture).ToUpperInvariant(); // MARCH
            string monthDay = month + " " + when.Day.ToString("D2", CultureInfo.InvariantCulture);  // "MARCH 14"
            Assert.That(row1, Does.Contain(monthDay), $"Row 1 should show month + day \"{monthDay}\".\nrow1=\"{row1}\"");
            Assert.That(row1, Does.Contain("2025"), $"Row 1 should show the year.\nrow1=\"{row1}\"");

            // And it must NOT be the frozen pre-RTC default.
            Assert.That(row1, Does.Not.Contain("2083"), "The clock must not show the frozen 2083 default.");
        }

        // Decode one visible text row to a printable string using the LCD's live scan base.
        private static string DecodeRow(CommodoreLcdMachine machine, int row)
        {
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int c = 0; c < 80; c++)
            {
                byte code = (byte)(ram[(scanBase + row * 128 + c) & (ram.Length - 1)] & 0x7F);
                char ch = (code >= 0x01 && code <= 0x1A) ? (char)('A' + code - 1)
                        : (code >= 0x20 && code < 0x7F) ? (char)code : ' ';
                sb.Append(ch);
            }
            return sb.ToString();
        }
    }
}
