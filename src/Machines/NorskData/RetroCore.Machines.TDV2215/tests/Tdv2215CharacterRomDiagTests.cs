//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.TexasInstruments;
using RetroCore.Machines.TDV2215.Roms;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// Draws the same text through both character generator dumps in the package and reports what
    /// each one puts on the screen.
    /// </summary>
    /// <remarks>
    /// The underscore came out as a solid box on a live terminal. Glyph 0x5F in the fitted dump
    /// <c>U63</c> is 0xFF on all sixteen rows, and it is the only glyph in that image with any
    /// data at all in rows 14 and 15, which the hardware never displays. Every other glyph is
    /// blank there, and the deliberate solid block at 0xDF fills only the fourteen displayed rows.
    /// The other dump in the same file, the TDV-2200's 961825, has an ordinary underscore at 0x5F,
    /// but it sits behind <c>#if _ROM_FROM_TINGO_</c> and is not compiled, so these tests build a
    /// corrected copy in memory instead. That separates the two questions: whether the renderer
    /// can draw an underscore at all, and what the fitted dump actually contains.
    /// </remarks>
    [TestFixture]
    public class Tdv2215CharacterRomDiagTests
    {
        private const uint VtcPort = 0x30;
        private const int Scans = 14;

        /// <summary>
        /// The column these tests draw in. Not column 0: the cursor parks there and inverts the
        /// cell's underline scan row, which would be counted as part of the glyph.
        /// </summary>
        private const int TestColumn = 5;

        private static TdvDisplay NewDisplay(byte[] characterRom)
        {
            Tms9927 vtc = new Tms9927(VtcPort);
            IIODevice io = vtc;
            io.WritePort(VtcPort + 0x0, 0x6F);
            io.WritePort(VtcPort + 0x1, 0x6F);
            io.WritePort(VtcPort + 0x2, 0x6D);
            io.WritePort(VtcPort + 0x3, 0x18);
            io.WritePort(VtcPort + 0x4, 0x49);
            io.WritePort(VtcPort + 0x5, 0x20);
            io.WritePort(VtcPort + 0x6, 0x18);
            io.WritePort(VtcPort + 0xE, 0x00);
            TdvDisplay display = new TdvDisplay(vtc, characterRom, Tdv2215Roms.U55);
            display.Reset();
            return display;
        }

        /// <summary>
        /// The fitted character generator with glyph 0x5F replaced by an ordinary underscore: one
        /// row of dots near the bottom of the cell. Nothing else is touched, and nothing is
        /// written back to the package: this is a copy made for the test.
        /// </summary>
        private static byte[] WithAWorkingUnderscore()
        {
            byte[] rom = new byte[Tdv2215Roms.U63.Length];
            System.Array.Copy(Tdv2215Roms.U63, rom, rom.Length);
            for (int row = 0; row < 16; row++)
            {
                rom[(0x5F << 4) | row] = 0x00;
            }
            // Row 10, which is where the TDV-2200's own 961825 dump puts it.
            rom[(0x5F << 4) | 10] = 0xFF;
            return rom;
        }

        /// <summary>
        /// Draws one character in the top-left cell and returns the cell as text, one line per
        /// displayed scan row.
        /// </summary>
        private static string DrawCell(byte[] characterRom, byte code)
        {
            TdvDisplay display = NewDisplay(characterRom);
            display.WriteCharacter(TestColumn, code);
            uint[] pixels = display.GetDisplayBuffer() ?? new uint[TdvDisplay.PixelWidth * TdvDisplay.PixelHeight];
            StringBuilder art = new StringBuilder();
            for (int scan = 0; scan < Scans; scan++)
            {
                art.Append("  ");
                for (int x = 0; x < TdvDisplay.CellWidth; x++)
                {
                    uint pixel = pixels[scan * TdvDisplay.PixelWidth + TestColumn * TdvDisplay.CellWidth + x];
                    art.Append(pixel == TdvDisplay.BackgroundColour ? '.' : '#');
                }
                art.Append('\n');
            }
            return art.ToString();
        }

        /// <summary>
        /// How many of a cell's displayed pixels are lit.
        /// </summary>
        private static int LitPixels(byte[] characterRom, byte code)
        {
            TdvDisplay display = NewDisplay(characterRom);
            display.WriteCharacter(TestColumn, code);
            uint[] pixels = display.GetDisplayBuffer() ?? new uint[TdvDisplay.PixelWidth * TdvDisplay.PixelHeight];
            int lit = 0;
            for (int scan = 0; scan < Scans; scan++)
            {
                for (int x = 0; x < TdvDisplay.CellWidth; x++)
                {
                    if (pixels[scan * TdvDisplay.PixelWidth + TestColumn * TdvDisplay.CellWidth + x] != TdvDisplay.BackgroundColour) lit++;
                }
            }
            return lit;
        }

        [Test]
        [Explicit("Diagnostic: draws the underscore and its neighbours through both character generator dumps.")]
        public void Underscore_ThroughBothDumps()
        {
            byte[] codes = { (byte)'_', (byte)'A', (byte)'-', (byte)'~', (byte)']', (byte)'}' };
            StringBuilder report = new StringBuilder();
            for (int i = 0; i < codes.Length; i++)
            {
                report.Append("=== 0x").Append(codes[i].ToString("X2")).Append(" '")
                    .Append((char)codes[i]).Append("' ===\n");
                report.Append("fitted U63:\n").Append(DrawCell(Tdv2215Roms.U63, codes[i]));
                report.Append("with a working underscore:\n").Append(DrawCell(WithAWorkingUnderscore(), codes[i]));
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary>
        /// The whole printable range through both dumps, so the cost of fitting the other one is a
        /// measurement rather than a guess: how many characters actually draw differently.
        /// </summary>
        [Test]
        [Explicit("Diagnostic: counts how many printable characters draw differently through the two dumps.")]
        public void HowManyPrintableCharactersDrawDifferently()
        {
            StringBuilder report = new StringBuilder();
            int differing = 0;
            for (int code = 0x20; code < 0x7F; code++)
            {
                string a = DrawCell(Tdv2215Roms.U63, (byte)code);
                string b = DrawCell(WithAWorkingUnderscore(), (byte)code);
                if (a != b)
                {
                    differing++;
                    report.Append("0x").Append(code.ToString("X2")).Append(" '").Append((char)code)
                        .Append("' differs: fitted lights ").Append(LitPixels(Tdv2215Roms.U63, (byte)code))
                        .Append(" pixels, the corrected copy lights ").Append(LitPixels(WithAWorkingUnderscore(), (byte)code))
                        .Append('\n');
                }
            }
            report.Insert(0, "printable characters that draw differently: " + differing + " of 95\n");
            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary>
        /// A glyph's dots on the cell's last scan row are drawn. That row used to be taken for the
        /// cursor and the underline and blanked for every cell whether either was there or not,
        /// which threw away the bottom row of 84 of the 256 glyphs: the underscore, the tilde, and
        /// the whole line-drawing set from 0xB0 to 0xDF. The underline is scan 11 on the board.
        /// </summary>
        [Test]
        public void TheLastScanRowOfAGlyph_IsDrawn_WhenNoCursorOrUnderlineIsThere()
        {
            // 0xDF is the solid block: 0xFF across all fourteen displayed rows.
            byte[] rom = Tdv2215Roms.U63;
            int lit = LitPixels(rom, 0xDF);

            Assert.That(lit, Is.EqualTo(Scans * TdvDisplay.CellWidth),
                "every row of a solid block must be drawn, the last one included:\n" + DrawCell(rom, 0xDF));
        }

        /// <summary>
        /// The renderer draws a proper underscore properly. This is what clears the renderer: give
        /// it a normal underscore glyph and it puts a thin line near the bottom of the cell, so the
        /// box on the live terminal came from the data and not from the drawing.
        /// </summary>
        [Test]
        public void GivenANormalUnderscoreGlyph_TheRendererDrawsALine()
        {
            byte[] corrected = WithAWorkingUnderscore();
            int lit = LitPixels(corrected, (byte)'_');
            int cell = Scans * TdvDisplay.CellWidth;

            Assert.That(lit, Is.EqualTo(TdvDisplay.CellWidth),
                "one row of the cell, and only one:\n" + DrawCell(corrected, (byte)'_'));
            Assert.That(lit, Is.LessThan(cell / 2), "nothing like a block");
        }

        /// <summary>
        /// What the fitted dump actually contains at 0x5F. Explicit because it fails by design
        /// until a sound character generator dump is fitted, so the gap stays visible without
        /// leaving the suite red.
        /// </summary>
        [Test]
        [Explicit("Fails until a sound U63 dump is fitted: glyph 0x5F in the shipped image is a solid block.")]
        public void TheFittedDump_HasAnUnderscoreAndNotABlock()
        {
            int lit = LitPixels(Tdv2215Roms.U63, (byte)'_');
            int cell = Scans * TdvDisplay.CellWidth;

            Assert.That(lit, Is.GreaterThan(0), "an underscore has to draw something");
            Assert.That(lit, Is.LessThan(cell / 2),
                "an underscore is a thin line, so it must light far fewer than half the cell's pixels:\n"
                + DrawCell(Tdv2215Roms.U63, (byte)'_'));
        }
    }
}
