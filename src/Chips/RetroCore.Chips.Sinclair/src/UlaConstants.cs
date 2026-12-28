//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Sinclair
{
    /// <summary>
    /// Screen geometry, memory-layout, and frame-timing constants for the ULA.
    /// </summary>
    /// <remarks>
    /// Screen memory layout (relative to the screen bank base, $4000 on 48K):
    ///  - $0000..$17FF (6144 bytes) bitmap: 192 lines x 32 bytes; lines are NOT linear.
    ///  - $1800..$1AFF (768 bytes) attributes: 32 x 24 cells, 1 byte/cell
    ///    (bits 0-2 INK, bits 3-5 PAPER, bit 6 BRIGHT, bit 7 FLASH).
    ///
    /// The non-linear bitmap row address is:
    ///   rowOffset(y) = ((y &amp; 0xC0) &lt;&lt; 5) | ((y &amp; 0x07) &lt;&lt; 8) | ((y &amp; 0x38) &lt;&lt; 2)
    /// and the byte for pixel (x,y) is rowOffset(y) + (x >> 3).
    ///
    /// Source: http://www.breakintoprogram.co.uk/computers/zx-spectrum/screen-memory-layout
    /// (preserved from the legacy port, Chips/Screen.cs:35-52).
    /// </remarks>
    public static class UlaConstants
    {
        /// <summary>Visible inner screen width in pixels.</summary>
        public const int ScreenWidth = 256;

        /// <summary>Visible inner screen height in pixels.</summary>
        public const int ScreenHeight = 192;

        /// <summary>Attribute cells across (32).</summary>
        public const int CellsWide = ScreenWidth / 8;

        /// <summary>Attribute cells down (24).</summary>
        public const int CellsHigh = ScreenHeight / 8;

        /// <summary>Bitmap data size in bytes (6144).</summary>
        public const int BitmapBytes = 6144;

        /// <summary>Attribute data offset within the screen bank (0x1800).</summary>
        public const int AttributeOffset = 0x1800;

        /// <summary>Attribute data size in bytes (768).</summary>
        public const int AttributeBytes = 768;

        /// <summary>Total screen-display footprint in bytes (bitmap + attributes = 6912).</summary>
        public const int DisplayBytes = BitmapBytes + AttributeBytes;

        /// <summary>Default border width on every side, in pixels (legacy default — real PAL is wider).</summary>
        public const int DefaultBorder = 20;

        /// <summary>Number of frames between FLASH-attribute inversions (the FLASH bit toggles INK/PAPER every 16 frames).</summary>
        public const int FlashPeriodFrames = 16;

        /// <summary>
        /// How long the ULA holds the Z80's INT line low at the start of each frame, in T-states.
        /// </summary>
        /// <remarks>
        /// The 48K value comes from a quote of a book, not from the book itself: Chris Smith, "The
        /// ZX Spectrum ULA", p. 226, as quoted at
        /// https://spectrumcomputing.co.uk/forums/viewtopic.php?p=134320.
        /// The 128K value is not known; the 48K value is used there too.
        /// </remarks>
        public const int InterruptTStates = 32;

        // ── 48K timing ──
        /// <summary>48K T-states per scanline.</summary>
        public const int TStatesPerLine48K = 224;

        /// <summary>48K scanlines per frame.</summary>
        public const int LinesPerFrame48K = 312;

        /// <summary>48K T-states per frame (224 x 312 = 69888).</summary>
        public const int TStatesPerFrame48K = TStatesPerLine48K * LinesPerFrame48K;

        // ── 128K timing ──
        /// <summary>128K T-states per scanline.</summary>
        public const int TStatesPerLine128K = 228;

        /// <summary>128K scanlines per frame.</summary>
        public const int LinesPerFrame128K = 311;

        /// <summary>128K T-states per frame (228 x 311 = 70908).</summary>
        public const int TStatesPerFrame128K = TStatesPerLine128K * LinesPerFrame128K;

        /// <summary>
        /// Non-linear bitmap row offset within the screen bank for a given pixel row.
        /// </summary>
        /// <param name="y">Pixel row 0..191.</param>
        /// <returns>Byte offset of the start of that row's 32 bitmap bytes.</returns>
        public static int RowOffset(int y)
        {
            return ((y & 0xC0) << 5) | ((y & 0x07) << 8) | ((y & 0x38) << 2);
        }
    }
}
