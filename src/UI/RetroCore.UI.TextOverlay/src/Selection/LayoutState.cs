//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.UI.TextOverlay.Selection
{
    /// <summary>
    /// Layout state computed once per overlay frame by the renderer and
    /// read by the host's event loop for hit-testing.
    /// <see cref="FirstIndex"/>..<see cref="EndIndex"/> (exclusive) is the
    /// visible scrollback range; <see cref="TopY"/> is the Y pixel of
    /// <see cref="FirstIndex"/>; each row is <see cref="LineHeight"/>
    /// pixels tall. <see cref="EndIndex"/> is less than the scrollback
    /// buffer's total count when the user has scrolled back.
    /// <see cref="TextLeftX"/> is the X pixel where rendered text begins
    /// (used for column hit-testing).
    /// </summary>
    /// <remarks>
    /// Pure data + monospace-grid math. No SDL / Avalonia dependency —
    /// host-toolkit-neutral and reusable. The host is responsible for
    /// invoking <see cref="Update"/> each frame after layout, and
    /// <see cref="Reset"/> when the overlay closes.
    /// </remarks>
    public sealed class LayoutState
    {
        /// <summary>First scrollback index visible (inclusive).</summary>
        public int FirstIndex { get; private set; }

        /// <summary>Last scrollback index visible (exclusive).</summary>
        public int EndIndex { get; private set; }

        /// <summary>Y pixel where <see cref="FirstIndex"/> renders.</summary>
        public int TopY { get; private set; }

        /// <summary>Y pixel where the scrollback area ends and the editor line begins.</summary>
        public int ScrollbackBottom { get; private set; }

        /// <summary>Pixel height of a single rendered line.</summary>
        public int LineHeight { get; private set; }

        /// <summary>Window width in pixels — used for clipping selections to the visible area.</summary>
        public int WindowW { get; private set; }

        /// <summary>X pixel where rendered text begins. Mouse X within the scrollback maps to <c>(mouseX - TextLeftX)</c>.</summary>
        public int TextLeftX { get; private set; }

        /// <summary><see langword="true"/> when the layout has at least one visible line and a positive line height — required for hit-testing.</summary>
        public bool Valid => LineHeight > 0 && EndIndex > FirstIndex;

        /// <summary>Update the layout state. Called by the renderer once per frame.</summary>
        /// <param name="firstIndex">First scrollback index visible.</param>
        /// <param name="endIndex">Last scrollback index visible (exclusive).</param>
        /// <param name="topY">Y pixel of <paramref name="firstIndex"/>.</param>
        /// <param name="scrollbackBottom">Y pixel where the scrollback ends.</param>
        /// <param name="lineHeight">Pixel height of one line.</param>
        /// <param name="windowW">Window width in pixels.</param>
        /// <param name="textLeftX">X pixel where text begins.</param>
        public void Update(int firstIndex, int endIndex, int topY, int scrollbackBottom, int lineHeight, int windowW, int textLeftX)
        {
            FirstIndex = firstIndex;
            EndIndex = endIndex;
            TopY = topY;
            ScrollbackBottom = scrollbackBottom;
            LineHeight = lineHeight;
            WindowW = windowW;
            TextLeftX = textLeftX;
        }

        /// <summary>Reset to invalid state (overlay closed, no layout).</summary>
        public void Reset()
        {
            FirstIndex = EndIndex = 0;
            TopY = ScrollbackBottom = LineHeight = WindowW = TextLeftX = 0;
        }

        /// <summary>
        /// Hit-test a mouse coordinate against the rendered scrollback.
        /// Returns the (row, col) position under the cursor, or
        /// <see langword="null"/> when the click is outside the scrollback
        /// area. Column math assumes a monospace font with per-character
        /// advance equal to <paramref name="charWidth"/> pixels.
        /// </summary>
        /// <param name="mouseX">Mouse X pixel.</param>
        /// <param name="mouseY">Mouse Y pixel.</param>
        /// <param name="scrollback">Scrollback buffer being rendered.</param>
        /// <param name="charWidth">Monospace character advance in pixels. Must be at least 1.</param>
        /// <returns>The hit position, or <see langword="null"/> on miss.</returns>
        public TextPosition? PositionAtXY(int mouseX, int mouseY, ScrollbackBuffer scrollback, int charWidth)
        {
            if (!Valid || charWidth < 1) return null;
            if (mouseY < TopY || mouseY >= ScrollbackBottom) return null;
            int row = FirstIndex + (mouseY - TopY) / LineHeight;
            if (row < FirstIndex || row >= EndIndex) return null;

            string lineText = scrollback[row].Text;
            int relX = mouseX - TextLeftX;
            int col;
            if (relX <= 0) col = 0;
            else
            {
                col = (relX + charWidth / 2) / charWidth;   // round to nearest column boundary
                if (col > lineText.Length) col = lineText.Length;
            }
            return new TextPosition(row, col);
        }
    }
}
