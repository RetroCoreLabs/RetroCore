//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Based in part on Dragon32-RPi-Bare-Metal:
//   https://github.com/eyalabraham/Dragon32-RPi-Bare-Metal
//   Copyright (c) 2018 Eyal Abraham, MIT licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

// Code ported from https://github.com/eyalabraham/Dragon32-RPi-Bare-Metal/
// then reworked into a per-scanline rasteriser so mid-frame mode changes
// (raster-interrupt PMODE / text-band splits) render correctly.

using System;
using RetroCore.Common;

namespace RetroCore.Chips.Motorola.Video.MC6847
{
    internal enum VideoMode
    {                       // Colors   Res.     Bytes BASIC
        ALPHA_INTERNAL,     // 2 color  32x16    512   Default
        ALPHA_EXTERNAL,     // 4 color  32x16    512
        SEMI_GRAPHICS_4,    // 8 color  64x32    512
        SEMI_GRAPHICS_6,    // 8 color  64x48    512
        SEMI_GRAPHICS_8,    // 8 color  64x64   2048
        SEMI_GRAPHICS_12,   // 8 color  64x96   3072
        SEMI_GRAPHICS_24,   // 8 color  64x192  6144
        GRAPHICS_1C,        // 4 color  64x64   1024
        GRAPHICS_1R,        // 2 color  128x64  1024
        GRAPHICS_2C,        // 4 color  128x64  1536
        GRAPHICS_2R,        // 2 color  128x96  1536   PMODE0
        GRAPHICS_3C,        // 4 color  128x96  3072   PMODE1
        GRAPHICS_3R,        // 2 color  128x192 3072   PMODE2
        GRAPHICS_6C,        // 4 color  128x192 6144   PMODE3
        GRAPHICS_6R,        // 2 color  256x192 6144   PMODE4
        DMA,                // 2 color  256x192 6144
    }

    /// <summary>
    /// Base VDG colour values (used for BLACK; the rendered palette below is the
    /// Dragon-measured colours_array).
    /// </summary>
    internal enum Colours
    {
        GREEN = 0x08FF08,
        YELLOW = 0xffff42,
        BLUE = 0x2110b5,
        RED = 0xb50421,
        WHITE = 0xffffff,
        CYAN = 0x08d773,
        MAGENTA = 0xff1cff,
        ORANGE = 0xff4108,
        BLACK = 0x000000
    }



    internal class State
    {
        public delegate void ReadMemory(ushort address, ref byte value);
        public event ReadMemory? OnReadMemory;

        const int SCREEN_WIDTH_PIX = 256;
        const int SCREEN_HEIGHT_PIX = 192;
        const int SCREEN_WIDTH_CHAR = 32;


        const byte CHAR_SEMI_GRAPHICS = 0x80;
        const byte CHAR_INVERSE = 0x40;

        const byte SEMI_GRAPH4_MASK = 0x0f;
        const byte SEMI_GRAPH6_MASK = 0x3f;   // SG6 luminance is 6 bits (L5..L0)

        // The mode pins, in the order of vdg_set_mode_pia.
        const byte PIA_COLOR_SET = 0x01;
        const byte PIN_GM0 = 0x02;
        const byte PIN_GM1 = 0x04;
        const byte PIN_GM2 = 0x08;
        const byte PIN_GRAPHICS = 0x10;

        const byte DEF_COLOR_CSS_0 = 0;
        const byte DEF_COLOR_CSS_1 = 4;
        const byte COLOR_ORANGE = 7;

        const int FONT_HEIGHT = Font.Height;
        const int FONT_WIDTH = 8;

