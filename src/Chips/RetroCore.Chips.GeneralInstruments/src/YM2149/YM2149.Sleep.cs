//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.GeneralInstruments.YM2149
{
    // The PSG's clocks are taken in one call for each output sample (45 of them on an Atari ST at 44.1 kHz).
    // Its only output is that sample, and the CPU cannot read a generator, so the clocks between two samples
    // are seen by nobody. A register write changes what the clocks after it do, so it wakes the chip first.
    public partial class YM2149 : IWakeableDevice
    {
        private DeviceWake? _wake;

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// The clocks before the one that completes an output sample.
        /// </summary>
        /// <returns>
        /// The clocks to skip, 0 when the next clock completes a sample.
        /// </returns>
        public long ClocksUntilWork() => Math.Max(0L, (long)Math.Ceiling(_tickSamplePeriod - _tickSampleAccum) - 1);

        /// <summary>
        /// Runs the chip for all clocks the scheduler's call stands for.
        /// </summary>
        /// <param name="tick">
        /// The scheduler tick; its clock count is how many of the chip's clocks have passed.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            for (long i = tick.Clocks; i > 0; i--)
            {
                Tick();
            }
        }
    }
}
