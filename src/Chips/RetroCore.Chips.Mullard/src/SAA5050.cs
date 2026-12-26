//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Terminal.FontBitmaps;

namespace RetroCore.Chips.Mullard
{
    /// <summary>Named delegate the SAA5050 uses to fetch a teletext screen byte from the host's display RAM.</summary>
    /// <param name="offset">Linear cell offset 0..999 (row * 40 + column).</param>
    /// <param name="value">The byte the host places on the data lines — the teletext character / control code.</param>
    public delegate void TeletextMemoryRead(ushort offset, ref byte value);

    /// <summary>
    /// Mullard / Philips SAA5050 Teletext Character Generator — the chip that turns
    /// the BBC Micro's MODE 7 screen RAM into pixels.
    /// </summary>
    /// <remarks>
    /// The display is a 40 x 25 grid of 7-bit codes. Codes 0x20-0x7F are
    /// displayable (alphanumeric glyphs, or 2x3 block mosaics in graphics mode);
    /// codes 0x00-0x1F are control codes that change the rendering attributes for
    /// the rest of the row (colour, flash, graphics mode, double height, conceal,
    /// hold graphics, background). Each row starts in white alphanumerics on a
    /// black background.
    ///
    /// Control-code timing follows the teletext spec:
    ///  - most codes are "set-after" — the control cell itself shows a space (or
    ///    the held mosaic) and the new attribute applies from the NEXT cell.
    ///  - conceal, black-background, new-background and hold-graphics are "set-at" —
    ///    they affect the control cell itself.
    ///
    /// This is a clean-room reimplementation of the teletext LOGIC (control parsing,
    /// the 2x3 mosaic decode, separated/contiguous graphics, hold graphics, the 8
    /// teletext colours), cross-checked against MAME saa5050.cpp — no code or ROM
    /// copied. The alphanumeric GLYPH SHAPES come from the public-domain
    /// <see cref="FontBedstead"/> — a faithful SAA5050 reproduction that already bakes
    /// in the chip's diagonal character-rounding — so the letters look like real
    /// rounded MODE 7 teletext rather than the earlier blocky placeholder font.
    ///
    /// Rendering: each character cell is 16 x 20 pixels, so the framebuffer is
    /// 640 x 500 (40*16 x 25*20). The host feeds the chip its screen RAM either by
    /// pushing a 1000-byte buffer to <see cref="RenderFromBuffer"/> or by wiring
    /// <see cref="OnReadMemory"/> and calling <see cref="RenderFrame"/> (the MC6847
    /// pattern — the chip has no address bus of its own).
    ///
    /// Double-height codes (0x0C/0x0D) are modelled: a row using double-height shows
    /// the glyph top halves and the row below shows the bottom halves (its plain cells
    /// blanked), via the cross-row walk in <see cref="RenderFromBuffer"/>.
    ///
    /// v1 limitations (documented, not on the MODE 7 sign-on path):
    ///  - the SAA5050 character-rounding (diagonal smoothing of its 5x9 ROM) is
    ///    pre-baked into the <see cref="FontBedstead"/> glyph shapes rather than
    ///    computed at runtime; the 12-wide glyphs are centred in the 16-wide cell.
    /// </remarks>
    [Chip(6_000_000,
        Name = "SAA5050",
        Description = "Teletext Character Generator — 40x25 MODE 7 video (alphanumerics + 2x3 block mosaics, 8 colours)",
        Manufacturer = "Mullard",
        PartNumber = "SAA5050",
        Year = 1980)]
    public sealed class SAA5050 : DisplayChipBase, IDisplayChip
    {
        /// <summary>Teletext grid dimensions.</summary>
        public const int Columns = 40;

        /// <summary>Teletext grid dimensions.</summary>
        public const int Rows = 25;

        /// <summary>Character cell size in framebuffer pixels.</summary>
        public const int CellWidth = 16;

        /// <summary>Character cell size in framebuffer pixels.</summary>
        public const int CellHeight = 20;

        /// <summary>Framebuffer width (Columns * CellWidth).</summary>
        public const int FramebufferWidth = Columns * CellWidth;     // 640