        // MC6847 VDG palette. These are the colours XRoar actually DISPLAYS for a
        // Dragon (its composite/NTSC render path), sampled pixel-for-pixel from
        // XRoar output — they are more muted than the raw "ideal" data-sheet
        // table (e.g. green is a medium 0x1DAA1D, not neon 0x0AFF0A). The four
        // CSS=0 colours (green/yellow/blue/red) are exact samples; the CSS=1 set
        // (buff/cyan/magenta/orange) and the alpha extras are NOT yet sampled
        // from XRoar (no reference screen using them) and remain best-effort.
        uint[] colors_array = new uint[]
        {
            0x1DAA1D, /* GREEN   — XRoar-sampled */
			0xFFFF83, /* YELLOW  — XRoar-sampled */
			0x1B166B, /* BLUE    — XRoar-sampled */
			0x6B0F1B, /* RED     — XRoar-sampled */
			0xFFFFFF, /* BUFF (white)  — best-effort (not sampled) */
			0x0AD470, /* CYAN          — best-effort */
			0xFF1CFF, /* MAGENTA       — best-effort */
			0xFF430A, /* ORANGE        — best-effort */

			0x090909, /* BLACK */
			0x1DAA1D, /* GREEN */
			0x090909, /* BLACK */
			0xFFFFFF, /* BUFF */

			0x004100, /* ALPHANUMERIC DARK GREEN */
			0x1DAA1D, /* ALPHANUMERIC BRIGHT GREEN */
			0x6B0000, /* ALPHANUMERIC DARK ORANGE */
			0xFFB543  /* ALPHANUMERIC BRIGHT ORANGE */
		};

        const int SCREEN_HEIGHT_CHAR = 16;

        /// <summary>
        /// Screen display
        /// </summary>
        internal uint[] rgba8_buffer;
        ushort video_ram_offset;
        readonly uint ALPHA_CHANNEL = 0xFF000000;

        int sam_video_mode;
        byte pia_video_mode;

        /// <summary>Which chip this is.</summary>
        internal VdgPart Part;

        // ── Scanline rasteriser state ────────────────────────────────────────
        // The VDG renders one active scanline at a time. The mode / CSS / colour
        // set are re-sampled as the raster reaches each fetched display row, so a
        // mid-frame mode change (e.g. a raster/HSYNC-interrupt handler swapping
        // PMODE for a status band, or text-over-graphics splits) only affects the
        // scanlines BELOW the switch — exactly how real Dragon/CoCo games mix
        // modes on one screen. A whole-frame renderer (the previous design) would
        // paint the entire field in whatever mode happened to be set at VSYNC.
        int fetch_addr;         // running SAM display address of the current fetched row
        int row_sub_line;       // 0..cellHeight-1 position within the current fetched row
        int row_bytes_per_row;  // display bytes the current row consumes
        int row_cell_height;    // screen lines the current fetched row spans
        int row_bpp;            // 0 = text/semigraphics row; 1 or 2 = graphics bits-per-pixel
        bool row_ext;           // text rows: ¬INT/EXT (false=SG4/internal, true=SG6)
        readonly byte[] row_bytes = new byte[SCREEN_WIDTH_CHAR];  // up to 32 display bytes/row

        // SAM (MC6883) V-mode geometry. The SAM — NOT the PIA's GM bits — owns how
        // many bytes are fetched per row and how many scanlines each fetched row
        // spans; the PIA's ¬A/G / GM0 only choose graphics-vs-text and the pixel
        // bit-depth (CG 2bpp vs RG 1bpp). Indexed by V = SAM mode 0..7.
        //   scanlines per fetched row (ydiv): V0=12 (text cell), 1/2/3 elsewhere.
        //   bytes per fetched row (hclr): CLR4=32, CLR3=16.
        // (MC6883 data sheet, figure 5, page 5-331; 32 bytes when B1-B4 are cleared, 16 when B1-B3 are.)
        static readonly int[] SamScanlinesPerRow = { 12, 1, 3, 1, 2, 1, 1, 1 };
        static readonly int[] SamBytesPerRow = { 32, 16, 32, 16, 32, 16, 32, 32 };


        public State()
        {
            rgba8_buffer = new uint[256 * 192];
            Reset();
        }

        internal void Reset()
        {
            video_ram_offset = 0x02;    // For offset 0x400 text screen
            sam_video_mode = 0;         // Alphanumeric

            for (int i = 0; i < rgba8_buffer.Length; i++)
            {
                rgba8_buffer[i] = (uint)Colours.GREEN | ALPHA_CHANNEL;
            }

            BeginFrame();
        }

        byte mem_read(int addr)
        {
            byte value = 0x00;
            if (OnReadMemory != null)
            {
                OnReadMemory((ushort)addr, ref value);
            }

            return value;
        }

        /*------------------------------------------------
		 * BeginFrame()
		 *
		 *  Latch the display base and reset the scanline rasteriser at the top of
		 *  a field. Call once per frame, before rendering scanline 0, so the SAM
		 *  display offset in force at the start of the field is used.
		 */
        internal void BeginFrame()
        {
            fetch_addr = video_ram_offset << 9;
            row_sub_line = 0;
            row_cell_height = 0;   // force a fetch on the first scanline
        }

