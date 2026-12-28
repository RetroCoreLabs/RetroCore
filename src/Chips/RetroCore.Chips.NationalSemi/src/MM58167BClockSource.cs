//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.NationalSemi
{
    /// <summary>
    /// The time an <see cref="MM58167B"/> starts at and how fast its clock runs.
    /// </summary>
    /// <remarks>
    /// The counters move only with the chip's own clocks (<see cref="MM58167B.Tick"/>). Nothing
    /// comes from the host after the start, so every run of a machine that is given the same start
    /// sees the same times.
    /// </remarks>
    public sealed class MM58167BClockSource
    {
        /// <summary>
        /// Initializes a new <see cref="MM58167BClockSource"/>.
        /// </summary>
        /// <param name="start">
        /// The time the counters show before the first clock.
        /// </param>
        /// <param name="clocksPerSecond">
        /// The chip's clocks in one second.
        /// </param>
        private MM58167BClockSource(DateTime start, long clocksPerSecond)
        {
            Start = start;
            ClocksPerSecond = clocksPerSecond;
        }

        /// <summary>
        /// The time the counters show before the first clock.
        /// </summary>
        public DateTime Start { get; }

        /// <summary>
        /// How many <see cref="MM58167B.Tick"/> calls make one second.
        /// </summary>
        public long ClocksPerSecond { get; }

        /// <summary>
        /// A source that starts at <paramref name="start"/> and moves only with the machine.
        /// </summary>
        /// <param name="start">
        /// The time the counters show before the first clock.
        /// </param>
        /// <param name="clocksPerSecond">
        /// How many clocks make one second: <see cref="MM58167B.CrystalHz"/> for a machine that
        /// clocks the chip at its crystal's rate.
        /// </param>
        /// <returns>
        /// The source.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="clocksPerSecond"/> is not positive.
        /// </exception>
        public static MM58167BClockSource Machine(DateTime start, long clocksPerSecond)
        {
            if (clocksPerSecond <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(clocksPerSecond), clocksPerSecond, "must be positive");
            }
            return new MM58167BClockSource(start, clocksPerSecond);
        }
    }
}
