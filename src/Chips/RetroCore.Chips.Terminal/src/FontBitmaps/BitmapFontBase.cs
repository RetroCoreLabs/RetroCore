//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Terminal.FontBitmaps
{
    /// <summary>
    /// Abstract bitmap font.
    /// </summary>
    /// <remarks>
    /// A glyph is stored as <see cref="Height"/> consecutive 16-bit rows in
    /// <see cref="Glyphs"/>. Bit-15 is the leftmost pixel; bits below
    /// <see cref="Width"/> are zero. Optional vertical stretching
    /// (<see cref="StretchY"/>) doubles each row for retro CRT-style scan-doubling
    /// (used by some Tandberg fonts) — odd rows are emitted as blank lines so the
    /// scanline pattern looks correct.
    ///
    /// Multiple glyph banks (G0 / G1 character sets) are addressed through
    /// <see cref="FontNumOffset"/> which gives the start-of-bank offsets in the
    /// flat <see cref="Glyphs"/> array.
    /// </remarks>
    public class BitmapFontBase
    {
        // Size of the glyph
        /// <summary>Glyph height in pixels (before vertical stretching).</summary>
        public ushort Height { get; internal set; }

        /// <summary>Effective height to actually rasterise; 0 means use <see cref="Height"/>.</summary>
        public ushort HeightToUse { get; internal set; }

        /// <summary>Glyph width in pixels (max 16, packed MSB-first into the ushort row).</summary>
        public ushort Width { get; internal set; }

        /// <summary>Vertical scan-double factor; 1 = no stretching, 2 = retro CRT double-scan.</summary>
        public ushort StretchY { get; internal set; }

        /// <summary>Whether the glyph table embeds an inter-character blank line; informational.</summary>
        public bool IncludeBlankSpace { get; internal set; }

        /// <summary>Flat glyph table — <see cref="Height"/> rows per character, characters laid out by ASCII code.</summary>
        public ushort[] Glyphs { get; internal set; } = System.Array.Empty<ushort>();

        /// <summary>
        /// Optional table with offset into the Glyph table for different font numbers
        /// </summary>
        public ushort[]? FontNumOffset { get; internal set; }

        /// <summary>
        /// Map SPACE (0x20) to some otther character in the font table ?
        /// Default seem to use position 0
        /// </summary>
        public ushort MapSpaceChar { get; internal set; } = 0x0;

        /// <summary>
        /// Resolve <paramref name="fontValue"/> into a per-row bitmap (one ushort per glyph row,
        /// length = <see cref="Height"/>). Returns an empty array if the glyph table isn't
        /// loaded or the codepoint sits outside it. Allocates — prefer
        /// <see cref="GetFontBitsInto(ushort, int, System.Span{ushort})"/> on hot paths.
        /// </summary>
        public ushort[] GetFontBits(ushort fontValue, int fontNum)
        {
            ushort[] fb = new ushort[Height];
            int written = GetFontBitsInto(fontValue, fontNum, fb);
            if (written == 0) return System.Array.Empty<ushort>();
            return fb;
        }

        /// <summary>
        /// Fill <paramref name="destination"/> with the glyph rows for
        /// <paramref name="fontValue"/> in bank <paramref name="fontNum"/>. Returns
        /// the number of rows written (<see cref="Height"/> on success, 0 if the
        /// glyph table is empty / the codepoint is out of range). Zero-allocation
        /// — caller supplies a <see cref="System.Span{T}"/> backed by stackalloc
        /// or an array on a hot path.
        /// </summary>
        public int GetFontBitsInto(ushort fontValue, int fontNum, System.Span<ushort> destination)
        {
            // Map space character to some other offset ?
            // Seem the VT fonts has some odd shit in the default position.
            if (fontValue == 0x20) // space
                fontValue = MapSpaceChar;

            int glyphOffset = 0;

            if (fontNum > 0 && FontNumOffset != null)
            {
                if (FontNumOffset.Length >= fontNum)
                {
                    glyphOffset = FontNumOffset[fontNum];
                }
                fontValue = (ushort)(fontValue + glyphOffset);
            }

            int stretch = StretchY == 0 ? 1 : StretchY;
            int startPos = fontValue * (Height / stretch);

            if (Glyphs.Length == 0) return 0;
            if (startPos >= Glyphs.Length) return 0;
            if (destination.Length < Height) return 0;

            for (int i = 0; i < Height; i++)
            {
                int bitrow = i / stretch;

                if (stretch > 1 && i % 2 == 1)
                {
                    destination[i] = 0;
                }
                else
                {
                    destination[i] = Glyphs[bitrow + startPos];
                }
            }

            return Height;
        }
    }
}