        /*------------------------------------------------
		 * RenderScanline()
		 *
		 *  Render one active scanline (y = 0..191) using the mode CURRENTLY
		 *  programmed in the SAM/PIA. A new display row is fetched — and the mode
		 *  re-latched — at each row boundary; the fetched bytes are then replicated
		 *  for the height of that row (alpha/semigraphics cell = 12 lines, a
		 *  graphics row = its vertical scale factor). Because the mode is sampled
		 *  per fetched row, a mid-frame mode change takes effect from the next row
		 *  boundary onward.
		 *
		 *  param:  y  active scanline index 0..191
		 *  return: Nothing
		 */
        internal void RenderScanline(int y)
        {
            if (y < 0 || y >= SCREEN_HEIGHT_PIX) return;

            if (row_sub_line == 0)
            {
                // New display row: classify it and latch its geometry from the
                // LIVE SAM/PIA state, then fetch its bytes once.
                //   - Graphics vs text/semigraphics: PIA ¬A/G (bit4 of the
                //     right-justified mode byte).
                //   - Graphics bit-depth: PIA GM0 (bit1) → RG (1bpp) or CG (2bpp).
                //   - Rows + bytes/row: the SAM V-mode (NOT the PIA GM bits) — this
                //     is what lets one PMODE use SAM V=6 (192 rows) with a CG
                //     pixel decode (the bug where we derived rows from the PIA GM
                //     bits rendered such a screen at half height / wrong aspect).
                int v = sam_video_mode & 0x07;
                bool graphics = (pia_video_mode & 0x10) != 0;   // ¬A/G

                if (graphics)
                {
                    row_bpp = (pia_video_mode & 0x02) != 0 ? 1 : 2;   // GM0: RG vs CG
                    row_bytes_per_row = SamBytesPerRow[v];
                    row_cell_height = SamScanlinesPerRow[v];
                    row_ext = false;
                }
                else
                {
                    row_bpp = 0;                                 // text / semigraphics
                    // ¬INT/EXT, joined to GM0: SG4 vs SG6. The MC6847T1 has no SG6, and its pin is low.
                    row_ext = (pia_video_mode & PIN_GM0) != 0 && Part == VdgPart.MC6847;
                    row_bytes_per_row = SCREEN_WIDTH_CHAR;       // 32 character cells
                    row_cell_height = FONT_HEIGHT;               // 12 lines per char cell
                }
                if (row_bytes_per_row < 1) row_bytes_per_row = SCREEN_WIDTH_CHAR;
                if (row_cell_height < 1) row_cell_height = 1;

                int n = row_bytes_per_row;
                if (n > row_bytes.Length) n = row_bytes.Length;
                for (int i = 0; i < n; i++)
                {
                    row_bytes[i] = mem_read(fetch_addr + i);
                }
            }

            if (row_bpp != 0)
            {
                RenderGraphicsScanline(y);
            }
            else
            {
                RenderTextScanline(y, row_sub_line, row_ext);
            }

            row_sub_line++;
            if (row_sub_line >= row_cell_height)
            {
                fetch_addr += row_bytes_per_row;
                row_sub_line = 0;
            }
        }

