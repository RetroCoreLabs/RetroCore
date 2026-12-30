//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Base
{
    /// <summary>
    /// Takes the step out of one chip's sound where its samples run out, and where they come back.
    /// </summary>
    /// <remarks>
    /// Without it the sound drops from its level to zero between two samples, and that is heard as a
    /// click. The step is not left out but spread: what is left of it is added to the samples that
    /// follow, a little less each time.
    /// </remarks>
    internal sealed class SoundGapFade
    {
        /// <summary>How many samples a step is spread over: 3 milliseconds at 44,100 Hz.</summary>
        internal const int Length = 128;

        private float _lastLeft;
        private float _lastRight;
        private float _stepLeft;
        private float _stepRight;
        private int _toGo;
        private bool _empty;

        /// <summary>
        /// Gets a value indicating whether the chip had no sample the last time.
        /// </summary>
        public bool IsEmpty => _empty;

        /// <summary>
        /// Takes the next sample of the chip and smooths it.
        /// </summary>
        /// <param name="hadSample">
        /// Whether the chip had a sample; without one <paramref name="left"/> and
        /// <paramref name="right"/> are zero.
        /// </param>
        /// <param name="left">
        /// The left side.
        /// </param>
        /// <param name="right">
        /// The right side.
        /// </param>
        public void Process(bool hadSample, ref float left, ref float right)
        {
            if (hadSample == _empty)
            {
                _empty = !hadSample;
                _stepLeft = _lastLeft - left;
                _stepRight = _lastRight - right;
                _toGo = Length;
            }

            if (_toGo > 0)
            {
                _toGo--;
                float part = _toGo / (float)Length;
                left += _stepLeft * part;
                right += _stepRight * part;
            }

            _lastLeft = left;
            _lastRight = right;
        }
    }
}
