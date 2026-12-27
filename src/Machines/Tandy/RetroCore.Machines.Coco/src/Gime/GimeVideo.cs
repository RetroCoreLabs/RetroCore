//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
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
        // A GIME 6-bit palette value drives both the RGB and the composite video
        // outputs, but the two monitors show very different colours: an RGB monitor
        // maps the 6 bits directly (PaletteToArgb above), while a composite/TV set
        // decodes the value as an NTSC chroma/luma sample — muted, and on a mono /
        // green screen essentially grey. OS-9 / MultiVue desktops were built for the
        // composite look, so this is the default. These are the per-value composite
        // RGB samples transcribed from the reference CoCo3 composite palette; the
        // GIME's gamma curve (1.4 for values 0-39, 1.1 for 40-55, 1.0 for 56-63) is
        // applied once into CompositeArgb.
        private static readonly byte[] CmpRed =
        {
            0, 14, 12, 21, 51, 86, 108, 118,  113, 92, 61, 21, 1, 5, 12, 13,
            50, 29, 49, 86, 119, 158, 179, 192,  186, 165, 133, 94, 23, 16, 23, 25,
            116, 74, 102, 142, 179, 219, 243, 252,  251, 230, 198, 155, 81, 61, 52, 57,
            253, 137, 161, 189, 215, 240, 253, 253,  251, 237, 214, 183, 134, 121, 116, 255
        };
        private static readonly byte[] CmpGreen =
        {
            0, 78, 69, 53, 33, 4, 1, 1,  12, 24, 31, 35, 37, 51, 67, 77,
            50, 149, 141, 123, 103, 77, 55, 39,  35, 43, 53, 63, 100, 119, 137, 148,
            116, 212, 204, 186, 164, 137, 114, 97,  88, 89, 96, 109, 156, 179, 199, 211,
            253, 230, 221, 207, 192, 174, 158, 148,  143, 144, 150, 162, 196, 212, 225, 255
        };
        private static readonly byte[] CmpBlue =
        {
            0, 20, 18, 14, 10, 10, 12, 19,  76, 135, 178, 196, 148, 97, 29, 20,
            50, 38, 36, 32, 28, 25, 24, 78,  143, 207, 248, 249, 228, 174, 99, 46,
            116, 58, 52, 48, 44, 41, 68, 132,  202, 250, 250, 250, 251, 243, 163, 99,
            254, 104, 83, 77, 82, 105, 142, 188,  237, 251, 251, 251, 252, 240, 183, 255
        };

        // Precomputed composite ARGB for each of the 64 palette values.
        private static readonly uint[] CompositeArgb = BuildCompositePalette();

        private static uint[] BuildCompositePalette()
        {
            uint[] table = new uint[64];
            for (int i = 0; i < 64; i++)
            {
                double gamma = i > 55 ? 1.0 : i > 39 ? 1.1 : 1.4;
                int r = (int)(CmpRed[i] * gamma); if (r > 255) r = 255;
                int g = (int)(CmpGreen[i] * gamma); if (g > 255) g = 255;
                int b = (int)(CmpBlue[i] * gamma); if (b > 255) b = 255;
                table[i] = 0xFF000000u | (uint)(r << 16) | (uint)(g << 8) | (uint)b;
            }
            return table;
        }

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

        /// <summary>The GIME video output has no memory-mapped registers of its own — writes are ignored.</summary>
        /// <param name="address">Ignored.</param>
        /// <param name="value">Ignored.</param>
        public override void Write(uint address, byte value) { }
    }
}