        /*------------------------------------------------
		 * RenderGraphicsScanline()
		 *
		 *  Render one scanline of an A/G graphics mode from the fetched row bytes,
		 *  scaling the mode's native width up by integer replication to the fixed
		 *  256-pixel active width (vertical scale is handled by repeating the
		 *  fetched row for row_cell_height scanlines).
		 *
		 *  Native geometry (bytes/row from the SAM 16/32-byte rule, pixels/byte
		 *  from the colour-vs-resolution bit depth):
		 *    CG1 64x64  RG1 128x64  CG2 128x64  RG2 128x96 (PMODE0)
		 *    CG3 128x96 (PMODE1)    RG3 128x192 (PMODE2)   CG6 128x192 (PMODE3)
		 *    RG6 256x192 (PMODE4)
		 *
		 *  Colour (C) modes: 2 bits/pixel select one of four colours in the
		 *  CSS-chosen set. Resolution (R) modes: 1 bit/pixel — set = CSS foreground
		 *  (green / buff), clear = black.
		 */
        void RenderGraphicsScanline(int y)
        {
            bool colorMode = row_bpp == 2;          // CG (2bpp) vs RG (1bpp)
            int pixelsPerByte = colorMode ? 4 : 8;
            int bytesPerRow = row_bytes_per_row;
            int nativeW = bytesPerRow * pixelsPerByte;
            if (nativeW < 1) return;

            // Stretch the native pixels across the fixed 256-pixel active line.
            int xScale = SCREEN_WIDTH_PIX / nativeW;
            if (xScale < 1) xScale = 1;

            int css = pia_video_mode & PIA_COLOR_SET;
            int fbBase = y * SCREEN_WIDTH_PIX;

            int px = 0;
            for (int bx = 0; bx < bytesPerRow; bx++)
            {
                byte data = row_bytes[bx];

                for (int el = 0; el < pixelsPerByte; el++)
                {
                    uint color;

                    if (colorMode)
                    {
                        // Two bits per pixel, MSB pair first. CSS selects the
                        // four-colour set (0-3 green/yellow/blue/red, 4-7
                        // buff/cyan/magenta/orange).
                        int bits = (data >> (2 * (3 - el))) & 0x03;
                        color = colors_array[bits + (4 * css)] | ALPHA_CHANNEL;
                    }
                    else
                    {
                        // One bit per pixel, MSB first.
                        bool set = ((data >> (7 - el)) & 0x01) != 0;
                        color = set
                            ? colors_array[css != 0 ? DEF_COLOR_CSS_1 : DEF_COLOR_CSS_0] | ALPHA_CHANNEL
                            : (uint)Colours.BLACK | ALPHA_CHANNEL;
                    }

                    for (int sx = 0; sx < xScale; sx++)
                    {
                        int xx = px + sx;
                        if (xx < SCREEN_WIDTH_PIX) rgba8_buffer[fbBase + xx] = color;
                    }
                    px += xScale;
                }
            }
        }

        /*------------------------------------------------
		 * RenderTextScanline()
		 *
		 *  Render one scanline of the non-graphics (¬A/G = 0) screen — 32 cells ×
		 *  8 pixels. The mode of EACH cell is decided by its own data byte, so a
		 *  single row freely mixes text and semigraphics:
		 *
		 *    bit 7 = 0 → alphanumeric: internal font glyph, CSS picks green vs
		 *                orange foreground, bit 6 = inverse video.
		 *    bit 7 = 1 → semigraphics: SG4 when <paramref name="ext"/> is false
		 *                (colour from bits 6-4, 2×2 block from bits 3-0), SG6 when
		 *                true (colour from bits 7-6 + CSS, 2×3 block from bits 5-0).
		 *
		 *  ext is the ¬INT/EXT pin (PIA1-PB GM0). On the Dragon there is no
		 *  external character generator, so alpha always uses the internal font
		 *  and the EXT pin only selects SG4 vs SG6.
		 *
		 *  The MC6847T1 has 96 characters, and GM0 and GM1 change its text: see
		 *  T1Character.
		 *
		 *  param:  y        active scanline 0..191
		 *          fontRow  pixel row 0..11 within the 8×12 cell
		 *          ext      ¬INT/EXT pin state (false = SG4/internal, true = SG6)
		 */
        void RenderTextScanline(int y, int fontRow, bool ext)
        {
            int css = pia_video_mode & PIA_COLOR_SET;
            int fbBase = y * SCREEN_WIDTH_PIX;

            for (int col = 0; col < SCREEN_WIDTH_CHAR; col++)
            {
                int c = row_bytes[col];
                int px = col * FONT_WIDTH;
                byte pattern;
                uint fg, bg;
                bg = (uint)Colours.BLACK;

                if ((c & CHAR_SEMI_GRAPHICS) != 0)
                {
                    if (!ext)
                    {
                        // Semigraphics-4: colour from bits 6-4 (8 colours), 2×2
                        // block from bits 3-0.
                        fg = colors_array[(c & 0b0111_0000) >> 4];
                        pattern = Font.Semigraphics4(c & SEMI_GRAPH4_MASK, fontRow);
                    }
                    else
                    {
                        // Semigraphics-6: colour from bits 7-6 + CSS set (4
                        // colours), 2×3 block from bits 5-0.
                        fg = colors_array[((c & 0b1100_0000) >> 6) + (4 * css)];
                        pattern = Font.Semigraphics6(c & SEMI_GRAPH6_MASK, fontRow);
                    }
                }
                else if (Part == VdgPart.MC6847T1)
                {
                    // Green (CSS=0) or orange (CSS=1) on black, or the inverse of that: MC6847T1 data
                    // sheet, table 5 on page 22.
                    fg = colors_array[css != 0 ? COLOR_ORANGE : DEF_COLOR_CSS_0];
                    int character = T1Character(c, pia_video_mode, out bool inverse);
                    if (inverse)
                    {
                        uint t = fg; fg = bg; bg = t;
                    }
                    pattern = Font.Mc6847T1[(character * FONT_HEIGHT) + fontRow];
                }
                else
                {
                    // Alphanumeric internal font: green (CSS=0) / orange (CSS=1)
                    // foreground on black; bit 6 = inverse video. The glyph rows
                    // come from the MC6847 internal character ROM
                    // (Font.Mc6847, 64 glyphs × 12 rows, flat: glyph*12 + row).
                    fg = colors_array[css != 0 ? DEF_COLOR_CSS_1 : DEF_COLOR_CSS_0];
                    if ((c & CHAR_INVERSE) != 0)
                    {
                        uint t = fg; fg = bg; bg = t;
                    }
                    pattern = Font.Mc6847[((c & 0x3f) * FONT_HEIGHT) + fontRow];
                }

                byte pix = 0x80;
                for (int cc = 0; cc < FONT_WIDTH; cc++)
                {
                    rgba8_buffer[fbBase + px + cc] = ((pattern & pix) != 0 ? fg : bg) | ALPHA_CHANNEL;
                    pix >>= 1;
                }
            }
        }

