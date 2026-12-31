//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Chips.Mullard.Tests
{
    /// <summary>
    /// Tests for the SAA5050 teletext character generator: the alphanumeric glyph
    /// path (reused VT100 font), the control-code attribute state machine (set-at vs
    /// set-after colour / conceal), 7-bit code masking, the 2x3 block mosaics
    /// (contiguous + separated), hold-graphics, and the OnReadMemory pull path.
    /// </summary>
    [TestFixture]
    public class SAA5050Tests
    {
        private const uint White = 0xFFFFFFFF;
        private const uint Black = 0xFF000000;
        private const uint Green = 0xFF00FF00;

        private SAA5050 _saa = null!;

        [SetUp]
        public void SetUp()
        {
            _saa = new SAA5050();
        }

        /// <summary>Build a 1000-byte teletext screen full of spaces, then apply (col,row,code) overrides on row 0.</summary>
        private static byte[] Screen(params (int col, byte code)[] cells)
        {
            byte[] s = new byte[SAA5050.Columns * SAA5050.Rows];
            for (int i = 0; i < s.Length; i++) s[i] = 0x20;
            foreach ((int col, byte code) in cells) s[col] = code;
            return s;
        }

        /// <summary>Read a framebuffer pixel within cell (cellCol,cellRow) at local pixel (x,y).</summary>
        private uint Pixel(int cellCol, int cellRow, int x, int y)
        {
            uint[] fb = _saa.GetDisplayBuffer()!;
            int px = cellCol * SAA5050.CellWidth + x;
            int py = cellRow * SAA5050.CellHeight + y;
            return fb[py * SAA5050.FramebufferWidth + px];
        }

        /// <summary>True if any pixel in cell (cellCol,cellRow) equals <paramref name="colour"/>.</summary>
        private bool CellHasColour(int cellCol, int cellRow, uint colour)
        {
            for (int y = 0; y < SAA5050.CellHeight; y++)
                for (int x = 0; x < SAA5050.CellWidth; x++)
                    if (Pixel(cellCol, cellRow, x, y) == colour) return true;
            return false;
        }

        /// <summary>True if any pixel in local row <paramref name="localY"/> of cell (cellCol,cellRow) equals <paramref name="colour"/>.</summary>
        private bool RowHasColour(int cellCol, int cellRow, int localY, uint colour)
        {
            for (int x = 0; x < SAA5050.CellWidth; x++)
                if (Pixel(cellCol, cellRow, x, localY) == colour) return true;
            return false;
        }

        /// <summary>Build a 1000-byte teletext screen of spaces, applying (row,col,code) overrides anywhere.</summary>
        private static byte[] ScreenGrid(params (int row, int col, byte code)[] cells)
        {
            byte[] s = new byte[SAA5050.Columns * SAA5050.Rows];
            for (int i = 0; i < s.Length; i++) s[i] = 0x20;
            for (int i = 0; i < cells.Length; i++) s[cells[i].row * SAA5050.Columns + cells[i].col] = cells[i].code;
            return s;
        }

        // ── Geometry ─────────────────────────────────────────────────────────────

        [Test]
        public void Capabilities_AndBuffer_AreTeletextSized()
        {
            Assert.That(SAA5050.FramebufferWidth, Is.EqualTo(640));
            Assert.That(SAA5050.FramebufferHeight, Is.EqualTo(500));
            Assert.That(_saa.GetDisplayBuffer()!.Length, Is.EqualTo(640 * 500));
            Assert.That(_saa.Capabilities.Width, Is.EqualTo(640));
            Assert.That(_saa.Capabilities.Height, Is.EqualTo(500));
        }

        // ── Alphanumerics ────────────────────────────────────────────────────────

        [Test]
        public void Spaces_RenderAllBackgroundBlack()
        {
            _saa.RenderFromBuffer(Screen());
            for (int y = 0; y < SAA5050.CellHeight; y++)
                for (int x = 0; x < SAA5050.CellWidth; x++)
                    Assert.That(Pixel(0, 0, x, y), Is.EqualTo(Black));
        }

        [Test]
        public void PrintableChar_RendersWhiteForegroundOnBlack_ByDefault()
        {
            _saa.RenderFromBuffer(Screen((0, (byte)'A')));
            Assert.That(CellHasColour(0, 0, White), Is.True, "the 'A' glyph should have white pixels");
            Assert.That(CellHasColour(0, 0, Black), Is.True, "the 'A' cell should have black background pixels");
        }

        [Test]
        public void AlphaGlyph_UsesRoundedBedsteadShapes()
        {
            // Regression lock for the Bedstead teletext font swap. 'C' (0x43) is a
            // good probe: its rounded top scanline (row 2 = 0x03F0, centred in the
            // 16-wide cell) lights x=6..11 but leaves the extreme top-left corner
            // (x=2) dark — a blocky/box font would fill that corner. This proves the
            // SAA5050 is rendering the rounded MODE 7 glyph, not a square placeholder.
            _saa.RenderFromBuffer(Screen((0, (byte)'C')));

            Assert.That(Pixel(0, 0, 8, 2), Is.EqualTo(White), "'C' top curve should be lit mid-cell");
            Assert.That(Pixel(0, 0, 2, 2), Is.EqualTo(Black), "'C' rounded top-left corner should be dark");
        }

        [Test]
        public void EnglishG0_PoundAt0x23_DiffersFromHashAt0x5F()
        {
            // BBC teletext uses the English G0 set: 0x23 is '£' and the ASCII hash
            // relocates to 0x5F. Both render real glyphs, and they must be distinct
            // (a pure-ASCII font would have shown '#' at 0x23).
            _saa.RenderFromBuffer(Screen((0, 0x23), (1, 0x5F)));

            Assert.That(CellHasColour(0, 0, White), Is.True, "0x23 should render the £ glyph");
            Assert.That(CellHasColour(1, 0, White), Is.True, "0x5F should render the # glyph");

            bool anyDifference = false;
            for (int y = 0; y < SAA5050.CellHeight && !anyDifference; y++)
                for (int x = 0; x < SAA5050.CellWidth; x++)
                    if (Pixel(0, 0, x, y) != Pixel(1, 0, x, y)) { anyDifference = true; break; }

            Assert.That(anyDifference, Is.True, "£ (0x23) and # (0x5F) must be distinct teletext glyphs");
        }

        // ── Double height ────────────────────────────────────────────────────────

        [Test]
        public void DoubleHeight_TopHalf_StretchesGlyphToCellBottom()
        {
            // A normal 'A' leaves the very bottom of the cell (local y=18) blank.
            _saa.RenderFromBuffer(Screen((0, (byte)'A')));
            Assert.That(RowHasColour(0, 0, 18, White), Is.False, "normal 'A' should not reach y=18");

            // Double-height (0x0D, set-after) then 'A': the top half is stretched, so the
            // glyph's legs now reach the bottom of the cell.
            _saa.RenderFromBuffer(Screen((0, 0x0D), (1, (byte)'A')));
            Assert.That(RowHasColour(1, 0, 18, White), Is.True, "double-height top half should stretch to the cell bottom");
        }

        [Test]
        public void DoubleHeight_NextRowShowsBottomHalf_AndBlanksPlainCells()
        {
            // Row 0: double-height 'A' at col1 (top half) — flags row 1 as the bottom half.
            // Row 1: double-height 'A' at col1 (bottom half), then 0x0C (normal height) and
            //        a plain 'B' at col3 which must be blanked on a bottom-half row.
            byte[] s = ScreenGrid(
                (0, 0, 0x0D), (0, 1, (byte)'A'),
                (1, 0, 0x0D), (1, 1, (byte)'A'), (1, 2, 0x0C), (1, 3, (byte)'B'));
            _saa.RenderFromBuffer(s);

            Assert.That(CellHasColour(1, 1, White), Is.True, "bottom half of the double-height 'A' should show on the next row");
            Assert.That(CellHasColour(3, 1, White), Is.False, "a normal-height cell on a bottom-half row is blanked");
        }

        [Test]
        public void AlphaColourControl_ChangesForegroundFromTheNextCell()
        {
            // col0 = alpha-green control (set-after) → control cell is blank, col1 'A' is green.
            _saa.RenderFromBuffer(Screen((0, 0x02), (1, (byte)'A')));

            // The control cell itself displays as a blank space (all background).
            Assert.That(CellHasColour(0, 0, White), Is.False);
            Assert.That(CellHasColour(0, 0, Green), Is.False);

            // The following cell's foreground is now green, not white.
            Assert.That(CellHasColour(1, 0, Green), Is.True);
            Assert.That(CellHasColour(1, 0, White), Is.False);
        }

        [Test]
        public void Conceal_IsSetAt_AndHidesForeground()
        {
            // col0 = conceal (set-at) → conceal takes effect immediately and stays on,
            // so col1 'A' is concealed (foreground forced to background = black).
            _saa.RenderFromBuffer(Screen((0, 0x18), (1, (byte)'A')));
            Assert.That(CellHasColour(1, 0, White), Is.False, "concealed 'A' must show no foreground");
            for (int y = 0; y < SAA5050.CellHeight; y++)
                for (int x = 0; x < SAA5050.CellWidth; x++)
                    Assert.That(Pixel(1, 0, x, y), Is.EqualTo(Black));
        }

        [Test]
        public void HighBit_IsMasked_Code0xC1RendersSameAs0x41()
        {
            _saa.RenderFromBuffer(Screen((0, 0x41), (1, 0xC1)));   // 'A' and 'A'|0x80
            for (int y = 0; y < SAA5050.CellHeight; y++)
                for (int x = 0; x < SAA5050.CellWidth; x++)
                    Assert.That(Pixel(1, 0, x, y), Is.EqualTo(Pixel(0, 0, x, y)),
                        "0xC1 must render identically to 0x41 (7-bit input)");
        }

        // ── Block mosaic graphics ────────────────────────────────────────────────

        [Test]
        public void GraphicsMosaic_MapsDataBitsToBlocks()
        {
            // col0 = graphics-white (set-after, enters graphics mode);
            // col1 = 0x21 → bit5 set (mosaic) + bit0 set (top-left block only).
            _saa.RenderFromBuffer(Screen((0, 0x17), (1, 0x21)));

            // Top-left sub-cell is lit (white); bottom-right sub-cell is off (black).
            Assert.That(Pixel(1, 0, 2, 2), Is.EqualTo(White), "top-left block should be on");
            Assert.That(Pixel(1, 0, 12, 17), Is.EqualTo(Black), "bottom-right block should be off");
        }

        [Test]
        public void SeparatedGraphics_LeavesGapAtBlockEdge_Contiguous_DoesNot()
        {
            // Contiguous: graphics-white then mosaic 0x21 (top-left block).
            _saa.RenderFromBuffer(Screen((0, 0x17), (1, 0x21)));
            uint contiguousEdge = Pixel(1, 0, 7, 3);   // right edge of the top-left block

            // Separated: insert 0x1A (separated graphics) before the mosaic.
            _saa.RenderFromBuffer(Screen((0, 0x17), (1, 0x1A), (2, 0x21)));
            uint separatedEdge = Pixel(2, 0, 7, 3);

            Assert.That(contiguousEdge, Is.EqualTo(White), "contiguous block fills its right edge");
            Assert.That(separatedEdge, Is.EqualTo(Black), "separated block leaves a gap at its right edge");
        }

        // ── Hold graphics ────────────────────────────────────────────────────────

        [Test]
        public void HoldGraphics_DisplaysHeldMosaicOnSubsequentControlCodes()
        {
            // graphics-white, full mosaic (0x7F), hold (0x1E), then a NUL control (0x00).
            _saa.RenderFromBuffer(Screen((0, 0x17), (1, 0x7F), (2, 0x1E), (3, 0x00)));
            // With hold active, the control cell at col3 shows the held mosaic (white), not a blank.
            Assert.That(Pixel(3, 0, 2, 2), Is.EqualTo(White));
        }

        [Test]
        public void WithoutHold_ControlCodesDisplayAsBlankSpace()
        {
            // Same as above but steady (0x09) instead of hold — col3 control is blank.
            _saa.RenderFromBuffer(Screen((0, 0x17), (1, 0x7F), (2, 0x09), (3, 0x00)));
            Assert.That(Pixel(3, 0, 2, 2), Is.EqualTo(Black));
        }

        [Test]
        public void HoldGraphics_HeldMosaicSurvivesOtherControlCodes()
        {
            // graphics-white, full mosaic, a control code (steady) while NOT holding, then hold + NUL.
            // The held mosaic is the last one of the row; only a change between letters and graphics
            // or a change of height clears it (ETS 300 706, table 26).
            _saa.RenderFromBuffer(Screen((0, 0x17), (1, 0x7F), (2, 0x09), (3, 0x1E), (4, 0x00)));

            Assert.That(Pixel(1, 0, 2, 2), Is.EqualTo(White), "the mosaic itself should still draw at col1");
            Assert.That(Pixel(2, 0, 2, 2), Is.EqualTo(Black), "no hold yet");
            Assert.That(Pixel(4, 0, 2, 2), Is.EqualTo(White), "the mosaic before the control code is held");
        }

        // ── Display block (0x7F) ──────────────────────────────────────────────────

        [Test]
        public void BlockChar_0x7F_RendersFilledBlock()
        {
            // 0x7F is the SAA5050 display block (Bedstead 'filledbox'). In alpha mode it
            // is a solid rectangle, so its centre is lit.
            _saa.RenderFromBuffer(Screen((0, 0x7F)));
            Assert.That(CellHasColour(0, 0, White), Is.True, "0x7F should render the teletext display block");
            Assert.That(Pixel(0, 0, 8, 8), Is.EqualTo(White), "the block should be solid through its centre");
        }

        // ── Flash ────────────────────────────────────────────────────────────────

        [Test]
        public void Flash_HidesForeground_WhenPhaseIsOff()
        {
            byte[] s = Screen((0, 0x08), (1, (byte)'A'));   // flash (set-after), then 'A'

            _saa.FlashVisible = true;
            _saa.RenderFromBuffer(s);
            Assert.That(CellHasColour(1, 0, White), Is.True, "flashing 'A' visible in the on phase");

            _saa.FlashVisible = false;
            _saa.RenderFromBuffer(s);
            Assert.That(CellHasColour(1, 0, White), Is.False, "flashing 'A' hidden in the off phase");
        }

        // ── Pull path / frame ────────────────────────────────────────────────────

        [Test]
        public void RenderFrame_PullsCellsViaCallback_AndProducesAFrame()
        {
            // Host supplies 'X' at cell 0, spaces elsewhere.
            _saa.OnReadMemory += (ushort offset, ref byte value) =>
            {
                value = offset == 0 ? (byte)'X' : (byte)0x20;
            };

            _saa.RenderFrame();
            Assert.That(CellHasColour(0, 0, White), Is.True);
            Assert.That(_saa.HasNewFrame, Is.True, "RenderFrame should flag a new frame");
        }

        [Test]
        public void TextRow_ProducesNonBlackFramebuffer()
        {
            // The MODE 7 sign-on path: a row of readable text yields visible pixels.
            string banner = "BBC Computer 32K";
            (int, byte)[] cells = new (int, byte)[banner.Length];
            for (int i = 0; i < banner.Length; i++) cells[i] = (i, (byte)banner[i]);

            _saa.RenderFromBuffer(Screen(cells));

            bool anyWhite = false;
            uint[] fb = _saa.GetDisplayBuffer()!;
            for (int i = 0; i < fb.Length && !anyWhite; i++) if (fb[i] == White) anyWhite = true;
            Assert.That(anyWhite, Is.True);
        }

        [Test]
        public void RenderFromBuffer_RejectsUndersizedScreen()
        {
            Assert.Throws<ArgumentException>(() => _saa.RenderFromBuffer(new byte[10]));
        }

        /// <summary>
        /// The screen reads back as text: letters and digits as themselves, a control code as a
        /// space, and after a graphics colour code a mosaic as '?' while 40h-5Fh stay letters.
        /// </summary>
        [Test]
        public void ReadTextScreen_ReadsLettersControlCodesAndMosaics()
        {
            byte[] screen = new byte[1000];
            for (int i = 0; i < screen.Length; i++) screen[i] = 0x20;
            byte[] row0 = { 0x41, 0x31, 0x81, 0x42, 0x91, 0x7F, 0x43, 0x35 };   // A 1 red B gfx-red mosaic C mosaic
            for (int i = 0; i < row0.Length; i++) screen[i] = row0[i];
            screen[40] = 0x5A;
            _saa.OnReadMemory += (ushort offset, ref byte value) => value = screen[offset];

            string[] rows = _saa.ReadTextScreen();
            Assert.That(rows.Length, Is.EqualTo(25));
            Assert.That(rows[0].Substring(0, 8), Is.EqualTo("A1 B ?C?"));
            Assert.That(rows[1][0], Is.EqualTo('Z'), "each row starts in alphanumerics again");
        }
    }
}
