//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Reference:
//      https://www.masswerk.at/nowgobang/2019/dec-crt-typography
//      https://vt100.net/dec/vt220/glyphs
//      https://vt100.net/dec/vt320/glyphs

namespace RetroCore.Chips.Terminal.FontBitmaps
{
    /// <summary>
    /// Which bitmap font a <see cref="TerminalFont"/> should load.
    /// </summary>
    /// <remarks>
    /// Window sizes for an 80×25 character grid (the most common default):
    ///
    /// - <see cref="VT100"/>           — 16×20 glyph → 1280×500
    /// - <see cref="VT220"/>           — 8×10 glyph  → 640×250
    /// - <see cref="VT320"/>           — 15×12 glyph, scan-doubled ×3 → 1200×900
    /// - <see cref="TandbergVDU301"/>  — 8×15 glyph  → 640×375
    /// - <see cref="TandbergTDV2200"/> — 8×16 glyph (effective 14) → 640×350
    ///
    /// Effective height for TDV2200 uses <c>HeightToUse=14</c>; the bottom two
    /// scanlines are left intentionally blank to reproduce the inter-line gap
    /// of the original CRT.
    /// </remarks>
    public enum FontStyle
    {
        /// <summary>DEC VT100 16×20 bitmap font. 1280×500 at 80×25.</summary>
        VT100,
        /// <summary>DEC VT220 8×10 compact bitmap font. 640×250 at 80×25.</summary>
        VT220,
        /// <summary>DEC VT320 15×12 glyph with vertical scan-doubling ×3. 1200×900 at 80×25.</summary>
        VT320,
        /// <summary>Tandberg VDU-301 8×15 bitmap font. 640×375 at 80×25.</summary>
        TandbergVDU301,
        /// <summary>Tandberg TDV-2200 8×16 (effective 14) bitmap font. 640×350 at 80×25.</summary>
        TandbergTDV2200
    }

    /// <summary>
    /// Raster font wrapper used by <see cref="Terminals.TerminalBase"/>.
    /// </summary>
    public class TerminalFont
    {
        private readonly BitmapFontBase _theFont;

        /// <summary>Build a font wrapper for the requested <paramref name="style"/>.</summary>
        public TerminalFont(FontStyle style)
        {
            switch (style)
            {
                case FontStyle.VT220:
                    _theFont = new FontVT220_small();
                    break;
                case FontStyle.VT320:
                    _theFont = new FontVT320();
                    break;
                case FontStyle.TandbergVDU301:
                    _theFont = new FontVDU301();
                    break;
                case FontStyle.TandbergTDV2200:
                    _theFont = new FontTDV2200();
                    break;
                case FontStyle.VT100:
                default:
                    _theFont = new FontVT100();
                    break;
            }

            FontHeight = _theFont.Height;
            if (_theFont.HeightToUse > 0) FontHeight = _theFont.HeightToUse;
            FontWidth = _theFont.Width;
            FontStretchY = _theFont.StretchY == 0 ? 1 : _theFont.StretchY;

            // Effective row pitch = (HeightToUse OR Height) * StretchY.
            FontHeight = FontHeight * FontStretchY;
        }

        /// <summary>Effective glyph height in pixels (already multiplied by <see cref="FontStretchY"/>).</summary>
        public int FontHeight { get; set; }

        /// <summary>Glyph width in pixels (max 16).</summary>
        public int FontWidth { get; set; }

        /// <summary>Vertical scan-double factor; 1 = no stretching.</summary>
        public int FontStretchY { get; set; }

        /// <summary>Return the per-row bitmap for <paramref name="fontValue"/> in glyph bank <paramref name="fontNum"/>.</summary>
        public ushort[] GetFontBits(ushort fontValue, int fontNum)
        {
            return _theFont.GetFontBits(fontValue, fontNum);
        }

        /// <summary>Zero-alloc variant — caller supplies the destination span (typically a stackalloc).</summary>
        public int GetFontBitsInto(ushort fontValue, int fontNum, System.Span<ushort> destination)
        {
            return _theFont.GetFontBitsInto(fontValue, fontNum, destination);
        }
    }
}
