//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.GeneralInstruments
{
    // The chip on the scheduler. Between two samples only counters move, so it sleeps until the next sample is due.
    // Whatever changes the sound calls CatchUp first, and the scheduler then hands over the clocks slept through.
    // Single clocks without a scheduler are collected until a sample is due in the same way.
    public partial class AY38910 : IWakeableDevice
    {
        private DeviceWake? _wake;

        // Clocks that have gone by and are not played yet, and how many of them fill the sample.
        private long _clocksOwed;
        private long _clocksToSample = 1;

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <inheritdoc/>
        public long ClocksUntilWork()
        {
            if (!IsEnabled) return 0;    // it can be enabled again without a wake

            long clocks = ClocksToSample() - _clocksOwed - 1;
            return clocks > 0 ? clocks : 0;
        }

        /// <summary>
        /// Moves the chip on by one clock of its own.
        /// </summary>
        public override void Tick()
        {
            if (IsEnabled && ++_clocksOwed >= _clocksToSample) Play(0);
        }

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick)
        {
            if (IsEnabled) Play(tick.Clocks);
        }

        // Plays all clocks up to now with the sound as it is.
        private void CatchUp()
        {
            _wake?.Invoke();
            if (_clocksOwed != 0) Play(0);
        }

        private void Play(long clocks)
        {
            clocks += _clocksOwed;
            _clocksOwed = 0;
            while (PlayClocks(clocks, out clocks, out float sample))
            {
                // The mixer puts in the volume, pan and mute of SoundState.
                SoundState.Mixer?.PushSample(this, sample);
            }

            _clocksToSample = ClocksToSample();
        }

        private long ClocksToSample()
        {
            long unitsPerClock = 2L * _sampleRate;
            return (_sampleUnits - _unitsDone + unitsPerClock - 1) / unitsPerClock;
        }
    }
}
