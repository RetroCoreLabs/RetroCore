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
    /// Control-code timing follows ETS 300 706, table 26. The place of a control code shows a
    /// space, or the held mosaic:
    ///  - "set-at", from the code's own place on: steady, normal height, conceal, contiguous and
    ///    separated graphics, black background, new background, hold graphics.
    ///  - "set-after", from the NEXT place on: the colours, flash, double height, release graphics.
    ///
    /// The alphanumeric GLYPH SHAPES come from the public-domain <see cref="FontBedstead"/>,
    /// which has the chip's diagonal character-rounding in its shapes.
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
    /// The 12-wide glyphs are centred in the 16-wide cell.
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
        // The flash oscillator runs at 0.75 Hz, three parts of its time on and one off, and counts the pictures
        // (SAA5050 data sheet, "Flash oscillator"). At 50 pictures a second 67 are the nearest whole number to
        // one turn, and 50 of them come nearest to three quarters.
        private const int FlashCyclePictures = 67;
        private const int FlashOnPictures = 50;
        private int _frameCounter;          // pictures since the start of the turn

        // The codes the chip acts on (SAA5050 data sheet, table 1). 01h-07h and 11h-17h set the colour.
        private const int FirstDisplayCode = 0x20;
        private const int CodeFlash = 0x08;
        private const int CodeSteady = 0x09;
        private const int CodeNormalHeight = 0x0C;
        private const int CodeDoubleHeight = 0x0D;
        private const int CodeConceal = 0x18;
        private const int CodeContiguousGraphics = 0x19;
        private const int CodeSeparatedGraphics = 0x1A;
        private const int CodeBlackBackground = 0x1C;
        private const int CodeNewBackground = 0x1D;
        private const int CodeHoldGraphics = 0x1E;
        private const int CodeReleaseGraphics = 0x1F;

        // Colour numbers in Palette.
        private const int Black = 0;
        private const int White = 7;

        // What stands in force at one place of a row.
        private struct RowState
        {
            public int Foreground;
            public int Background;
            public bool Graphics;
            public bool Separated;
            public bool Flash;
            public bool Concealed;
            public bool DoubleHeight;
            public bool Hold;
            public int HeldCode;            // the graphics character shown for control codes while Hold is on
            public bool HeldSeparated;      // the form it had when it was first shown
        }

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

            _flashOn = _frameCounter < FlashOnPictures;
            if (++_frameCounter == FlashCyclePictures) _frameCounter = 0;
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

            // The row below one with double height shows the lower halves, whatever its own codes say, and the row
            // after that starts afresh (BBC Master Reference Manual Part 1, section E.5).
            bool lowerHalves = false;
            for (int row = 0; row < Rows; row++)
            {
                bool doubleHeight = RenderRow(screen.Slice(row * Columns, Columns), row, lowerHalves);
                lowerHalves = doubleHeight && !lowerHalves;
            }

            RecordFrameRendered();
            HasFrame(true);
            VSync(true);
            VSync(false);
        }

        // ── MemoryBase (the chip is not on the CPU bus) ──────────────────────────

        /// <summary>The SAA5050 has no CPU-readable registers — bus reads return 0.</summary>
        public override byte Read(uint address) => 0;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => Read(address);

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

        // One displayable code (20h-7Fh) as a character (see ReadTextScreen).
        private static char TextCodeToChar(int code, bool graphics)
        {
            if (graphics && (code & 0x20) != 0) return '?';                 // a mosaic
            if (code == 0x23 || (code >= 0x5B && code <= 0x60) || code >= 0x7B) return '?';
            return (char)code;
        }

        /// <summary>
        /// Draws one row of 40 characters and carries out its control codes from left to right.
        /// </summary>
        /// <remarks>
        /// ETS 300 706, table 26, says for each code whether it works from its own place ("set-at") or from the
        /// next one ("set-after"). Every row starts with white steady letters of normal height on black.
        /// </remarks>
        /// <param name="codes">The 40 codes; bit 7 does not reach the chip.</param>
        /// <param name="row">Which row of the screen, 0 to 24.</param>
        /// <param name="lowerHalves">The row shows the lower halves of double-height characters.</param>
        /// <returns>True when the row has the code for double height.</returns>
        private bool RenderRow(ReadOnlySpan<byte> codes, int row, bool lowerHalves)
        {
            RowState state = new RowState { Foreground = White, Background = Black, HeldCode = FirstDisplayCode };
            bool hasDoubleHeight = false;

            for (int col = 0; col < codes.Length; col++)
            {
                int code = codes[col] & 0x7F;
                if (code >= FirstDisplayCode)
                {
                    bool block = state.Graphics && (code & 0x20) != 0;    // 40h-5Fh stay letters
                    if (block)
                    {
                        state.HeldCode = code;
                        state.HeldSeparated = state.Separated;
                    }
                    RenderCell(row, col, code, block, state.Separated, in state, lowerHalves);
                    continue;
                }

                ApplySetAt(code, ref state);
                bool held = state.Hold && state.Graphics;
                RenderCell(row, col, held ? state.HeldCode : FirstDisplayCode, held, state.HeldSeparated, in state, lowerHalves);
                ApplySetAfter(code, ref state);
                hasDoubleHeight |= code == CodeDoubleHeight;
            }
            return hasDoubleHeight;
        }

        // The codes that work from their own place on.
        private static void ApplySetAt(int code, ref RowState state)
        {
            switch (code)
            {
                case CodeSteady: state.Flash = false; break;
                case CodeNormalHeight: SetHeight(false, ref state); break;
                case CodeConceal: state.Concealed = true; break;
                case CodeContiguousGraphics: state.Separated = false; break;
                case CodeSeparatedGraphics: state.Separated = true; break;
                case CodeBlackBackground: state.Background = Black; break;
                case CodeNewBackground: state.Background = state.Foreground; break;
                case CodeHoldGraphics: state.Hold = true; break;
            }
        }

        // The codes that work from the next place on.
        private static void ApplySetAfter(int code, ref RowState state)
        {
            switch (code)
            {
                case CodeFlash: state.Flash = true; break;
                case CodeDoubleHeight: SetHeight(true, ref state); break;
                case CodeReleaseGraphics: state.Hold = false; break;
                default:
                    // Red, green and blue are bits 0, 1 and 2; bit 4 chooses between letters and graphics.
                    if ((code & 0x08) != 0 || (code & 0x07) == 0) break;
                    bool graphics = (code & 0x10) != 0;
                    if (graphics != state.Graphics) state.HeldCode = FirstDisplayCode;
                    state.Graphics = graphics;
                    state.Foreground = code & 0x07;
                    state.Concealed = false;
                    break;
            }
        }

        // A real change of height makes the held character a space; the same height again does not (ETS 300 706,
        // table 26, "Hold Mosaics").
        private static void SetHeight(bool doubleHeight, ref RowState state)
        {
            if (state.DoubleHeight != doubleHeight) state.HeldCode = FirstDisplayCode;
            state.DoubleHeight = doubleHeight;
        }

        // Draws one place of the screen. A hidden character shows as a space in the background colour.
        private void RenderCell(int row, int col, int code, bool block, bool separated, in RowState state, bool lowerHalves)
        {
            uint foreground = Palette[state.Foreground];
            uint background = Palette[state.Background];
            if (state.Concealed || (state.Flash && !_flashOn) || (lowerHalves && !state.DoubleHeight))
            {
                code = FirstDisplayCode;
                block = false;
            }

            if (block) RenderMosaic(row, col, code, separated, foreground, background, state.DoubleHeight, lowerHalves);
            else RenderAlpha(row, col, code, foreground, background, state.DoubleHeight, lowerHalves);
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
            // The blocks are 3, 4 and 3 lines high (SAA5050 data sheet, Fig. 3), two rows to a line.
            const int Band0End = 5;     // top    rows 0..5
            const int Band1End = 13;    // middle rows 6..13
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
