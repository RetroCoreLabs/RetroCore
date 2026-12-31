//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.Motorola.MFP.MC68901
{
    // The timers' clocks on which no timer runs out only count, and are taken in one call. The CPU can
    // read the counters, and a write to a timer's registers starts the count anew, so both wake the chip first.
    public partial class MC68901MFP : IWakeableDevice
    {
        private DeviceWake? _wake;

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// The clocks before the next one on which a timer runs out.
        /// </summary>
        /// <returns>
        /// The clocks to skip, or <see cref="IWakeableDevice.NoWorkUntilWoken"/> when no timer runs on
        /// this clock.
        /// </returns>
        public long ClocksUntilWork()
        {
            long clocks = SeparateTimerClock ? long.MaxValue : regs.ClocksUntilTimeout();
            return clocks == long.MaxValue ? IWakeableDevice.NoWorkUntilWoken : clocks - 1;
        }

        /// <summary>
        /// Runs the timers for all clocks the scheduler's call stands for.
        /// </summary>
        /// <param name="tick">
        /// The scheduler tick; its clock count is how many of the chip's clocks have passed.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            if (SeparateTimerClock) return;
            long left = tick.Clocks;
            while (left > 0)
            {
                // The clock on which a timer runs out is taken by Tick, which also keeps the order of
                // timers that run out together.
                long idle = Math.Min(regs.ClocksUntilTimeout(), left) - 1;
                if (idle > 0) regs.SkipClocks(idle);
                Tick();
                left -= idle + 1;
            }
        }
    }
}
