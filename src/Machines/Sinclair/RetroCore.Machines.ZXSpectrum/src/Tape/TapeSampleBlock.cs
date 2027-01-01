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
    /// A recording of the tape level itself: one bit for each sample, all samples equally long.
    /// </summary>
    /// <remarks>
    /// "TZX format", revision 1.20, ID 15 "Direct Recording": "Each bit represents a state on the EAR port (i.e. one
    /// sample). MSb is played first", with 0 for low and 1 for high. After the block the tape stands at "the last level
    /// played" (section 2).
    /// </remarks>
    public sealed class TapeSampleBlock : TapeBlock
    {
        private readonly byte[] _samples;
        private readonly long _sampleCount;
        private readonly int _tStatesPerSample;
        private long _at;

        /// <summary>
        /// Makes a block of samples.
        /// </summary>
        /// <param name="samples">
        /// The samples, eight in a byte, the highest bit first.
        /// </param>
        /// <param name="usedBitsInLastByte">
        /// How many samples of the last byte are played, 1 to 8.
        /// </param>
        /// <param name="tStatesPerSample">
        /// Length of one sample, in T-states.
        /// </param>
        /// <param name="description">
        /// A short text that says what the block is.
        /// </param>
        public TapeSampleBlock(byte[] samples, int usedBitsInLastByte, int tStatesPerSample, string description)
            : base(description)
        {
            ArgumentNullException.ThrowIfNull(samples);
            _samples = samples;
            _sampleCount = samples.Length == 0 ? 0 : ((long)(samples.Length - 1) * 8) + Math.Clamp(usedBitsInLastByte, 1, 8);
            _tStatesPerSample = tStatesPerSample;
        }

        /// <summary>
        /// Gets a value indicating whether the tape can be moved to a place inside the block: true, a recording has no
        /// pilot tone of its own to start from.
        /// </summary>
        public override bool CanStartInside => true;

        /// <inheritdoc/>
        public override void Restart()
        {
            _at = 0;
        }

        /// <inheritdoc/>
        public override bool NextPulse(ref TapeSignal signal, out int duration)
        {
            if (_at >= _sampleCount)
            {
                duration = 0;
                return false;
            }

            // Samples of the same level that follow each other are given out as one pulse, so the deck is asked once
            // for each change of level and not once for each sample.
            bool level = SampleAt(_at);
            long end = _at + 1;
            long limit = Math.Min(_sampleCount, _at + (int.MaxValue / Math.Max(1, _tStatesPerSample)));
            while (end < limit && SampleAt(end) == level) end++;

            duration = (int)((end - _at) * _tStatesPerSample);
            _at = end;
            signal.Level = level;
            signal.NextLevel = level;
            return true;
        }

        private bool SampleAt(long index)
        {
            return (_samples[index >> 3] & (0x80 >> (int)(index & 7))) != 0;
        }
    }
}
