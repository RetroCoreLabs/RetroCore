//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.GeneralInstruments.YM2149
{
    // The chip on the scheduler. Between two samples only counters move, so it sleeps until the next sample is due.
    // Whatever changes the sound calls _wake first, and the scheduler then hands over the clocks slept through.
    public sealed partial class YM2149 : IWakeableDevice
    {
        private DeviceWake? _wake;

        // Master clocks that do not fill a step yet.
        private long _clocks;

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <inheritdoc/>
        public long ClocksUntilWork()
        {
            if (!IsEnabled) return 0;    // it can be enabled again without a wake

            long unitsPerStep = (long)ClocksPerStep * _sampleRate;
            long steps = (_clockHz - _sampleUnits + unitsPerStep - 1) / unitsPerStep;
            long clocks = (steps * ClocksPerStep) - _clocks - 1;
            return clocks > 0 ? clocks : 0;
        }

        /// <summary>
        /// Moves the chip on by one master clock.
        /// </summary>
        public override void Tick() => Run(1);

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick) => Run(tick.Clocks);

        private void Run(long clocks)
        {
            if (!IsEnabled) return;

            _clocks += clocks;
            while (_clocks >= ClocksPerStep)
            {
                _clocks -= ClocksPerStep;
                Step();
                while (TakeSample(out float sample))
                {
                    // The mixer puts in the volume, pan and mute of SoundState.
                    ISoundMixer? mixer = SoundState.Mixer;
                    if (mixer != null) mixer.PushSample(this, sample);
                }
            }
        }
    }
}
