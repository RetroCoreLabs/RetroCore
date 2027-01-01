//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// A recording kept as the lengths of its pulses, counted in samples of a sample rate: the content of a CSW file.
    /// </summary>
    /// <remarks>
    /// "CSW - Compressed Square Wave", format 2.00 of 1 August 2003: the data "is a sequence of pulse lengths" in
    /// samples, and the level changes with each pulse. Inside a TZX file (ID 18) the tape stands at "the last level
    /// played" after the block ("TZX format", revision 1.20, section 2).
    /// <para><b>Time</b></para>
    /// A sample is seldom a whole number of T-states (at 44100 Hz it is 79.365). Each pulse ends at the T-state nearest
    /// to the end of its last sample counted from the start of the block, so the rounding of one pulse is not carried
    /// into the next and the block is as long as the recording.
    /// </remarks>
    public sealed class TapeRunLengthBlock : TapeBlock
    {
        private readonly uint[] _pulses;
        private readonly int _sampleRate;
        private readonly TapeStartLevel _startLevel;
        private int _at;
        private long _samplesDone;
        private long _tStatesDone;
        private long _pending;

        /// <summary>
        /// Makes a block of pulses counted in samples.
        /// </summary>
        /// <param name="pulses">
        /// The length of each pulse, in samples.
        /// </param>
        /// <param name="sampleRate">
        /// Samples in a second.
        /// </param>
        /// <param name="startLevel">
        /// The level of the first pulse.
        /// </param>
        /// <param name="description">
        /// A short text that says what the block is.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="sampleRate"/> is 0 or less.
        /// </exception>
        public TapeRunLengthBlock(uint[] pulses, int sampleRate, TapeStartLevel startLevel, string description)
            : base(description)
        {
            ArgumentNullException.ThrowIfNull(pulses);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
            _pulses = pulses;
            _sampleRate = sampleRate;
            _startLevel = startLevel;
        }

        /// <summary>
        /// Gets the number of pulses in the block.
        /// </summary>
        public int PulseCount => _pulses.Length;

        /// <summary>
        /// Gets a value indicating whether the tape can be moved to a place inside the block: true, a recording has no
        /// pilot tone of its own to start from.
        /// </summary>
        public override bool CanStartInside => true;

        /// <inheritdoc/>
        public override void Restart()
        {
            _at = 0;
            _samplesDone = 0;
            _tStatesDone = 0;
            _pending = 0;
        }

        /// <inheritdoc/>
        public override bool NextPulse(ref TapeSignal signal, out int duration)
        {
            if (_pending > 0)
            {
                // The rest of a pulse too long for one number: the level stays.
                duration = (int)Math.Min(_pending, int.MaxValue);
                _pending -= duration;
                return true;
            }
            if (_at >= _pulses.Length)
            {
                duration = 0;
                return false;
            }

            if (_at == 0)
            {
                if (_startLevel != TapeStartLevel.Current) signal.NextLevel = _startLevel == TapeStartLevel.High;
                signal.Level = signal.NextLevel;
            }
            else
            {
                signal.Level = !signal.Level;
            }
            // The level after the block is the last one played; a plain pulse after it is played at that level.
            signal.NextLevel = signal.Level;

            _samplesDone += _pulses[_at++];
            long endTState = ((_samplesDone * TapeTiming.TStatesPerSecond) + (_sampleRate / 2)) / _sampleRate;
            long length = endTState - _tStatesDone;
            _tStatesDone = endTState;
            if (length > int.MaxValue)
            {
                _pending = length - int.MaxValue;
                length = int.MaxValue;
            }
            duration = (int)length;
            return true;
        }
    }
}
