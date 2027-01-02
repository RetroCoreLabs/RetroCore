//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/mame/trs/gime.cpp
//   license:BSD-3-Clause, copyright-holders:Nathan Woods
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Coco.Chips
{
    /// <summary>
    /// CoCo 3 GIME video output — the single display chip for the machine. The
    /// GIME generates two families of video:
    ///  - <b>Legacy</b> (INIT0 COCO bit set): CoCo 1/2-compatible VDG modes. This
    ///    chip delegates those frames to the supplied MC6847 VDG, which already
    ///    renders the SAM-directed video page.
    ///  - <b>Native</b> (COCO bit clear): the GIME's own modes — graphics to
    ///    640×225 with a 16-of-64 palette, and 40/80-column text. This chip
    ///    renders the native graphics modes directly from GIME RAM.
    /// </summary>
    /// <remarks>
    /// Clean-room model from MAME <c>gime.cpp</c>: the $FF99 HRES/CRES fields select
    /// bytes-per-row + bits-per-pixel, $FF9D/$FF9E give the frame base, and the
    /// 16-entry 6-bit palette ($FFB0-$FFBF) maps each pixel to RGB. Native TEXT
    /// modes use the authentic GIME character generator (<see cref="GimeFont"/>) with
    /// the per-cell attribute byte (foreground/background palette index + underline).
    /// </remarks>
    // One face of a part that carries its maker and part number elsewhere: none is stated here.
    // Text of 32, 40 and 80 characters a line, and the graphics modes by their dots and colours: Color Computer 3 Service Manual (Tandy),
    // "Video Resolution".
    [Chip(0,
        Name = "GIME video output",
        Description = "The picture of the Color Computer 3: the modes of the Color Computer 1 and 2 from the MC6847, or the GIME's own graphics and 40 and 80 column text.")]
    public sealed class GimeVideo : DisplayChipBase, IDisplayChip
    {
        // HRES (bits 4:2 of $FF99) → bytes per row.
        private static readonly int[] HresBytesPerRow = { 16, 20, 32, 40, 64, 80, 128, 160 };

        // CRES (bits 1:0 of $FF99) → bits per pixel.
        private static readonly int[] CresBitsPerPixel = { 1, 2, 4, 4 };

        // LPR (bits 2:0 of $FF98) → scanlines per character row (MAME gime.cpp
        // get_lines_per_row, native branch). Index 7 = 0xFFFF ("one row fills the
        // whole screen" — the glitched $x7 mode).
        private static readonly int[] LprLines = { 1, 1, 2, 8, 9, 10, 11, 0xFFFF };

        private readonly Gime _gime;
        private readonly IDisplayChip _legacyDisplay;

        // The authentic GIME hi-res character generator (see GimeFont) drives the
        // native text modes — 128 glyphs, 8 active scanlines each, MSB-first.
        private readonly ushort[] _glyphRows;

        private uint[] _native;
        private int _nativeWidth;
        private int _nativeHeight;

        /// <summary>
        /// Construct the GIME video output.
        /// </summary>
        /// <param name="gime">The GIME whose registers / RAM / palette drive the native render.</param>
        /// <param name="legacyDisplay">The MC6847 VDG that renders CoCo-compatible (legacy) frames.</param>
        public GimeVideo(Gime gime, IDisplayChip legacyDisplay)
            : base(0, 0, "GIME Video")
        {
            _gime = gime;
            _legacyDisplay = legacyDisplay;
            _native = new uint[0];
            _glyphRows = new ushort[GimeFont.Height];

            _capabilities = new DisplayCapabilities
            {
                Width = 256,
                Height = 192,
                ScaleFactor = 2,
                RefreshRate = 60.0,
                ColorDepth = 8,
                DisplayName = "GIME TCC1014",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                RenderingMode = DisplayRenderingMode.Frame,
                CrystalHz = 28_636_360, // CoCo 3 NTSC master (2× the 14.31818 MHz CoCo 1/2 crystal)
            };

            // In the CoCo 1 and 2 modes the picture is the VDG's, and so is its end.
            legacyDisplay.PictureDone += () =>
            {
                if (_gime.LegacyVideo) EndPicture();
            };
        }

        /// <summary>
        /// The GIME's vertical border starts: in its own video modes a picture is done.
        /// </summary>
        /// <remarks>
        /// The picture is only drawn when a host reads it (<see cref="RendersOnBufferRead"/>), so that
        /// says nothing about when it ends. A host lets its frames end with the machine's pictures, for
        /// which it needs this moment.
        /// </remarks>
        internal void VerticalBorder()
        {
            if (!_gime.LegacyVideo) EndPicture();
        }

        private void EndPicture()
        {
            HasFrame();
            RecordFrameRendered();
            VSync();
        }

        /// <summary>
        /// This display builds its frame inside <see cref="GetDisplayBuffer"/>, so hosts must
        /// pull it every frame rather than waiting for a new-frame latch.
        /// </summary>
        /// <remarks>
        /// THIS IS WHY THE CoCo 3 SHOWED A BLACK SCREEN in the Avalonia host (reported
        /// 2026-09-04) while rendering perfectly underneath.
        ///
        /// GimeVideo is a WRAPPER: in legacy mode it hands back the MC6847 VDG's framebuffer,
        /// and the VDG sets ITS OWN new-frame latch. Nothing ever set this object's latch, so
        /// <c>HasNewFrame</c> — inherited from <c>DisplayChipBase</c> — was false on every read.
        /// <c>EmulationEngine.PublishFrame</c> gates on
        /// <c>!RendersOnBufferRead &amp;&amp; !HasNewFrame</c>, so it returned early every single
        /// frame and published nothing at all. The machine was fine; the picture never left it.
        ///
        /// The SDL host was unaffected because its blitter pulls every frame without consulting
        /// the latch — which is exactly how the same class of bug hid on the Mac Classic's
        /// MacVDC before it, as the comment in <c>PublishOne</c> records.
        ///
        /// Declaring the truth is the fix: this chip genuinely renders on buffer read — native
        /// mode calls <c>RenderNative()</c> right here, and legacy mode delegates to a VDG that
        /// renders on its own read.
        /// </remarks>
        public override bool RendersOnBufferRead => true;

        /// <summary>
        /// Pull the current frame. In legacy (CoCo-compat) mode this returns the
        /// VDG's framebuffer and mirrors its capabilities; in native mode it
        /// renders the GIME's own video and returns that buffer.
        /// </summary>
        /// <returns>The active framebuffer (ARGB), or <c>null</c> if unavailable.</returns>
        public override uint[]? GetDisplayBuffer()
        {
            if (_gime.LegacyVideo)
            {
                DisplayCapabilities legacy = _legacyDisplay.Capabilities;
                _capabilities.Width = legacy.Width;
                _capabilities.Height = legacy.Height;
                _displayStats.VideoMode = "Legacy VDG";
                return _legacyDisplay.GetDisplayBuffer();
            }

            RenderNative();
            return _native;
        }

        // ── Native render ────────────────────────────────────────────────────

        private void RenderNative()
        {
            byte modeReg = _gime.VideoModeRegister;
            byte resReg = _gime.VideoResolutionRegister;

            int height = LinesPerField(resReg);
            bool graphics = (modeReg & 0x80) != 0;

            if (graphics)
            {
                int hres = (resReg >> 2) & 0x07;
                int cres = resReg & 0x03;
                int bytesPerRow = HresBytesPerRow[hres];
                int bpp = CresBitsPerPixel[cres];
                int width = bytesPerRow * 8 / bpp;

                EnsureBuffer(width, height);
                RenderGraphics(width, height, bpp, bytesPerRow);
                _displayStats.VideoMode = $"{width}x{height} {(1 << bpp)}-colour graphics";
            }
            else
            {
                int columns = TextColumns(resReg);
                bool attributes = (resReg & 0x01) != 0; // CRES bit 0 enables the attribute byte
                int lprIndex = modeReg & 0x07;
                EnsureBuffer(columns * 8, height);
                RenderText(columns, height, lprIndex, attributes);
                _displayStats.VideoMode = $"{columns}-col text";
            }

            _capabilities.Width = _nativeWidth;
            _capabilities.Height = _nativeHeight;
        }

        private void RenderGraphics(int width, int height, int bpp, int bytesPerRow)
        {
            int baseAddr = _gime.VideoBaseAddress;

            for (int y = 0; y < height; y++)
            {
                int rowAddr = baseAddr + y * bytesPerRow;
                int x = 0;
                int rowStart = y * width;

                for (int b = 0; b < bytesPerRow && x < width; b++)
                {
                    byte data = _gime.ReadPhysical((uint)(rowAddr + b));

                    // Unpack MSB-first into pixels of `bpp` bits each.
                    for (int shift = 8 - bpp; shift >= 0 && x < width; shift -= bpp)
                    {
                        int index = (data >> shift) & ((1 << bpp) - 1);
                        _native[rowStart + x] = ToArgb(_gime.GetPaletteEntry(index));
                        x++;
                    }
                }
            }
        }

        private void RenderText(int columns, int height, int lprIndex, bool attributes)
        {
            // Scan lines per character row (LPR) — MAME gime.cpp's lpr table
            // {1,1,2,8,9,10,11,0xFFFF}; index 7 (0xFFFF) is "infinite", clamped here.
            int cellHeight = LprLines[lprIndex & 0x07];
            if (cellHeight < 1 || cellHeight > height) cellHeight = height;
            if (cellHeight < 1) cellHeight = 1;

            // Underline scan line per MAME gime.cpp emit_gime_text_samples (Sock):
            // LPR 3 → line 7, LPR 4/5 → line 8, LPR 6 → line 9, otherwise none.
            int underlineLine = lprIndex == 3 ? 7
                              : (lprIndex == 4 || lprIndex == 5) ? 8
                              : lprIndex == 6 ? 9 : -1;

            int width = columns * 8;
            int charRows = height / cellHeight;
            int addr = _gime.VideoBaseAddress;
            int fontHeight = GimeFont.Height;

            for (int row = 0; row < charRows; row++)
            {
                for (int col = 0; col < columns; col++)
                {
                    byte ch = _gime.ReadPhysical((uint)addr++);

                    // Default native colours: palette[1] on palette[0]. With the
                    // attribute byte, FG = palette[8 + (attr>>3 & 7)], BG = palette[attr & 7].
                    byte fg = _gime.GetPaletteEntry(1);
                    byte bg = _gime.GetPaletteEntry(0);
                    bool underline = false;
                    if (attributes)
                    {
                        byte attr = _gime.ReadPhysical((uint)addr++);
                        underline = (attr & 0x40) != 0;
                        fg = _gime.GetPaletteEntry(8 + ((attr >> 3) & 0x07));
                        bg = _gime.GetPaletteEntry(attr & 0x07);
                    }

                    uint fgArgb = ToArgb(fg);
                    uint bgArgb = ToArgb(bg);

                    // Fetch the glyph's 8 scanlines. GimeFont masks the code to 7
                    // bits because the GIME repeats $80-$FF as $00-$7F — essential
                    // since OS-9 sets the high bit on the LAST character of every
                    // module name (the name-string terminator).
                    GimeFont.GetGlyphRows(ch, _glyphRows);

                    for (int line = 0; line < cellHeight; line++)
                    {
                        ushort bits = line < fontHeight ? _glyphRows[line] : (ushort)0;
                        // MAME forces the whole scanline ON at the underline row
                        // (only when the attribute byte has the underline bit set).
                        bool underlineRow = underline && line == underlineLine;

                        int y = row * cellHeight + line;
                        if (y >= height) break;
                        int rowStart = y * width + col * 8;
                        for (int c = 0; c < 8; c++)
                        {
                            // 8-wide glyph stored in bits 7-0, leftmost pixel = bit 7
                            // (matches Chips.Terminal's renderer convention).
                            bool on = underlineRow || ((bits >> (7 - c)) & 1) != 0;
                            _native[rowStart + c] = on ? fgArgb : bgArgb;
                        }
                    }
                }
            }
        }

        private void EnsureBuffer(int width, int height)
        {
            if (width < 1) width = 1;
            if (height < 1) height = 1;
            if (_nativeWidth != width || _nativeHeight != height || _native.Length != width * height)
            {
                _native = new uint[width * height];
                _nativeWidth = width;
                _nativeHeight = height;
            }
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        /// <summary>
        /// Convert a 6-bit GIME palette value (0-63) to packed ARGB. Each of R/G/B
        /// is a 2-bit field scaled by 0x55 (MAME gime.cpp): the high bit comes from
        /// the upper triad, the low bit from the lower triad.
        /// </summary>
        /// <param name="color">6-bit palette value.</param>
        /// <returns>Packed 0xFFRRGGBB.</returns>
        public static uint PaletteToArgb(byte color)
        {
            int r = (((color >> 4) & 2) | ((color >> 2) & 1)) * 0x55;
            int g = (((color >> 3) & 2) | ((color >> 1) & 1)) * 0x55;
            int b = (((color >> 2) & 2) | ((color >> 0) & 1)) * 0x55;
            return 0xFF000000u | (uint)(r << 16) | (uint)(g << 8) | (uint)b;
        }

        // ── Composite (TV) monitor palette ───────────────────────────────────
        // The composite output of the GIME, in parts of the step from black to white.
        //
        // What the chip does: bits 5 and 4 of a palette register are the intensity, bits 3 to 0 the phase of the colour
        // carrier (Color Computer 3 service manual, page 17). The chip makes 3.579545 MHz by dividing its 28.63636 MHz
        // crystal by eight (page 36), and eight clocks have sixteen edges, so neighbouring phases are 22.5 degrees apart.
        // Phase 0 has no carrier: $00 is black and $30 is white (page 17).
        //
        // How strong: measured on the photograph of the real signal, waveform 1 on page 64 of the manual. One scan line
        // with the eight colour bars of the old VDG, green $12, yellow $24, blue $0B, red $07, white $3F, cyan $1F,
        // magenta $09 and orange $26, at 0.5 V for 70 dots of the scan. Black is at 562, the sync tip at 610, white at
        // 455, so white is 107 dots (0.76 V) above black. The bars lie between these lines:
        //   intensity 0 (blue, red, magenta)  511 and 580, middle 545.5, 0.154 above black
        //   intensity 1 (green, cyan)         487 and 555, middle 521.0, 0.383
        //   intensity 2 (yellow, orange)      462 and 535, middle 498.5, 0.593
        // The carrier is as strong in all of them: 70 dots from peak to peak on average, 0.327 to each side.
        // CHOICE: no photograph has a colour of intensity 3; its middle is on the straight line through the other three.
        // CHOICE: $10 and $20, greys without a carrier, are a third and two thirds of white.
        private const double LumaAtIntensity0 = 0.157;
        private const double LumaPerIntensity = 0.2195;
        private const double ChromaAmplitude = 35.0 / 107.0;

        // Colour number 63 is white on the real signal too: the white bar of waveform 1 has no carrier. The colour bar
        // program on page 55 of the manual uses it as its white.
        private const int CompositeWhite = 0x3F;

        // Angle of phase 0 on the colour circle, where B-Y is 0 degrees, R-Y is 90 and the colour burst 180. No document
        // gives the place of the burst. CHOICE: of the angles on whole and half steps of 22.5 degrees from the burst this is
        // the one that brings the six coloured bars above nearest to the hues of their names in the FCC standard (yellow
        // 167, red 104, magenta 61, blue -13, cyan -77 and green -119 degrees); the phase runs towards smaller angles.
        // Yellow, red, magenta and cyan come within 5 degrees, green and blue within 27.
        private const double PhaseZeroDegrees = 258.75;
        private const double DegreesPerPhase = 22.5;

        // The FCC colour standard (47 CFR 73.682(a)(20)): the I axis is 33 degrees from R-Y and the Q axis 33 degrees from
        // B-Y, and a receiver gets red, green and blue back with the inverse of the Y, I, Q matrix.
        private const double IqAxisDegrees = 33.0;

        private static readonly uint[] CompositeArgb = BuildCompositePalette();

        // Decodes the signal of each of the 64 colours as a television does. The black level of this output is the blanking
        // level (waveform 1 shows no step between them), so no pedestal is taken off.
        private static uint[] BuildCompositePalette()
        {
            uint[] palette = new uint[64];
            for (int color = 0; color < palette.Length; color++)
            {
                int intensity = color >> 4;
                int phase = color & 0x0F;
                double y;
                double chroma;
                if (phase == 0 || color == CompositeWhite)
                {
                    y = intensity / 3.0;
                    chroma = 0.0;
                }
                else
                {
                    y = LumaAtIntensity0 + (intensity * LumaPerIntensity);
                    chroma = ChromaAmplitude;
                }

                double angle = (PhaseZeroDegrees - (phase * DegreesPerPhase) - IqAxisDegrees) * (System.Math.PI / 180.0);
                double i = chroma * System.Math.Sin(angle);
                double q = chroma * System.Math.Cos(angle);

                uint red = ToByte(y + (0.956 * i) + (0.621 * q));
                uint green = ToByte(y - (0.272 * i) - (0.647 * q));
                uint blue = ToByte(y - (1.106 * i) + (1.703 * q));
                palette[color] = 0xFF000000u | (red << 16) | (green << 8) | blue;
            }
            return palette;
        }

        // A picture tube gives no light below black and none above full drive.
        private static uint ToByte(double level) => (uint)((System.Math.Clamp(level, 0.0, 1.0) * 255.0) + 0.5);

        /// <summary>
        /// <c>true</c> (default) to render through the composite/TV-monitor palette
        /// (muted, grey-ish — what a CoCo 3 on a television shows, which is what the
        /// OS-9 / MultiVue desktop was designed for); <c>false</c> for direct
        /// RGB-monitor colours. Long-term this should follow the OS-9 <c>SS.Montr</c>
        /// monitor-type call.
        /// </summary>
        public bool CompositeMonitor { get; set; } = true;

        /// <summary>
        /// Map a 6-bit GIME palette value to ARGB for the active monitor type
        /// (<see cref="CompositeMonitor"/>).
        /// </summary>
        /// <param name="color">6-bit palette value (0-63).</param>
        /// <returns>Packed 0xFFRRGGBB.</returns>
        private uint ToArgb(byte color)
            => CompositeMonitor ? CompositeArgb[color & 0x3F] : PaletteToArgb(color);

        // LPF (bits 6:5 of $FF99) → visible body lines.
        private static int LinesPerField(byte resReg)
        {
            switch ((resReg >> 5) & 0x03)
            {
                case 0: return 192;
                case 1: return 200;
                case 2: return 225; // "infinite" — cap at the tallest real geometry
                default: return 225;
            }
        }

        // Text columns from the $FF99 HRES field (gime.cpp text decode).
        private static int TextColumns(byte resReg)
        {
            switch ((resReg >> 2) & 0x07)
            {
                case 0: return 32;
                case 1: return 40;
                case 4: return 64;
                case 5: return 80;
                default: return 40;
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            ResetVideoChip();
        }

        /// <summary>The GIME video output has no memory-mapped registers of its own (they live on the GimeRegisters facet) — reads return 0.</summary>
        /// <param name="address">Ignored.</param>
        /// <returns>Always 0.</returns>
        public override byte Read(uint address) => 0;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => Read(address);

        /// <summary>The GIME video output has no memory-mapped registers of its own — writes are ignored.</summary>
        /// <param name="address">Ignored.</param>
        /// <param name="value">Ignored.</param>
        public override void Write(uint address, byte value) { }
    }
}