        /// <summary>
        /// Finds the character an MC6847T1 shows for a display byte, and whether it is dark on a bright cell.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Source: MC6847T1 data sheet, pages 13 and 15 and figure 20 on page 17. With GM0 low, bit 6 makes the
        /// character inverse, as on the MC6847. With GM0 high, codes 00 to 1F are the small letters: they and codes
        /// 40 to 7F are inverse, and only codes 20 to 3F (digits and signs) are not. GM1 high turns all of it round.
        /// </para>
        /// <para>
        /// Table 2 on page 16 of the sheet calls codes 00 to 1F "noninverted uppercase" in every mode. The text on
        /// page 15 and figure 20 say otherwise for GM0 high, and they are followed here.
        /// </para>
        /// </remarks>
        /// <param name="c">The display byte, 00 to 7F.</param>
        /// <param name="pins">The mode pins, as in <see cref="vdg_set_mode_pia"/>.</param>
        /// <param name="inverse">True for a black character on green or orange.</param>
        /// <returns>The place in <see cref="Font.Mc6847T1"/>, 0 to 95.</returns>
        internal static int T1Character(int c, byte pins, out bool inverse)
        {
            bool smallLetters = (pins & PIN_GM0) != 0;
            inverse = (c & CHAR_INVERSE) != 0;
            int character = c & 0x3f;
            if (smallLetters && c < 0x20)
            {
                inverse = true;
                character += 0x40;
            }
            if ((pins & PIN_GM1) != 0) inverse = !inverse;
            return character;
        }

        /// <summary>
        /// The colour of the border round the picture for the present mode pins, as 0xAARRGGBB.
        /// </summary>
        /// <remarks>
        /// In a graphics mode it is green, or buff with CSS high (MC6847 data sheet, figure 22 on page 21; MC6847T1,
        /// table 5 on page 22). In a text mode it is black (MC6847, page 18), but the MC6847T1 makes it green or
        /// orange when GM2 is high and GM1 low (table 3 on page 16).
        /// </remarks>
        internal uint BorderColor
        {
            get
            {
                bool css = (pia_video_mode & PIA_COLOR_SET) != 0;
                if ((pia_video_mode & PIN_GRAPHICS) != 0)
                    return colors_array[css ? DEF_COLOR_CSS_1 : DEF_COLOR_CSS_0] | ALPHA_CHANNEL;
                if (Part == VdgPart.MC6847T1 && (pia_video_mode & (PIN_GM2 | PIN_GM1)) == PIN_GM2)
                    return colors_array[css ? COLOR_ORANGE : DEF_COLOR_CSS_0] | ALPHA_CHANNEL;
                return (uint)Colours.BLACK | ALPHA_CHANNEL;
            }
        }

