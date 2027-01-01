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
    /// Fixed colour values: BLACK is what a dark dot is drawn with, GREEN the power-on fill.
    /// The rendered palette is the colours_array below.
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

        // The colours of the MC6847 and the MC6847T1, worked out from the voltages on the chip's three video pins
        // as a colour television does it.
        //
        // Voltages, typical values, here in millivolts (MC6847 data sheet, 1984, table "DC (static)
        // characteristics" on page 3; the MC6847T1 data sheet, 1985, pages 3 and 4, gives the same numbers):
        //   Y, where a lower voltage is brighter: black 0.72, white low 0.65, white medium 0.54, white high 0.42 V
        //   phase A and phase B: low 1.0, middle 1.5, high 2.0 V; the burst is 1.25 V on phase B
        // Phase A is R-Y and phase B is B-Y (MC6847 data sheet, page 15).
        //
        // Which colour has which level (MC6847 data sheet, figure 10 on page 9; the MC6847T1 data sheet,
        // figure 13 on page 10, shows the same):
        //                Y       A       B
        //     green      medium  low     low
        //     yellow     high    middle  low
        //     blue       low     middle  high
        //     red        low     high    middle
        //     buff       high    middle  middle
        //     cyan       medium  low     middle
        //     magenta    medium  high    high
        //     orange     medium  high    low
        //
        // Brightness: CHOICE, no document gives it. Black is drawn as no light and white high as full light, the
        // levels between them in proportion: a television whose brightness and contrast knobs are set for this
        // chip.
        //
        // Strength of the colour: a television measures it against the burst. The FCC standard (47 CFR 73.699,
        // figure 6) gives the levels as parts of the peak carrier: blanking 0.75, reference white 0.125, so
        // blanking to white is 0.625; the sync pulse is what is left above blanking, 0.25; and the burst is as
        // high from peak to peak as the sync pulse (0.90 to 1.1 of it), so 0.125 to each side. That is 0.2 of
        // blanking to white. Black lies 0.075 of that range from blanking (47 CFR 73.682(a)(17)), so the burst is
        // 0.2 / 0.925 of black to white. The chip gives the burst 0.25 V and a colour 0.5 V, so a colour signal
        // is twice as strong as the burst.
        //
        // From the two colour signals to red, green and blue (47 CFR 73.682(a)(20) and 73.699, figure 8): the
        // signal carries (R-Y) / 1.14 and (B-Y) / 2.03, with the burst at minus B-Y as on the chip, and
        // Y = 0.30 R + 0.59 G + 0.11 B. (The 2001 print of 73.682 shows the last factor as "0.-1"; it is what is
        // left of 1.)
        //
        // The colour strength scales the two colour signals before this step, as the colour knob of a television
        // does: 1 is the chip's own signal, 0 leaves the brightness alone and gives greys.
        //
        // The rasteriser draws with entries 0 to 7 only. The last four are the colours of the text modes:
        // figure 10 gives orange text white high. CHOICE: for the dark green and the dark orange behind the text
        // (MC6847 data sheet, page 18) the data sheets give no voltage; black with the colour signals of green
        // and orange is used.
        private const int YBlack = 720;
        private const int YWhiteLow = 650;
        private const int YWhiteMedium = 540;
        private const int YWhiteHigh = 420;
        private const int ChromaLow = 1000;
        private const int ChromaMiddle = 1500;
        private const int ChromaHigh = 2000;
        private const int ChromaBurst = 1250;
        private const double BurstInTheStandard = 0.2 / 0.925;
        private const double FullLight = 255.0;

        readonly uint[] colors_array = new uint[16];

        // The strength the table is worked out for, and the one asked for. The second becomes the first at the
        // top of a picture, so a picture is never drawn with two strengths.
        double colour_strength = 1.0;
        double requested_colour_strength = 1.0;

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
            BuildColours(colour_strength);
            Reset();
        }

        /// <summary>
        /// How strong the colours are: 1 as the chip gives them, 0 for greys of the same brightness.
        /// </summary>
        /// <remarks>
        /// A new value is used from the top of the next picture on.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The value is below 0 or is not a number.
        /// </exception>
        internal double ColourStrength
        {
            get => System.Threading.Volatile.Read(ref requested_colour_strength);
            set
            {
                if (!(value >= 0.0) || double.IsInfinity(value))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "The colour strength is 0 or more.");
                }
                System.Threading.Volatile.Write(ref requested_colour_strength, value);
            }
        }

        /// <summary>
        /// Works the sixteen colours out for one colour strength. Called when the chip is made and when the
        /// strength has changed, never while a line is drawn.
        /// </summary>
        /// <param name="strength">
        /// The colour strength, 1 for the chip's own signal.
        /// </param>
        void BuildColours(double strength)
        {
            colors_array[0] = DecodeColour(YWhiteMedium, ChromaLow, ChromaLow, strength);        /* GREEN */
            colors_array[1] = DecodeColour(YWhiteHigh, ChromaMiddle, ChromaLow, strength);       /* YELLOW */
            colors_array[2] = DecodeColour(YWhiteLow, ChromaMiddle, ChromaHigh, strength);       /* BLUE */
            colors_array[3] = DecodeColour(YWhiteLow, ChromaHigh, ChromaMiddle, strength);       /* RED */
            colors_array[4] = DecodeColour(YWhiteHigh, ChromaMiddle, ChromaMiddle, strength);    /* BUFF (white) */
            colors_array[5] = DecodeColour(YWhiteMedium, ChromaLow, ChromaMiddle, strength);     /* CYAN */
            colors_array[6] = DecodeColour(YWhiteMedium, ChromaHigh, ChromaHigh, strength);      /* MAGENTA */
            colors_array[7] = DecodeColour(YWhiteMedium, ChromaHigh, ChromaLow, strength);       /* ORANGE */

            colors_array[8] = DecodeColour(YBlack, ChromaMiddle, ChromaMiddle, strength);        /* BLACK */
            colors_array[9] = DecodeColour(YWhiteMedium, ChromaLow, ChromaLow, strength);        /* GREEN */
            colors_array[10] = DecodeColour(YBlack, ChromaMiddle, ChromaMiddle, strength);       /* BLACK */
            colors_array[11] = DecodeColour(YWhiteHigh, ChromaMiddle, ChromaMiddle, strength);   /* BUFF */

            colors_array[12] = DecodeColour(YBlack, ChromaLow, ChromaLow, strength);             /* ALPHANUMERIC DARK GREEN */
            colors_array[13] = DecodeColour(YWhiteMedium, ChromaLow, ChromaLow, strength);       /* ALPHANUMERIC BRIGHT GREEN */
            colors_array[14] = DecodeColour(YBlack, ChromaHigh, ChromaLow, strength);            /* ALPHANUMERIC DARK ORANGE */
            colors_array[15] = DecodeColour(YWhiteHigh, ChromaHigh, ChromaLow, strength);        /* ALPHANUMERIC BRIGHT ORANGE */
            colour_strength = strength;
        }

        /// <summary>
        /// Works one colour out from the voltages on the Y, phase A and phase B pins.
        /// </summary>
        /// <param name="y">
        /// The voltage on Y, in millivolts.
        /// </param>
        /// <param name="phaseA">
        /// The voltage on phase A (R-Y), in millivolts.
        /// </param>
        /// <param name="phaseB">
        /// The voltage on phase B (B-Y), in millivolts.
        /// </param>
        /// <param name="strength">
        /// The colour strength, 1 for the chip's own signal.
        /// </param>
        /// <returns>
        /// The colour as 0xRRGGBB.
        /// </returns>
        private static uint DecodeColour(int y, int phaseA, int phaseB, double strength)
        {
            // All levels are in steps of 1/255 of full light. The brightness is worked out from whole
            // millivolts so that a level that lies exactly between two steps (white low is 59.5) stays there.
            double brightness = (YBlack - y) * FullLight / (YBlack - YWhiteHigh);
            double perMillivolt = strength * FullLight * BurstInTheStandard / (ChromaMiddle - ChromaBurst);
            double redDifference = (phaseA - ChromaMiddle) * perMillivolt * 1.14;
            double blueDifference = (phaseB - ChromaMiddle) * perMillivolt * 2.03;
            double greenDifference = -((0.30 * redDifference) + (0.11 * blueDifference)) / 0.59;

            return (ToByte(brightness + redDifference) << 16)
                | (ToByte(brightness + greenDifference) << 8)
                | ToByte(brightness + blueDifference);
        }

        // A picture tube gives no light below black and none above full drive.
        private static uint ToByte(double level) => (uint)(Math.Clamp(level, 0.0, FullLight) + 0.5);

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
            // A colour strength asked for since the last picture is taken over here.
            double asked = System.Threading.Volatile.Read(ref requested_colour_strength);
            if (asked != colour_strength) BuildColours(asked);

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
