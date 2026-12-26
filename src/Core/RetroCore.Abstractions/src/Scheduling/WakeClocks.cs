//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Scheduling
{
    /// <summary>
    /// Works out how long a sleeping device (<see cref="IWakeableDevice"/>) may sleep when its
    /// next work is due at a known machine time.
    /// </summary>
    public static class WakeClocks
    {
        /// <summary>
        /// Clocks to skip so the device is clocked again at least one clock before a due time.
        /// </summary>
        /// <remarks>
        /// The device is awake when the due time comes, so its work is done in its own place in
        /// the scheduler's list on that tick, exactly as for a device that never sleeps. (A wake
        /// that arrives from another device on the due tick would otherwise do the work early.)
        /// </remarks>
        /// <param name="nowNanoseconds">Machine time of the clock just done.</param>
        /// <param name="dueNanoseconds">Machine time of the next work; <see cref="long.MaxValue"/> when there is none.</param>
        /// <param name="clockHz">The device's clock, from <see cref="IWakeableDevice.AttachWake"/>.</param>
        /// <returns>The answer for <see cref="IWakeableDevice.ClocksUntilWork"/>.</returns>
        public static long Until(long nowNanoseconds, long dueNanoseconds, double clockHz)
        {
            if (dueNanoseconds == long.MaxValue) return IWakeableDevice.NoWorkUntilWoken;
            if (dueNanoseconds <= nowNanoseconds) return 0;

            // One nanosecond off for the rounding of machine time, two clocks off so the call
            // that ends the sleep comes before the due time and never on it.
            double clocks = ((double)(dueNanoseconds - nowNanoseconds - 1) * clockHz / 1_000_000_000.0) - 2.0;
            if (clocks < 1.0) return 0;
            return clocks >= 1e15 ? (long)1e15 : (long)clocks;
        }

        /// <summary>
        /// The next look of a device that looks for events from a host thread at regular times:
        /// the next whole multiple of its period. Devices with the same period then look at the
        /// same machine time, so a machine with many of them and nothing to do wakes once a
        /// period and not once for each.
        /// </summary>
        /// <param name="nowNanoseconds">Machine time of the clock just done.</param>
        /// <param name="periodNanoseconds">The period, more than 0.</param>
        /// <returns>The time of the next look: after now, by one period at most.</returns>
        public static long NextLook(long nowNanoseconds, long periodNanoseconds)
        {
            return ((nowNanoseconds / periodNanoseconds) + 1) * periodNanoseconds;
        }
    }
}
