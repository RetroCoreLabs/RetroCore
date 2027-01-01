//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// A finished picture as colour numbers, asked by sprite X and raster line.
    /// </summary>
    internal sealed class Vic2Picture
    {
        private readonly byte[] _colours;
        private readonly int _width;
        private readonly int _firstLine;
        private readonly int _xValues;

        // The row begins 8 dots before X 0, in the last clock of the X count before ([B] 3.6.3).
        private const int DotsBeforeZero = 8;

        /// <summary>
        /// Wraps the dots.
        /// </summary>
        /// <param name="colours">
        /// Colour numbers, row by row.
        /// </param>
        /// <param name="width">
        /// Dots in a row.
        /// </param>
        /// <param name="firstLine">
        /// Raster line of the first row.
        /// </param>
        /// <param name="xValues">
        /// Number of X positions that exist: 504 or 512.
        /// </param>
        internal Vic2Picture(byte[] colours, int width, int firstLine, int xValues)
        {
            _colours = colours;
            _width = width;
            _firstLine = firstLine;
            _xValues = xValues;
        }

        /// <summary>
        /// The first X shown, counted down from 0.
        /// </summary>
        internal int Left => -DotsBeforeZero;

        /// <summary>
        /// The X after the last one shown.
        /// </summary>
        internal int Right => _width - DotsBeforeZero;

        /// <summary>
        /// The colour at a dot.
        /// </summary>
        /// <param name="x">
        /// X on the scale of the sprite positions; the dots before 0 are negative.
        /// </param>
        /// <param name="line">
        /// The raster line.
        /// </param>
        /// <returns>
        /// The colour number.
        /// </returns>
        internal int At(int x, int line)
        {
            int column = x >= Right ? x - _xValues + DotsBeforeZero : x + DotsBeforeZero;
            return _colours[((line - _firstLine) * _width) + column];
        }

        /// <summary>
        /// Compares a run of dots with one colour.
        /// </summary>
        /// <param name="line">
        /// The raster line.
        /// </param>
        /// <param name="from">
        /// First X.
        /// </param>
        /// <param name="to">
        /// X after the last.
        /// </param>
        /// <param name="colour">
        /// The colour expected.
        /// </param>
        /// <returns>
        /// An empty text, or the first dot that differs.
        /// </returns>
        internal string Differs(int line, int from, int to, int colour)
        {
            for (int x = from; x < to; x++)
            {
                if (At(x, line) != colour)
                {
                    return "line " + line + " X " + x + ": colour " + At(x, line) + ", expected " + colour + "; ";
                }
            }
            return string.Empty;
        }
    }
}