        /// <summary>Framebuffer height (Rows * CellHeight).</summary>
        public const int FramebufferHeight = Rows * CellHeight;      // 500

        // The 8 teletext colours, indexed by a 3-bit value (bit0 = red, bit1 = green,
        // bit2 = blue). Each component is fully on or fully off. ARGB 0xAARRGGBB.
        private static readonly uint[] Palette =
        {
            0xFF000000, // 0 black
            0xFFFF0000, // 1 red
            0xFF00FF00, // 2 green
            0xFFFFFF00, // 3 yellow
            0xFF0000FF, // 4 blue
            0xFFFF00FF, // 5 magenta
            0xFF00FFFF, // 6 cyan
            0xFFFFFFFF, // 7 white
        };

        private readonly FontBedstead _font = new FontBedstead();
        private readonly ushort[] _glyphRows = new ushort[20];
        private readonly byte[] _screenScratch = new byte[Columns * Rows];

        private bool _flashOn = true;       // current flash phase (visible)
        private int _frameCounter;

        // Double-height (MODE 7 codes 0x0C/0x0D) cross-row state, walked top-to-bottom
        // each frame: a row that uses a double-height code shows the glyph TOP halves
        // and flags the row below to show the BOTTOM halves (where the matching cells
        // repeat the double-height code). Both reset at the top of RenderFromBuffer.
        private bool _currentRowBottomHalf; // this row renders the bottom halves
        private bool _nextRowBottomHalf;    // the row below should render bottom halves

        /// <summary>Fires once per cell while the chip walks the 40x25 grid, asking the host for that cell's screen byte.</summary>
        public event TeletextMemoryRead? OnReadMemory;

        /// <summary>
        /// Construct the SAA5050. Like the MC6847 VDG, the chip is not on the CPU's
        /// memory bus — the <paramref name="startAddress"/> / <paramref name="length"/>
        /// parameters only satisfy <see cref="IMemoryDevice"/> for uniform attachment;
        /// display bytes flow in through <see cref="OnReadMemory"/> /
        /// <see cref="RenderFromBuffer"/>.
        /// </summary>
        /// <param name="startAddress">Dummy base address — use 0.</param>
        /// <param name="length">Dummy region length — use 0.</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public SAA5050(uint startAddress = 0, uint length = 0, string name = "SAA5050")
            : base(startAddress, length, name)
        {
            _capabilities = new DisplayCapabilities
            {
                Width = FramebufferWidth,
                Height = FramebufferHeight,
                ScaleFactor = 1,
                RefreshRate = 50.0,
                ColorDepth = 3,
                DisplayName = "SAA5050 Teletext",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                RenderingMode = DisplayRenderingMode.Frame,
                VideoMode = "MODE 7 Teletext 40x25",
                // The SAA5050 is a single-mode device (teletext); surfaced by video.info.
                SupportedVideoModes = new[] { "Teletext 40x25 (BBC MODE 7)" },
                // BBC teletext dot clock — the SAA5050 runs from the 6 MHz crystal.
                CrystalHz = 6_000_000,
            };

            _displayBuffer = new uint[FramebufferWidth * FramebufferHeight];
            Reset();
        }

        /// <summary>
        /// Current flash phase. True = flashing characters are visible this frame.
        /// Settable so a host can drive the phase from its own timer and tests can
        /// pin it deterministically. <see cref="RenderFrame"/> advances it
        /// automatically; <see cref="RenderFromBuffer"/> leaves it unchanged.
        /// </summary>
        public bool FlashVisible
        {
            get => _flashOn;
            set => _flashOn = value;
        }

        // ── Rendering entry points ───────────────────────────────────────────────

