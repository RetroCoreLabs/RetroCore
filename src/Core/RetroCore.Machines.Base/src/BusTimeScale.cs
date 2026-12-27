//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Places moments along a picture of a bus, with each long quiet time folded into a strip of a
    /// fixed width: a drive looks for a file for half a second and then sends bytes 0.2 ms apart, and
    /// both must be seen in one picture.
    /// </summary>
    public sealed class BusTimeScale
    {
        // One entry for each fold: when the quiet starts and ends, and where the strip starts.
        private readonly List<ulong> _foldStarts = new List<ulong>();
        private readonly List<ulong> _foldEnds = new List<ulong>();
        private readonly List<double> _foldPlaces = new List<double>();
        private readonly ulong _start;
        private readonly double _perCycle;
        private readonly double _foldWidth;

        /// <summary>Builds a scale.</summary>
        /// <param name="start">The moment at place 0.</param>
        /// <param name="moments">Every moment something happens, in order.</param>
        /// <param name="perCycle">How wide one cycle is.</param>
        /// <param name="foldWidth">How wide a folded quiet time is.</param>
        public BusTimeScale(ulong start, IReadOnlyList<ulong> moments, double perCycle, double foldWidth)
        {
            _start = start;
            _perCycle = perCycle;
            _foldWidth = foldWidth;

            // The strip needs its words read, so only a quiet time clearly wider than it is folded. Some
            // of the quiet stays open on both sides, to see that the lines were at rest.
            double edge = foldWidth / 2;
            double shortest = foldWidth * 3;
            ulong last = start;
            double folded = 0;
            for (int i = 0; i < moments.Count; i++)
            {
                ulong moment = moments[i];
                if (moment <= last)
                {
                    continue;
                }
                if ((moment - last) * perCycle > shortest)
                {
                    ulong margin = (ulong)(edge / perCycle);
                    ulong from = last + margin;
                    ulong to = moment - margin;
                    _foldStarts.Add(from);
                    _foldEnds.Add(to);
                    _foldPlaces.Add(((from - start) * perCycle) - folded);
                    folded += ((to - from) * perCycle) - foldWidth;
                }
                last = moment;
            }
        }

        /// <summary>Gets how many quiet times are folded.</summary>
        public int FoldCount => _foldStarts.Count;

        /// <summary>Gives a fold.</summary>
        /// <param name="index">Which, from 0.</param>
        /// <param name="place">Where its strip starts.</param>
        /// <param name="cycles">How long the quiet inside the strip is.</param>
        public void Fold(int index, out double place, out ulong cycles)
        {
            place = _foldPlaces[index];
            cycles = _foldEnds[index] - _foldStarts[index];
        }

        /// <summary>Gives the moment at a place, the other way round from <see cref="PlaceOf"/>.</summary>
        /// <param name="place">The place; one below 0 gives the start.</param>
        /// <param name="folded">True when the place is inside a folded quiet time.</param>
        /// <returns>The moment.</returns>
        public ulong MomentAt(double place, out bool folded)
        {
            folded = false;
            ulong moment = _start;
            double from = 0;
            for (int i = 0; i < _foldPlaces.Count; i++)
            {
                if (place < _foldPlaces[i])
                {
                    break;
                }
                double inside = place - _foldPlaces[i];
                if (inside < _foldWidth)
                {
                    folded = true;
                    return _foldStarts[i] + (ulong)(inside / _foldWidth * (_foldEnds[i] - _foldStarts[i]));
                }
                moment = _foldEnds[i];
                from = _foldPlaces[i] + _foldWidth;
            }
            return moment + (ulong)(System.Math.Max(0, place - from) / _perCycle);
        }

        /// <summary>Places a moment.</summary>
        /// <param name="moment">The moment; one before the start gives a place below 0.</param>
        /// <returns>The place.</returns>
        public double PlaceOf(ulong moment)
        {
            if (moment < _start)
            {
                return -(double)(_start - moment) * _perCycle;
            }
            // The last fold that starts at or before the moment.
            int low = 0;
            int high = _foldStarts.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (_foldStarts[middle] <= moment)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }
            if (low == 0)
            {
                return (moment - _start) * _perCycle;
            }
            int fold = low - 1;
            if (moment < _foldEnds[fold])
            {
                return _foldPlaces[fold] + (_foldWidth * (moment - _foldStarts[fold]) / (_foldEnds[fold] - _foldStarts[fold]));
            }
            return _foldPlaces[fold] + _foldWidth + ((moment - _foldEnds[fold]) * _perCycle);
        }
    }
}
