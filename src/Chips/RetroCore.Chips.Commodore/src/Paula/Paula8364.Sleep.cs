//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.Commodore.Paula
{
    // The clocks on which Paula only counts are not called one by one. Everything that reads or uses a
    // count (the time of a sound change, the serial shift register, a cell of the disk) wakes the chip
    // first.
    public sealed partial class Paula8364 : IWakeableDevice
    {
        private DeviceWake? _wake;

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// The colour clocks before the next one on which a sound channel, the disk or the serial
        /// transmitter does something.
        /// </summary>
        /// <returns>
        /// The clocks to skip; at most those to the end of a cell time while a disk transfer runs.
        /// </returns>
        public long ClocksUntilWork()
        {
            long clocks = _soundDue - _soundClock - 1;
            if (_diskTransfer != DiskTransfer.Off) clocks = Math.Min(clocks, (2 * ClocksInCell) - _diskClocksWithoutCell - 1);
            if (_serialWaiting) clocks = Math.Min(clocks, _serialClocksLeft - 1);
            return Math.Max(clocks, 0);
        }

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick)
        {
            long left = tick.Clocks;
            while (left > 1)
            {
                // At least one clock is left for Tick, so work that is due is never skipped.
                long idle = Math.Min(ClocksUntilWork(), left - 1);
                _soundClock += idle;
                if (_diskTransfer != DiskTransfer.Off) _diskClocksWithoutCell += (int)idle;
                _serialClocksLeft = Math.Max(_serialClocksLeft - idle, 0);
                Tick();
                left -= idle + 1;
            }
            if (left == 1) Tick();
        }
    }
}