        /// <summary>
        /// Reads the 40 x 25 screen as text, through <see cref="OnReadMemory"/> as
        /// <see cref="RenderFrame"/> does. A debug read: the flash phase and the picture do not
        /// change.
        /// </summary>
        /// <returns>
        /// 25 rows of 40 characters. A control code (00h-1Fh) shows as a space, as on the screen.
        /// After a graphics colour code (11h-17h) the codes 20h-3Fh and 60h-7Fh are mosaics and
        /// read as '?'; 40h-5Fh stay letters. The codes whose SAA5050 glyph is not the ASCII
        /// character (23h, 5Bh-60h, 7Bh-7Fh) read as '?'.
        /// </returns>
        public string[] ReadTextScreen()
        {
            string[] rows = new string[Rows];
            Span<char> line = stackalloc char[Columns];
            for (int row = 0; row < Rows; row++)
            {
                bool graphics = false;   // each row starts in alphanumerics
                for (int col = 0; col < Columns; col++)
                {
                    byte v = 0x20;
                    OnReadMemory?.Invoke((ushort)(row * Columns + col), ref v);
                    int code = v & 0x7F;
                    if (code < 0x20)
                    {
                        line[col] = ' ';
                        if (code >= 0x01 && code <= 0x07) graphics = false;
                        else if (code >= 0x11 && code <= 0x17) graphics = true;
                        continue;
                    }
                    line[col] = TextCodeToChar(code, graphics);
                }
                rows[row] = new string(line);
            }
            return rows;
        }

        /// <summary>
        /// Render one teletext frame by pulling the 40x25 screen bytes from the host
        /// through <see cref="OnReadMemory"/>, then drawing them into the framebuffer.
        /// Also advances the flash phase and raises the frame / VSYNC signals.
        /// </summary>
        public void RenderFrame()
        {
            for (int i = 0; i < _screenScratch.Length; i++)
            {
                byte v = 0x20;
                OnReadMemory?.Invoke((ushort)i, ref v);
                _screenScratch[i] = v;
            }

            // Advance the flash phase. The SAA5050 flashes at ~1 Hz with roughly a 3:1
            // on:off ratio (~0.75 s visible, ~0.25 s blank). At 50 fields/sec that is
            // 37 fields on, 13 off — matching BeebEm's MODE7ONFIELDS / MODE7OFFFIELDS.
            _frameCounter++;
            _flashOn = (_frameCounter % 50) < 37;

            RenderFromBuffer(_screenScratch);
        }

        /// <summary>
        /// Render a full teletext frame directly from a caller-supplied screen buffer
        /// (row-major, 40*25 = 1000 bytes). Does not change the flash phase, so tests
        /// and hosts that drive flash themselves get deterministic output.
        /// </summary>
        /// <param name="screen">At least <see cref="Columns"/> * <see cref="Rows"/> bytes of teletext codes.</param>
        public void RenderFromBuffer(ReadOnlySpan<byte> screen)
        {
            if (screen.Length < Columns * Rows)
                throw new ArgumentException($"Teletext screen needs at least {Columns * Rows} bytes", nameof(screen));

            // Double-height spans two rows, so walk top-to-bottom carrying the
            // bottom-half flag from each row to the next.
            _currentRowBottomHalf = false;
            _nextRowBottomHalf = false;
            for (int row = 0; row < Rows; row++)
            {
                _nextRowBottomHalf = false;
                RenderRow(row, screen);
                _currentRowBottomHalf = _nextRowBottomHalf;
            }

            RecordFrameRendered();
            HasFrame(true);
            VSync(true);
            VSync(false);
        }

        // ── MemoryBase (the chip is not on the CPU bus) ──────────────────────────

        /// <summary>The SAA5050 has no CPU-readable registers — bus reads return 0.</summary>
        public override byte Read(uint address) => 0;

        /// <summary>The SAA5050 has no CPU-writable registers — bus writes are ignored.</summary>
        public override void Write(uint address, byte value) { }

        // ── ChipBase ─────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            ResetVideoChip();
            _flashOn = true;
            _frameCounter = 0;
            if (_displayBuffer != null)
                Array.Clear(_displayBuffer, 0, _displayBuffer.Length);
        }

        // ── Per-row teletext state machine ───────────────────────────────────────

        /// <summary>Render one 40-character teletext row, running the control-code attribute state machine left to right.</summary>
        // One displayable code (20h-7Fh) as a character (see ReadTextScreen).
        private static char TextCodeToChar(int code, bool graphics)
        {
            if (graphics && (code & 0x20) != 0) return '?';                 // a mosaic
            if (code == 0x23 || (code >= 0x5B && code <= 0x60) || code >= 0x7B) return '?';
            return (char)code;
        }

