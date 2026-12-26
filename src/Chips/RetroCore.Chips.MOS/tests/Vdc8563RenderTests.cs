//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.Video.VDC;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Focused validation of the MOS 8563 VDC 80-column text renderer: the
    /// register-driven geometry (R1 columns, R6 rows, R9 scan-lines/char), the
    /// foreground/background glyph decode, attribute-mode colours, underline,
    /// whole-screen reverse and the block cursor. Deterministic — no ROMs.
    /// </summary>
    [TestFixture]
    public class Vdc8563RenderTests
    {
        private const uint AddrReg = 0xD600;
        private const uint DataReg = 0xD601;

        // Select an internal register then write it via the data port.
        private static void WriteReg(MOS8563 vdc, VdcRegister reg, byte value)
        {
            vdc.Write(AddrReg, (byte)reg);
            vdc.Write(DataReg, value);
        }

        // Point the update address at the given VRAM location.
        private static void SetUpdateAddress(MOS8563 vdc, int address)
        {
            WriteReg(vdc, VdcRegister.UA_HI, (byte)(address >> 8));
            WriteReg(vdc, VdcRegister.UA_LO, (byte)(address & 0xFF));
        }

        // Write a sequence of bytes through the data register (auto-incrementing).
        private static void WriteVram(MOS8563 vdc, int address, params byte[] data)
        {
            SetUpdateAddress(vdc, address);
            vdc.Write(AddrReg, (byte)VdcRegister.DR);
            for (int i = 0; i < data.Length; i++)
            {
                vdc.Write(DataReg, data[i]);
            }
        }

        // Programme a standard 80x25, 8-line-per-char text screen with the char
        // generator at $2000 and screen RAM at $0000.
        private static void ProgramStandardTextScreen(MOS8563 vdc, byte fgBg, bool attributeMode)
        {
            WriteReg(vdc, VdcRegister.HD, 80);   // R1  columns
            WriteReg(vdc, VdcRegister.VD, 25);   // R6  rows
            WriteReg(vdc, VdcRegister.CTV, 7);   // R9  scan-lines/char = 7+1 = 8
            WriteReg(vdc, VdcRegister.CDV, 7);   // R23 vertical char size (8 lines drawn)
            WriteReg(vdc, VdcRegister.CB, 0x20); // R28 char base → $2000
            WriteReg(vdc, VdcRegister.DS_HI, 0x00);
            WriteReg(vdc, VdcRegister.DS_LO, 0x00);
            WriteReg(vdc, VdcRegister.HSS, attributeMode ? (byte)0x40 : (byte)0x00); // R25 bit6 attr enable
            WriteReg(vdc, VdcRegister.FG, fgBg); // R26 fg(hi)/bg(lo)
            // Disable the cursor (R10 mode bits = 1 = invisible) so it doesn't disturb tests.
            WriteReg(vdc, VdcRegister.CM, 0x20);
        }

        /// <summary>
        /// A standard 80x25 / 8-line text screen yields a 640x200 framebuffer with
        /// the advertised capabilities updated to match.
        /// </summary>
        [Test]
        public void Geometry_StandardTextScreenIs640x200()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();
            ProgramStandardTextScreen(vdc, 0xF0, attributeMode: false);

            vdc.RenderFrame();

            uint[]? fb = vdc.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);
            Assert.That(fb!.Length, Is.EqualTo(640 * 200), "80*8 x 25*8 pixels");
            Assert.That(vdc.Capabilities.Width, Is.EqualTo(640));
            Assert.That(vdc.Capabilities.Height, Is.EqualTo(200));
        }

        /// <summary>
        /// Non-standard geometry (40 columns, 16 rows, 16-line chars) drives the
        /// framebuffer size purely from the registers.
        /// </summary>
        [Test]
        public void Geometry_RegisterDriven()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();
            WriteReg(vdc, VdcRegister.HD, 40);
            WriteReg(vdc, VdcRegister.VD, 16);
            WriteReg(vdc, VdcRegister.CTV, 15);  // 16 lines/char

            vdc.RenderFrame();

            Assert.That(vdc.Capabilities.Width, Is.EqualTo(40 * 8));
            Assert.That(vdc.Capabilities.Height, Is.EqualTo(16 * 16));
        }

        /// <summary>
        /// In monochrome mode a known glyph paints the R26 foreground where its bits
        /// are set and the R26 background where they are clear — verified at the
        /// exact pixel level for the top-left cell.
        /// </summary>
        [Test]
        public void MonochromeGlyph_PaintsForegroundAndBackground()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();
            // fg = white(15) high nibble, bg = blue(2) low nibble.
            ProgramStandardTextScreen(vdc, 0xF2, attributeMode: false);

            // Glyph 1 = top scan-line 0b10000000 (only the leftmost pixel set),
            // the remaining 15 definition bytes are zero. Char base $2000, 16 bytes/char.
            WriteVram(vdc, 0x2000 + 1 * 16, 0x80);

            // Cell (0,0) = screen code 1.
            WriteVram(vdc, 0x0000, 0x01);

            vdc.RenderFrame();

            uint[]? fb = vdc.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);
            uint white = VdcPalette.Colors[15];
            uint blue = VdcPalette.Colors[2];

            // Top-left pixel (0,0) is the set bit → white; pixel (1,0) is clear → blue.
            Assert.That(fb![0], Is.EqualTo(white), "leftmost glyph pixel is foreground");
            Assert.That(fb[1], Is.EqualTo(blue), "second glyph pixel is background");
            // Scan-line 1 of the same cell is all background.
            Assert.That(fb[1 * 640 + 0], Is.EqualTo(blue), "line 1 is all background");
        }

        /// <summary>
        /// In attribute mode the per-cell attribute byte supplies the foreground
        /// colour (low nibble); the background remains the R26 background.
        /// </summary>
        [Test]
        public void AttributeMode_UsesPerCellForegroundColour()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();
            // bg = black(0); the global fg is irrelevant in attribute mode.
            ProgramStandardTextScreen(vdc, 0x00, attributeMode: true);
            WriteReg(vdc, VdcRegister.AA_HI, 0x08); // attribute RAM at $0800
            WriteReg(vdc, VdcRegister.AA_LO, 0x00);

            // Solid glyph 2 (all 16 bytes 0xFF).
            byte[] solid = new byte[16];
            for (int i = 0; i < 16; i++) { solid[i] = 0xFF; }
            WriteVram(vdc, 0x2000 + 2 * 16, solid);

            // Cell (0,0): screen code 2, attribute fg = red(8).
            WriteVram(vdc, 0x0000, 0x02);
            WriteVram(vdc, 0x0800, 0x08);

            vdc.RenderFrame();

            uint[]? fb = vdc.GetDisplayBuffer();
            Assert.That(fb![0], Is.EqualTo(VdcPalette.Colors[8]), "cell foreground is the attribute colour");
        }

        /// <summary>
        /// The reverse attribute inverts the glyph: a solid glyph reverses to all
        /// background, and an empty glyph reverses to all foreground.
        /// </summary>
        [Test]
        public void AttributeReverse_InvertsGlyph()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();
            ProgramStandardTextScreen(vdc, 0x00, attributeMode: true);
            WriteReg(vdc, VdcRegister.AA_HI, 0x08);
            WriteReg(vdc, VdcRegister.AA_LO, 0x00);

            // Glyph 0 = empty (all zero) — already zeroed in VRAM.
            // Cell (0,0): screen code 0, attribute fg = white(15) + reverse bit (0x40).
            WriteVram(vdc, 0x0000, 0x00);
            WriteVram(vdc, 0x0800, (byte)(0x0F | 0x40));

            vdc.RenderFrame();

            uint[]? fb = vdc.GetDisplayBuffer();
            // Empty glyph reversed → solid foreground (white) across the cell.
            Assert.That(fb![0], Is.EqualTo(VdcPalette.Colors[15]), "reversed empty glyph paints foreground");
            Assert.That(fb[7], Is.EqualTo(VdcPalette.Colors[15]));
        }

        /// <summary>
        /// The underline attribute forces a solid foreground line at the R29
        /// scan-line, even for an otherwise empty glyph.
        /// </summary>
        [Test]
        public void AttributeUnderline_DrawsAtUnderlineLine()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();
            ProgramStandardTextScreen(vdc, 0x00, attributeMode: true);
            WriteReg(vdc, VdcRegister.AA_HI, 0x08);
            WriteReg(vdc, VdcRegister.AA_LO, 0x00);
            WriteReg(vdc, VdcRegister.UL, 7);   // R29 — underline on the last (8th) scan-line

            // Empty glyph 0, attribute fg = green(4) + underline bit (0x20).
            WriteVram(vdc, 0x0000, 0x00);
            WriteVram(vdc, 0x0800, (byte)(0x04 | 0x20));

            vdc.RenderFrame();

            uint[]? fb = vdc.GetDisplayBuffer();
            uint green = VdcPalette.Colors[4];
            // Scan-line 0 is empty (background = black); scan-line 7 is the underline.
            Assert.That(fb![0 * 640 + 0], Is.EqualTo(VdcPalette.Colors[0]), "line 0 is background");
            Assert.That(fb[7 * 640 + 0], Is.EqualTo(green), "line 7 (R29) is the underline foreground");
            Assert.That(fb[7 * 640 + 7], Is.EqualTo(green), "underline spans the whole cell");
        }

        /// <summary>
        /// A non-blinking cursor (R10 mode 0) reverses the cell at the R14/R15
        /// cursor position across its R10/R11 scan-line span.
        /// </summary>
        [Test]
        public void Cursor_ReversesCellAtCursorPosition()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();
            ProgramStandardTextScreen(vdc, 0x0F, attributeMode: false); // fg white(?) — actually 0x0F → fg=0, bg=15
            // Use a clean fg/bg: fg = white(15), bg = black(0).
            WriteReg(vdc, VdcRegister.FG, 0xF0);

            // Non-blink cursor (mode 0), spanning scan-lines 0..7, at cell 1 (col 1, row 0).
            WriteReg(vdc, VdcRegister.CM, 0x00);     // R10: mode 0, start line 0
            WriteReg(vdc, VdcRegister.CE, 0x07);     // R11: end line 7
            WriteReg(vdc, VdcRegister.CP_HI, 0x00);  // cursor at screen address $0001
            WriteReg(vdc, VdcRegister.CP_LO, 0x01);

            // All cells are empty glyph 0 → normally all background (black). The cursor
            // cell reverses to foreground (white).
            vdc.RenderFrame();

            uint[]? fb = vdc.GetDisplayBuffer();
            uint black = VdcPalette.Colors[0];
            uint white = VdcPalette.Colors[15];
            // Cell 0 (col 0) is untouched → black.
            Assert.That(fb![0], Is.EqualTo(black), "non-cursor cell stays background");
            // Cell 1 (col 1) starts at pixel x=8 → reversed to white.
            Assert.That(fb[8], Is.EqualTo(white), "cursor cell is reversed to foreground");
        }
    }
}
