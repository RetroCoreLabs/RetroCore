//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.UI.TextOverlay.Selection
{
    /// <summary>
    /// (row, column) position inside a scrollback buffer. Compared in
    /// document order — row first, then column. Used by
    /// <see cref="LayoutState"/> hit-testing and <see cref="SelectionState"/>
    /// range tracking.
    /// </summary>
    public readonly struct TextPosition : IComparable<TextPosition>
    {
        /// <summary>Construct a position.</summary>
        /// <param name="row">Row index inside the scrollback buffer (0-based).</param>
        /// <param name="col">Column index within the row (0-based, in characters).</param>
        public TextPosition(int row, int col) { Row = row; Col = col; }

        /// <summary>Row index inside the scrollback buffer.</summary>
        public int Row { get; }

        /// <summary>Column index within the row.</summary>
        public int Col { get; }

        /// <summary>Document-order comparison: rows compare first, columns break ties.</summary>
        /// <param name="other">Position to compare with.</param>
        /// <returns>Negative when this is earlier than <paramref name="other"/>; zero when equal; positive when later.</returns>
        public int CompareTo(TextPosition other)
        {
            int r = Row.CompareTo(other.Row);
            return r != 0 ? r : Col.CompareTo(other.Col);
        }
    }
}
