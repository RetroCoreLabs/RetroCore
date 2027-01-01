//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Sinclair
{
    /// <summary>
    /// The size of the picture, the layout of the picture memory and the lengths of lines and frames.
    /// </summary>
    /// <remarks>
    /// <para><b>Picture memory</b></para>
    /// The 6144 bytes of the bitmap come first, 32 bytes for each of the 192 lines, one bit for each pixel. The lines
    /// are not in order: first the top lines of text rows 0 to 7, then the second lines of those rows, and so on for
    /// each third of the picture. After the bitmap come 768 attribute bytes in reading order, one for each cell of
    /// 8 by 8 pixels: bits 0 to 2 INK, 3 to 5 PAPER, 6 BRIGHT, 7 FLASH.
    /// Source: Sinclair ZX Spectrum BASIC programming, chapters 16 and 24,
    /// https://worldofspectrum.org/ZXBasicManual/zxmanchap24.html.
    /// <para><b>Lines and frames</b></para>
    /// Source: comp.sys.sinclair FAQ, sections "48K Spectrum" and "128K Spectrum",
    /// https://worldofspectrum.org/faq/reference/48kreference.htm and
    /// https://worldofspectrum.org/faq/reference/128kreference.htm.
    /// </remarks>
    public static class UlaConstants
    {
        /// <summary>
        /// Width of the picture inside the border, in pixels.
        /// </summary>
        public const int ScreenWidth = 256;

        /// <summary>
        /// Height of the picture inside the border, in pixels.
        /// </summary>
        public const int ScreenHeight = 192;

        /// <summary>
        /// Attribute cells in a row.
        /// </summary>
        public const int CellsWide = ScreenWidth / 8;

        /// <summary>
        /// Rows of attribute cells.
        /// </summary>
        public const int CellsHigh = ScreenHeight / 8;

        /// <summary>
        /// Bytes in the bitmap.
        /// </summary>
        public const int BitmapBytes = 6144;

        /// <summary>
        /// Where the attribute bytes start, counted from the start of the bitmap.
        /// </summary>
        public const int AttributeOffset = 0x1800;

        /// <summary>
        /// Number of attribute bytes.
        /// </summary>
        public const int AttributeBytes = 768;

        /// <summary>
        /// Bytes of bitmap and attributes together.
        /// </summary>
        public const int DisplayBytes = BitmapBytes + AttributeBytes;

        /// <summary>
        /// Border shown on every side, in pixels, when the machine asks for no other width.
        /// </summary>
        /// <remarks>
        /// A choice of this emulator, a cut of the real border: see <see cref="MaximumBorder"/>.
        /// </remarks>
        public const int DefaultBorder = 20;

        /// <summary>
        /// The widest border that can be shown: the ULA makes 48 pixels of border at each side of a line.
        /// </summary>
        /// <remarks>
        /// The FAQ also says that at least the last 48 lines before the picture are border.
        /// </remarks>
        public const int MaximumBorder = 48;

        /// <summary>
        /// Frames between two changes of the FLASH phase.
        /// </summary>
        public const int FlashPeriodFrames = 16;

        /// <summary>
        /// How long the ULA holds the INT line of the Z80 low at the start of each frame, in T-states.
        /// </summary>
        /// <remarks>
        /// C. Smith's page "Spectrum compatible interrupts" gives 32 T-states for "the ZX Spectrum" and names no
        /// source (zxdesign.info, interrupts.shtml, read in the Internet Archive). The value of the 128K is not
        /// documented in any source used here; the value of the 48K is used there too.
        /// </remarks>
        public const int InterruptTStates = 32;

        /// <summary>
        /// T-states in a line of the 48K.
        /// </summary>
        public const int TStatesPerLine48K = 224;

        /// <summary>
        /// Lines in a frame of the 48K.
        /// </summary>
        public const int LinesPerFrame48K = 312;

        /// <summary>
        /// T-states in a frame of the 48K: 69888.
        /// </summary>
        public const int TStatesPerFrame48K = TStatesPerLine48K * LinesPerFrame48K;

        /// <summary>
        /// T-states in a line of the 128K.
        /// </summary>
        public const int TStatesPerLine128K = 228;

        /// <summary>
        /// Lines in a frame of the 128K.
        /// </summary>
        public const int LinesPerFrame128K = 311;

        /// <summary>
        /// T-states in a frame of the 128K: 70908.
        /// </summary>
        public const int TStatesPerFrame128K = TStatesPerLine128K * LinesPerFrame128K;

        /// <summary>
        /// Gives the place in the bitmap of the first byte of a line.
        /// </summary>
        /// <param name="y">
        /// Line of the picture, 0 to 191.
        /// </param>
        /// <returns>
        /// The offset from the start of the bitmap; the 32 bytes of the line follow each other from there.
        /// </returns>
        public static int RowOffset(int y)
        {
            return ((y & 0xC0) << 5) | ((y & 0x07) << 8) | ((y & 0x38) << 2);
        }
    }
}