        private void RenderRow(int row, ReadOnlySpan<byte> screen)
        {
            // Row attributes — reset to the teletext defaults at the start of each row.
            int fg = 7;                 // white
            int bg = 0;                 // black
            bool graphics = false;
            bool separated = false;
            bool flash = false;
            bool conceal = false;
            bool hold = false;
            bool doubleHeight = false;  // MODE 7 double-height attribute (set-after, resets each row)
            int held = 0x20;            // last mosaic code drawn, for hold-graphics
            bool heldSeparated = false; // separated state captured with the held mosaic

            for (int col = 0; col < Columns; col++)
            {
                int code = screen[row * Columns + col] & 0x7F;   // SAA5050 sees only 7 bits

                int drawCode;
                bool drawGraphics;
                bool drawSeparated = separated;
                int cellFg = fg;
                bool cellConceal = conceal;
                bool cellFlash = flash;
                bool cellDoubleHeight = doubleHeight;   // set-after: this cell uses the pre-code value

                if (code < 0x20)
                {
                    // ── control code ──
                    // SET-AT: these affect the control cell itself.
                    switch (code)
                    {
                        case 0x18: conceal = true; cellConceal = true; break;   // Conceal
                        case 0x1C: bg = 0; break;                               // Black background
                        case 0x1D: bg = fg; break;                              // New background = current fg
                        case 0x1E: hold = true; break;                          // Hold graphics
                    }

                    // The control cell shows the held mosaic (if holding in graphics
                    // mode), otherwise a blank space.
                    if (hold && graphics)
                    {
                        drawCode = held;
                        drawGraphics = true;
                        drawSeparated = heldSeparated;
                    }
                    else
                    {
                        drawCode = 0x20;
                        drawGraphics = false;
                    }

                    // The held mosaic clears to a space whenever a control code is
                    // processed while NOT holding (the SAA5050 behaviour, cross-checked
                    // against BeebEm Video.cpp) — so a later Hold cannot resurrect a
                    // mosaic from before the control code. The Hold code itself (0x1E)
                    // is excluded.
                    if (!hold && code != 0x1E)
                    {
                        held = 0x20;
                    }

                    // SET-AFTER: these apply from the NEXT cell onward.
                    switch (code)
                    {
                        case 0x01: case 0x02: case 0x03: case 0x04:
                        case 0x05: case 0x06: case 0x07:
                            fg = code; graphics = false; held = 0x20; break;    // alpha colour (also clears the held mosaic)
                        case 0x08: flash = true; break;                         // Flash
                        case 0x09: flash = false; break;                        // Steady
                        case 0x11: case 0x12: case 0x13: case 0x14:
                        case 0x15: case 0x16: case 0x17:
                            fg = code & 0x07; graphics = true; break;           // graphics colour
                        case 0x19: separated = false; break;                    // contiguous graphics
                        case 0x1A: separated = true; break;                     // separated graphics
                        case 0x1F: hold = false; break;                         // release graphics

                        case 0x0C: doubleHeight = false; break;                 // Normal height
                        case 0x0D:                                              // Double height
                            doubleHeight = true;
                            // The first double-height row of a pair flags the next row
                            // to draw the bottom halves; a double-height code on the
                            // bottom row itself does not chain a third row.
                            if (!_currentRowBottomHalf) _nextRowBottomHalf = true;
                            break;
                    }
                }
                else
                {
                    // ── displayable code ──
                    // In graphics mode, codes with bit 5 set are mosaics; capitals
                    // (0x40-0x5F, bit 5 clear) stay alphanumeric.
                    if (graphics && (code & 0x20) != 0)
                    {
                        held = code;
                        heldSeparated = separated;
                        drawCode = code;
                        drawGraphics = true;
                        drawSeparated = separated;
                    }
                    else
                    {
                        drawCode = code;
                        drawGraphics = false;
                    }
                }

                // On a bottom-half row, only cells that repeat the double-height code
                // show (their lower halves); every other cell on that row is blanked.
                if (_currentRowBottomHalf && !cellDoubleHeight)
                {
                    drawCode = 0x20;
                    drawGraphics = false;
                }

                uint fgColor = Palette[cellFg & 0x07];
                uint bgColor = Palette[bg & 0x07];
                if (cellConceal) fgColor = bgColor;                 // conceal: hide foreground
                if (cellFlash && !_flashOn) fgColor = bgColor;      // flash: hidden this phase

                if (drawGraphics)
                    RenderMosaic(row, col, drawCode, drawSeparated, fgColor, bgColor, cellDoubleHeight, _currentRowBottomHalf);
                else
                    RenderAlpha(row, col, drawCode, fgColor, bgColor, cellDoubleHeight, _currentRowBottomHalf);
            }
        }

