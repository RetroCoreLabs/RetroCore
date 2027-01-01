//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The border: the main flip-flop, which covers everything with the border colour, and the vertical one, which keeps the
    /// main one from being cleared and shuts the graphics off ([B] 3.9).
    /// </summary>
    internal sealed class Vic2BorderUnit
    {
        private int _line;
        private bool _rows25;
        private bool _columns40;
        private bool _displayEnabled;
        private bool _atTop;
        private bool _atBottom;
        private bool _bottomSeen;

        private const int Top24Rows = 55;
        private const int Top25Rows = 51;
        private const int Bottom24Rows = 247;
        private const int Bottom25Rows = 251;

        /// <summary>
        /// The main flip-flop: the border is shown.
        /// </summary>
        internal bool Main { get; private set; }

        /// <summary>
        /// The vertical flip-flop: the main one stays set and the graphics give background only.
        /// </summary>
        internal bool Vertical { get; private set; }

        /// <summary>
        /// Closes the border.
        /// </summary>
        internal void Reset()
        {
            _line = 0;
            _bottomSeen = false;
            Main = true;
            Vertical = true;
            FindEdges();
        }

        /// <summary>
        /// The program writes $D011.
        /// </summary>
        /// <param name="rows25">
        /// RSEL.
        /// </param>
        /// <param name="displayEnabled">
        /// DEN.
        /// </param>
        internal void SetRows(bool rows25, bool displayEnabled)
        {
            _rows25 = rows25;
            _displayEnabled = displayEnabled;
            FindEdges();
        }

        /// <summary>
        /// The program writes $D016.
        /// </summary>
        /// <param name="columns40">
        /// CSEL.
        /// </param>
        internal void SetColumns(bool columns40)
        {
            _columns40 = columns40;
        }

        /// <summary>
        /// A new line has begun.
        /// </summary>
        /// <param name="line">
        /// The line number.
        /// </param>
        internal void SetLine(int line)
        {
            _line = line;
            FindEdges();
        }

        /// <summary>
        /// The start of a line: a bottom line met in the line before closes the vertical flip-flop. That it is the start of
        /// the line and not its left comparison is [no document].
        /// </summary>
        internal void StartLine()
        {
            Vertical |= _bottomSeen;
            _bottomSeen = false;
        }

        /// <summary>
        /// The comparison of the lines, made in every clock.
        /// </summary>
        /// <remarks>
        /// [B] 3.9 rules 2 and 3 name clock 63 for it. The program "vborder2" ([T] border) shows on real chips that the bottom
        /// line is met in any clock and kept: up to the left comparison it closes the border in the same line, later in the
        /// next. That the top line works in every clock too, and at once, is [no document].
        /// </remarks>
        internal void CompareLine()
        {
            if (_atTop)
            {
                Vertical = false;
                _bottomSeen = false;
            }
            else if (_atBottom)
            {
                _bottomSeen = true;
            }
        }

        /// <summary>
        /// The beam is at a left comparison value ([B] 3.9 rules 4 to 6).
        /// </summary>
        /// <param name="columns40">
        /// True for the value of 40 columns, false for that of 38.
        /// </param>
        internal void CompareLeft(bool columns40)
        {
            if (columns40 != _columns40)
            {
                return;
            }
            CompareLine();
            Vertical |= _bottomSeen;
            Main &= Vertical;
        }

        /// <summary>
        /// The beam is at a right comparison value ([B] 3.9 rule 1).
        /// </summary>
        /// <param name="columns40">
        /// True for the value of 40 columns, false for that of 38.
        /// </param>
        internal void CompareRight(bool columns40)
        {
            Main |= columns40 == _columns40;
        }

        private void FindEdges()
        {
            _atTop = _displayEnabled && _line == (_rows25 ? Top25Rows : Top24Rows);
            _atBottom = _line == (_rows25 ? Bottom25Rows : Bottom24Rows);
        }
    }
}
