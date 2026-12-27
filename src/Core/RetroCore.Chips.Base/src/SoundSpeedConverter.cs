//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Base
{
    /// <summary>
    /// Turns the samples of one sound chip into more or fewer samples, for a machine that does not run
    /// at its rated speed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A chip makes a fixed number of samples for each second of its machine's time. At 200 % that is
    /// twice what the sound device takes, at 50 % half. This class makes the number fit again. The
    /// pitch moves with the speed, as it does on a real machine with another clock.
    /// </para>
    /// <para>
    /// The wave between two samples is taken as a straight line, and each sample that comes out is the
    /// average of the piece of that wave it stands for. So nothing is left out at a high speed, and
    /// there are no steps at a low one.
    /// </para>
    /// </remarks>
    internal sealed class SoundSpeedConverter
    {
        private readonly StereoSampleSink _sink;

        // The sample taken in last: the start of the line to the next one.
        private float _lastLeft;
        private float _lastRight;

        // The sample being made: how much of its piece of the wave is still to come, in samples taken
        // in, the length of the whole piece, and the sum so far.
        private double _missing;
        private double _length;
        private double _sumLeft;
        private double _sumRight;

        /// <summary>
        /// Creates a converter.
        /// </summary>
        /// <param name="sink">
        /// Gets each sample that is made.
        /// </param>
        public SoundSpeedConverter(StereoSampleSink sink)
        {
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        }

        /// <summary>
        /// Takes one sample of the chip in and hands out the samples that are complete.
        /// </summary>
        /// <param name="left">
        /// The left side.
        /// </param>
        /// <param name="right">
        /// The right side.
        /// </param>
        /// <param name="speed">
        /// How many samples go into one that comes out: 2.0 at 200 %. Used from the next sample made.
        /// </param>
        public void Take(float left, float right, double speed)
        {
            if (_length <= 0.0)
            {
                _length = speed;
                _missing = speed;
            }

            double from = 0.0;
            while (from + _missing <= 1.0)
            {
                Add(left, right, from, _missing);
                from += _missing;
                _sink((float)(_sumLeft / _length), (float)(_sumRight / _length));
                _length = speed;
                _missing = speed;
                _sumLeft = 0.0;
                _sumRight = 0.0;
            }

            Add(left, right, from, 1.0 - from);
            _missing -= 1.0 - from;
            _lastLeft = left;
            _lastRight = right;
        }

        /// <summary>
        /// Notes a sample that went out unchanged, so the next one converted joins on to it.
        /// </summary>
        /// <param name="left">
        /// The left side.
        /// </param>
        /// <param name="right">
        /// The right side.
        /// </param>
        public void Skip(float left, float right)
        {
            _lastLeft = left;
            _lastRight = right;
            _length = 0.0;
            _sumLeft = 0.0;
            _sumRight = 0.0;
        }

        /// <summary>
        /// Adds a piece of the line from the last sample to the new one to the sample being made.
        /// </summary>
        /// <param name="left">
        /// The new sample's left side.
        /// </param>
        /// <param name="right">
        /// The new sample's right side.
        /// </param>
        /// <param name="from">
        /// Where the piece starts, 0 at the last sample and 1 at the new one.
        /// </param>
        /// <param name="length">
        /// How long the piece is.
        /// </param>
        private void Add(float left, float right, double from, double length)
        {
            // The average of a straight line is its value in the middle.
            double middle = from + (length * 0.5);
            _sumLeft += (_lastLeft + ((left - _lastLeft) * middle)) * length;
            _sumRight += (_lastRight + ((right - _lastRight) * middle)) * length;
        }
    }
}