        /// <summary>
        /// Render an alphanumeric glyph (16x20) from the Bedstead teletext font into one
        /// cell. When <paramref name="doubleHeight"/> is set, the glyph's top half
        /// (rows 0..9) or bottom half (rows 10..19, selected by <paramref name="bottomHalf"/>)
        /// is stretched to fill the whole 20-row cell.
        /// </summary>
        private void RenderAlpha(int row, int col, int code, uint fg, uint bg, bool doubleHeight, bool bottomHalf)
        {
            int written = _font.GetFontBitsInto((ushort)code, 0, _glyphRows);
            int baseX = col * CellWidth;
            int baseY = row * CellHeight;

            for (int y = 0; y < CellHeight; y++)
            {
                // Double height: two output scanlines share one source scanline.
                int sy = doubleHeight ? (bottomHalf ? 10 : 0) + (y >> 1) : y;
                ushort bits = written != 0 ? _glyphRows[sy] : (ushort)0;
                int rowBase = (baseY + y) * FramebufferWidth + baseX;
                for (int x = 0; x < CellWidth; x++)
                {
                    bool on = (bits & (0x8000 >> x)) != 0;
                    _displayBuffer![rowBase + x] = on ? fg : bg;
                }
            }
        }

        /// <summary>
        /// Render a 2x3 block mosaic into one cell. The 6 data bits map to the six
        /// sub-cells (bit0 top-left, bit1 top-right, bit2 mid-left, bit3 mid-right,
        /// bit4 bottom-left, bit6 bottom-right; bit5 is unused). In separated mode a
        /// one-pixel gap is left on the right and bottom edge of every block.
        /// </summary>
        private void RenderMosaic(int row, int col, int code, bool separated, uint fg, uint bg, bool doubleHeight, bool bottomHalf)
        {
            int baseX = col * CellWidth;
            int baseY = row * CellHeight;

            // Vertical band boundaries (top / middle / bottom of the 20-row cell).
            const int Band0End = 6;     // top    rows 0..6
            const int Band1End = 13;    // middle rows 7..13
            const int Band2End = 19;    // bottom rows 14..19
            const int LeftEnd = 7;      // left  cols 0..7
            const int RightEnd = 15;    // right cols 8..15

            for (int y = 0; y < CellHeight; y++)
            {
                // Double height stretches the top or bottom half of the cell across all
                // 20 output rows, so the block bands are chosen from the source row.
                int ey = doubleHeight ? (bottomHalf ? 10 : 0) + (y >> 1) : y;

                int band; int yEnd;
                if (ey <= Band0End) { band = 0; yEnd = Band0End; }
                else if (ey <= Band1End) { band = 1; yEnd = Band1End; }
                else { band = 2; yEnd = Band2End; }

                int rowBase = (baseY + y) * FramebufferWidth + baseX;

                for (int x = 0; x < CellWidth; x++)
                {
                    bool leftCol = x <= LeftEnd;
                    int xEnd = leftCol ? LeftEnd : RightEnd;

                    int bit = band == 0 ? (leftCol ? 0 : 1)
                            : band == 1 ? (leftCol ? 2 : 3)
                                        : (leftCol ? 4 : 6);

                    bool on = (code & (1 << bit)) != 0;
                    if (separated && (x == xEnd || ey == yEnd))
                        on = false;     // gap between separated blocks

                    _displayBuffer![rowBase + x] = on ? fg : bg;
                }
            }
        }
    }
}