        /*------------------------------------------------
		 * FillScanline()
		 *
		 *  Paint an entire scanline a single colour (used for unimplemented modes
		 *  and as a border fallback).
		 */
        void FillScanline(int y, uint color)
        {
            int fbBase = y * SCREEN_WIDTH_PIX;
            for (int x = 0; x < SCREEN_WIDTH_PIX; x++)
            {
                rgba8_buffer[fbBase + x] = color;
            }
        }

        /*------------------------------------------------
		 * vdg_set_video_offset()
		 *
		 *  Set the video display start offset in RAM.
		 *  Most significant six bits of a 15 bit RAM address.
		 *  Value is set by SAM device.
		 *
		 *  param:  Offset value.
		 *  return: Nothing
		 */
        public void vdg_set_video_offset(byte offset)
        {
            video_ram_offset = offset;
        }



        /*------------------------------------------------
		 * vdg_set_mode_sam()
		 *
		 *  Set the video display mode from SAM device.
		 *
		 *  0   Alpha, S4, S6
		 *  1   G1C, G1R
		 *  2   G2C
		 *  3   G2R
		 *  4   G3C
		 *  5   G3R
		 *  6   G6R, G6C
		 *  7   DMA
		 *
		 *  param:  Mode value.
		 *  return: Nothing
		 */

        public void vdg_set_mode_sam(int sam_mode)
        {
            sam_video_mode = sam_mode;
        }

        /*------------------------------------------------
		 * vdg_set_mode_pia()
		 *
		 *  Set the video display mode from PIA device.
		 *  Mode bit are as-is for PIA shifted 3 to the right:
		 *  Bit 4   O   Screen Mode G / ^A
		 *  Bit 3   O   Screen Mode GM2
		 *  Bit 2   O   Screen Mode GM1
		 *  Bit 1   O   Screen Mode GM0 / ^INT
		 *  Bit 0   O   Screen Mode CSS
		 *
		 *  param:  Mode value.
		 *  return: Nothing
		 */
        public void vdg_set_mode_pia(byte pia_mode)
        {
            pia_video_mode = pia_mode;
        }

        /// <summary>
        /// Reads the 32 x 16 text screen as text: the 512 bytes from the SAM display address the
        /// VDG fetches its character codes from, through the same memory read the rasteriser uses.
        /// </summary>
        /// <returns>16 rows of 32 characters, or an empty array while the screen is not in the
        /// alphanumeric mode (PIA not-A/G set, or SAM V not 0).</returns>
        internal string[] ReadTextScreen()
        {
            if ((pia_video_mode & 0x10) != 0 || (sam_video_mode & 0x07) != 0)
            {
                return System.Array.Empty<string>();
            }

            string[] rows = new string[SCREEN_HEIGHT_CHAR];
            System.Span<char> line = stackalloc char[SCREEN_WIDTH_CHAR];
            int address = video_ram_offset << 9;
            for (int row = 0; row < SCREEN_HEIGHT_CHAR; row++)
            {
                for (int col = 0; col < SCREEN_WIDTH_CHAR; col++)
                {
                    byte c = 0;
                    OnReadMemory?.Invoke((ushort)address, ref c);
                    address++;
                    line[col] = CodeToChar(c);
                }
                rows[row] = new string(line);
            }
            return rows;
        }

        // A display byte as a character. Bit 7 set is a semigraphics block ('?'). Otherwise the
        // low six bits pick a glyph of the internal character ROM, in the order of Font.Mc6847:
        // 00h-1Fh are @, A-Z, [, \, ], up arrow ('^') and left arrow ('?'), 20h-3Fh are space to
        // '?' as in ASCII. Bit 6 (inverse video) does not change the character. On the MC6847T1
        // with GM0 high, 00h-1Fh are ^, a-z, {, |, }, ~ and _.
        private char CodeToChar(byte c)
        {
            if ((c & CHAR_SEMI_GRAPHICS) != 0) return '?';
            if (Part == VdgPart.MC6847T1 && (pia_video_mode & PIN_GM0) != 0 && c < 0x20)
            {
                return c == 0 ? '^' : c == 0x1F ? '_' : (char)(c + 0x60);
            }
            int code = c & 0x3F;
            if (code == 0x1F) return '?';
            return code < 0x20 ? (char)(code + 0x40) : (char)code;
        }


    }
}
