//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The words of the speed readout in the bottom row. Every number has a fixed number of places,
    /// filled with spaces on the left.
    /// </summary>
    /// <remarks>
    /// The readout stands in a row that is aligned to the right, in a font where all characters are equally wide.
    /// A text that got longer or shorter would push everything to the left of it to and fro, several
    /// times a second. So the length may change only when the machine or its speed setting changes.
    /// </remarks>
    public static class SpeedReadout
    {
        /// <summary>Places for the measured clock beyond those of the rated one: 100 times as fast still fits.</summary>
        private const int ExtraClockPlaces = 2;

        /// <summary>Places for a clock that has no rated one beside it: up to 9999.99.</summary>
        private const int ClockPlaces = 7;

        private const int PercentPlaces = 4;
        private const int FpsPlaces = 5;
        private const string NotMeasured = "\u2014";

        /// <summary>The measured clock beside the rated one, as in <c>  10.75 / 25.00 MHz (  43%)</c>.</summary>
        /// <param name="measuredHz">The clock the machine reaches, in hertz; 0 while it is not measured.</param>
        /// <param name="ratedHz">The clock of the real machine, in hertz; 0 when it is not known.</param>
        /// <returns>The text. Its length depends on <paramref name="ratedHz"/> only.</returns>
        public static string Clock(double measuredHz, double ratedHz)
        {
            // Both numbers have the unit of the rated clock, so that the unit does not change either.
            double unit = ratedHz <= 0.0 || ratedHz >= 1_000_000.0 ? 1_000_000.0 : ratedHz >= 1_000.0 ? 1_000.0 : 1.0;
            string unitName = unit == 1_000_000.0 ? " MHz" : unit == 1_000.0 ? " kHz" : " Hz";
            int decimals = unit == 1_000_000.0 ? 2 : unit == 1_000.0 ? 1 : 0;

            if (ratedHz <= 0.0) return Number(measuredHz / unit, decimals, ClockPlaces, measuredHz > 0.0) + unitName;

            string rated = (ratedHz / unit).ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            return Number(measuredHz / unit, decimals, rated.Length + ExtraClockPlaces, measuredHz > 0.0) + " / " + rated + unitName
                + " (" + Number(measuredHz / ratedHz * 100.0, 0, PercentPlaces, measuredHz > 0.0) + "%)";
        }

        /// <summary>The reading of a machine that runs as fast as the host can.</summary>
        /// <param name="hasReading">Whether there is a reading.</param>
        /// <param name="instructionsPerSecond">Instructions per second while the CPU is busy.</param>
        /// <param name="busyShare">Share of the time the CPU is busy, 0 to 1.</param>
        /// <returns>The text, always of the same length.</returns>
        public static string HostSpeed(bool hasReading, double instructionsPerSecond, double busyShare)
        {
            return Number(instructionsPerSecond / 1_000_000.0, 1, 6, hasReading) + " MIPS when busy, "
                + Number(busyShare * 100.0, 0, 3, hasReading) + " % busy";
        }

        /// <summary>The pictures per second.</summary>
        /// <param name="fps">Pictures per second.</param>
        /// <returns>The text, always of the same length.</returns>
        public static string Fps(double fps) => Number(fps, 1, FpsPlaces, true) + " fps";

        /// <summary>
        /// A number, right-aligned in its places. One too large for them loses its decimals first.
        /// </summary>
        private static string Number(double value, int decimals, int places, bool known)
        {
            if (!known) return NotMeasured.PadLeft(places);
            string text = string.Empty;
            for (int d = decimals; d >= 0; d--)
            {
                text = Math.Max(0.0, value).ToString("F" + d.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                if (text.Length <= places) break;
            }

            return text.PadLeft(places);
        }
    }
}
