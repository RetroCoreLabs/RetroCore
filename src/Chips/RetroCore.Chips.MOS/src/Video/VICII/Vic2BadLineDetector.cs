//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The bad line condition ([B] 3.5): the line is $30 to $F7, its low three bits are YSCROLL, and DEN was 1 at some time
    /// in line $30 of this frame.
    /// </summary>
    /// <remarks>
    /// Only a new line number or a write to $D011 can change the condition, so it is worked out there. The chip looks at it
    /// at the start of each clock.
    /// </remarks>
    internal sealed class Vic2BadLineDetector
    {
        private int _line;
        private int _scrollY;
        private bool _displayEnabled;

        private const int FirstLine = 0x30;
        private const int LastLine = 0xF7;

        /// <summary>
        /// True while the condition holds.
        /// </summary>
        internal bool Condition { get; private set; }

        /// <summary>
        /// True if DEN was 1 in line $30 of this frame.
        /// </summary>
        internal bool AllowedInThisFrame { get; private set; }

        /// <summary>
        /// Starts at line 0.
        /// </summary>
        internal void Reset()
        {
            _line = 0;
            AllowedInThisFrame = false;
            Update();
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
            if (line == FirstLine)
            {
                AllowedInThisFrame = false;
            }
            Update();
        }

        /// <summary>
        /// The program writes $D011. DEN counts in every clock of line $30 ([B] 3.5); that the very last clock counts too is
        /// [no document].
        /// </summary>
        /// <param name="scrollY">
        /// YSCROLL.
        /// </param>
        /// <param name="displayEnabled">
        /// DEN.
        /// </param>
        internal void SetControl(int scrollY, bool displayEnabled)
        {
            _scrollY = scrollY;
            _displayEnabled = displayEnabled;
            Update();
        }

        private void Update()
        {
            AllowedInThisFrame |= _line == FirstLine && _displayEnabled;
            Condition = AllowedInThisFrame && _line >= FirstLine && _line <= LastLine && (_line & 7) == _scrollY;
        }
    }
}
