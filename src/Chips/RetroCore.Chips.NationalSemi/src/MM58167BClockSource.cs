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
    /// Where an <see cref="MM58167B"/> takes the time its counters show.
    /// </summary>
    /// <remarks>
    /// <para><b>Host</b> (the default) is the legacy behaviour: the counters show the host's wall
    /// clock, reloaded with a one-millisecond host sleep. What the guest sees then depends on the
    /// host's speed and load, so a boot can differ from one run to the next. Measured
    /// 2026-10-28: the same Sun-2 build booting SunOS 4.0.3 reached login on one run and stopped
    /// in fsck on the next.</para>
    /// <para><b>Machine</b> starts the counters at a given time and moves them only with the
    /// machine's own clocks (<see cref="MM58167B.Tick"/>), at a given number of clocks per
    /// second. Nothing comes from the host, so every run sees the same times.</para>
    /// </remarks>
    public sealed class MM58167BClockSource
    {
        /// <summary>
        /// The legacy source: the host's wall clock.
        /// </summary>
        public static readonly MM58167BClockSource Host = new MM58167BClockSource(true, default, 0);

        /// <summary>
        /// Initializes a new <see cref="MM58167BClockSource"/>.
        /// </summary>
        /// <param name="followsHost">
        /// Whether the counters show the host's wall clock.
        /// </param>
        /// <param name="start">
        /// The time the counters show at the first clock, for a machine source.
        /// </param>
        /// <param name="clocksPerSecond">
        /// Machine clocks in one second, for a machine source.
        /// </param>
        private MM58167BClockSource(bool followsHost, DateTime start, long clocksPerSecond)
        {
            FollowsHost = followsHost;
            Start = start;
            ClocksPerSecond = clocksPerSecond;
        }

        /// <summary>
        /// Whether the counters show the host's wall clock.
        /// </summary>
        public bool FollowsHost { get; }

        /// <summary>
        /// For a machine source: the time the counters show before the first clock.
        /// </summary>
        public DateTime Start { get; }

        /// <summary>
        /// For a machine source: how many <see cref="MM58167B.Tick"/> calls make one second.
        /// </summary>
        public long ClocksPerSecond { get; }

        /// <summary>
        /// A source that starts at <paramref name="start"/> and moves only with the machine.
        /// </summary>
        /// <param name="start">
        /// The time the counters show before the first clock.
        /// </param>
        /// <param name="clocksPerSecond">
        /// How many machine clocks make one second. The Sun-2 clocks the chip once per CPU
        /// instruction, so this is the instruction rate the guest should believe in.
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
            return new MM58167BClockSource(false, start, clocksPerSecond);
        }
    }
}
