//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.TexasInstruments;
using RetroCore.Machines.TDV2215.Roms;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The display draws the attribute bits the firmware stores: 1 inverse video, 2 low intensity,
    /// 4 underline, 8 blink, 0xF invisible (see <see cref="Tdv2215AttributeProbeTests"/> for where
    /// those values come from, and <see cref="Tdv2215AttributePromTests"/> for the U55 lookup that
    /// gives them their meaning). Also the two independent write enables of the board, CHRW for
    /// the character RAM and ATRW for the attribute RAM, and the cursor row after a scroll.
    /// </summary>
    [TestFixture]
    public class Tdv2215AttributeRenderTests
    {
        private const uint VtcPort = 0x30;
        private const int Scans = 14;

        private static (Tms9927 vtc, TdvDisplay display) NewDisplay()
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
            // Park the cursor in the last cell, out of the way of the cells the tests draw in.
            io.WritePort(VtcPort + 0xC, 79);
            io.WritePort(VtcPort + 0xD, 24);
            TdvDisplay display = new TdvDisplay(vtc, Tdv2215Roms.U63, Tdv2215Roms.U55);
            display.Reset();
            return (vtc, display);
        }

        private static int CountColour(uint[] pixels, int column, int scanFrom, int scanTo, uint colour)
        {
            int n = 0;
            for (int y = scanFrom; y <= scanTo; y++)
            {
                for (int x = 0; x < TdvDisplay.CellWidth; x++)
                {
                    if (pixels[y * TdvDisplay.PixelWidth + column * TdvDisplay.CellWidth + x] == colour) n++;
                }
            }
            return n;
        }

        [Test]
        public void Normal_Inverse_LowIntensity_Invisible()
        {
            (Tms9927 vtc, TdvDisplay display) = NewDisplay();
            display.WriteCharacter(0x6000, (byte)'H', 0x0);
            display.WriteCharacter(0x6001, (byte)'H', TdvDisplay.AttributeInverse);
            display.WriteCharacter(0x6002, (byte)'H', TdvDisplay.AttributeLowIntensity);
            display.WriteCharacter(0x6003, (byte)'H', TdvDisplay.AttributeInvisible);
            uint[] pixels = display.GetDisplayBuffer()!;

            int normalInk = CountColour(pixels, 0, 0, Scans - 2, TdvDisplay.ForegroundColour);
            int normalPaper = CountColour(pixels, 0, 0, Scans - 2, TdvDisplay.BackgroundColour);
            Assert.That(normalInk, Is.GreaterThan(0));
            Assert.That(normalPaper, Is.GreaterThan(0));

            // Inverse: the same dots, colours swapped.
            Assert.That(CountColour(pixels, 1, 0, Scans - 2, TdvDisplay.BackgroundColour), Is.EqualTo(normalInk), "inverse cell: glyph dots in background colour");
            Assert.That(CountColour(pixels, 1, 0, Scans - 2, TdvDisplay.ForegroundColour), Is.EqualTo(normalPaper), "inverse cell: paper in foreground colour");

            // Low intensity: the glyph in the dim colour.
            Assert.That(CountColour(pixels, 2, 0, Scans - 2, TdvDisplay.LowIntensityColour), Is.EqualTo(normalInk));
            Assert.That(CountColour(pixels, 2, 0, Scans - 2, TdvDisplay.ForegroundColour), Is.EqualTo(0));

            // Invisible: nothing but paper.
            Assert.That(CountColour(pixels, 3, 0, Scans - 1, TdvDisplay.BackgroundColour), Is.EqualTo(Scans * TdvDisplay.CellWidth));
        }

        /// <summary>
        /// The underline is scan line 11 of the cell (UNLIEN on the schematic), where the PROM makes
        /// an underlined cell invisible and inverted: a solid line. An inverse underlined cell gets
        /// invisible without the inversion there: a dark line through the lit cell.
        /// </summary>
        [Test]
        public void Underline_LightsTheUnderlineScanLine_AndInverseUnderlineShowsInBackgroundColour()
        {
            (Tms9927 vtc, TdvDisplay display) = NewDisplay();
            display.WriteCharacter(0x6000, (byte)'a', TdvDisplay.AttributeUnderline);
            display.WriteCharacter(0x6001, (byte)'a', 0x0);
            display.WriteCharacter(0x6002, (byte)'a', (byte)(TdvDisplay.AttributeUnderline | TdvDisplay.AttributeInverse));
            uint[] pixels = display.GetDisplayBuffer()!;
            int line = TdvDisplay.UnderlineScan;
            Assert.That(CountColour(pixels, 0, line, line, TdvDisplay.ForegroundColour), Is.EqualTo(TdvDisplay.CellWidth), "underline: the whole underline scan line lit");
            Assert.That(CountColour(pixels, 1, line, line, TdvDisplay.BackgroundColour), Is.EqualTo(TdvDisplay.CellWidth), "no underline: the scan line dark (cursor elsewhere)");
            Assert.That(CountColour(pixels, 2, line, line, TdvDisplay.BackgroundColour), Is.EqualTo(TdvDisplay.CellWidth), "inverse underline: ink is the background colour");
            // The scan line below is the glyph's own again: nothing lit for a lowercase a.
            Assert.That(CountColour(pixels, 0, Scans - 1, Scans - 1, TdvDisplay.ForegroundColour), Is.EqualTo(0), "the last scan line is not the underline");
        }

        /// <summary>
        /// Blinking text follows BLKFRQ, the board's own divider of VSYNC: hidden for the first 8
        /// frames after reset, shown for the next 8, hidden for the last 4 of the 20-frame period.
        /// </summary>
        [Test]
        public void Blink_FollowsTheBoardsBlinkDivider()
        {
            (Tms9927 vtc, TdvDisplay display) = NewDisplay();
            display.WriteCharacter(0x6000, (byte)'H', TdvDisplay.AttributeBlink);
            Assert.That(display.BlinkPhase, Is.False, "the divider starts low");
            uint[] off = display.GetDisplayBuffer()!;
            Assert.That(CountColour(off, 0, 0, Scans - 2, TdvDisplay.ForegroundColour), Is.EqualTo(0), "blink low phase: glyph hidden");

            for (int i = 0; i < TdvDisplay.BlinkHighFromFrame; i++) display.Tick();
            Assert.That(display.BlinkPhase, Is.True, "high after 8 frames");
            uint[] on = display.GetDisplayBuffer()!;
            Assert.That(CountColour(on, 0, 0, Scans - 2, TdvDisplay.ForegroundColour), Is.GreaterThan(0), "blink high phase: glyph shown");

            for (int i = 0; i < TdvDisplay.BlinkHighFrames; i++) display.Tick();
            Assert.That(display.BlinkPhase, Is.False, "low again after 16 frames");
            for (int i = 16; i < TdvDisplay.BlinkPeriodFrames; i++) display.Tick();
            Assert.That(display.BlinkPhase, Is.False, "and still low at the end of the period");
            display.Tick();
            Assert.That(display.BlinkPhase, Is.False, "the period wraps to frame 1, still low");
        }

        [Test]
        public void DoubleWidth_DrawsTheGlyphOverTwoCells_FromAnEvenColumn()
        {
            (Tms9927 vtc, TdvDisplay display) = NewDisplay();
            // As the firmware lays out its header: a leading double-width space in an odd column,
            // then letter, space, letter, space ... from an even column.
            display.WriteCharacter(0x6000 + 29, (byte)' ', TdvDisplay.AttributeDoubleWidth);
            display.WriteCharacter(0x6000 + 30, (byte)'T', TdvDisplay.AttributeDoubleWidth);
            display.WriteCharacter(0x6000 + 31, (byte)' ', TdvDisplay.AttributeDoubleWidth);
            display.WriteCharacter(0x6000 + 32, (byte)'D', TdvDisplay.AttributeDoubleWidth);
            display.WriteCharacter(0x6000 + 33, (byte)' ', TdvDisplay.AttributeDoubleWidth);
            display.WriteCharacter(0x6000 + 40, (byte)'T', 0x0);
            uint[] pixels = display.GetDisplayBuffer()!;

            int normal = CountColour(pixels, 40, 0, Scans - 2, TdvDisplay.ForegroundColour);
            int wideLeft = CountColour(pixels, 30, 0, Scans - 2, TdvDisplay.ForegroundColour);
            int wideRight = CountColour(pixels, 31, 0, Scans - 2, TdvDisplay.ForegroundColour);
            Assert.That(normal, Is.GreaterThan(0));
            Assert.That(wideLeft + wideRight, Is.EqualTo(normal * 2), "the double-width T covers two cells with every dot doubled");
            Assert.That(wideLeft, Is.GreaterThan(0));
            Assert.That(wideRight, Is.GreaterThan(0));
            Assert.That(CountColour(pixels, 29, 0, Scans - 2, TdvDisplay.ForegroundColour), Is.EqualTo(0), "the leading double-width space draws nothing");
            int dLeft = CountColour(pixels, 32, 0, Scans - 2, TdvDisplay.ForegroundColour);
            int dRight = CountColour(pixels, 33, 0, Scans - 2, TdvDisplay.ForegroundColour);
            Assert.That(dLeft, Is.GreaterThan(0), "the D is drawn wide too");
            Assert.That(dRight, Is.GreaterThan(0), "the D's right half is in the trailing cell");
        }

        [Test]
        public void WriteEnables_AreIndependent()
        {
            (Tms9927 vtc, TdvDisplay display) = NewDisplay();
            display.WriteCharacter(0x6000, (byte)'A', 0x0);
            display.WriteAttribute(0x6000, TdvDisplay.AttributeInverse);
            Assert.That(display.ReadCharacter(0x6000), Is.EqualTo((byte)'A'), "an attribute-only write keeps the character");
            Assert.That(display.ReadAttribute(0x6000), Is.EqualTo(TdvDisplay.AttributeInverse));
            display.WriteCharacter(0x6000, (byte)'B');
            Assert.That(display.ReadAttribute(0x6000), Is.EqualTo(TdvDisplay.AttributeInverse), "a character-only write keeps the attribute");
            Assert.That(display.ReadCharacter(0x6000), Is.EqualTo((byte)'B'));
        }

        [Test]
        public void CursorRowRegister_IsARamRow_ShownRelativeToTheFirstDisplayedRow()
        {
            (Tms9927 vtc, TdvDisplay display) = NewDisplay();
            IIODevice io = vtc;
            // Scroll so RAM row 3 is the top of the screen, then put the cursor in RAM row 4, column 0.
            for (int i = 0; i < 3; i++) io.WritePort(VtcPort + 0xB, 0x00);
            Assert.That(vtc.FirstDisplayedRow, Is.EqualTo(3));
            io.WritePort(VtcPort + 0xC, 0x00);
            io.WritePort(VtcPort + 0xD, 0x04);
            Assert.That(display.BlinkPhase, Is.False, "precondition: the line cursor shows while BLKFRQ is low");
            uint[] pixels = display.GetDisplayBuffer()!;
            // Screen row 1 (RAM row 4) has the cursor on its underline scan line; screen row 4 does not.
            int line = TdvDisplay.UnderlineScan;
            Assert.That(CountColour(pixels, 0, 1 * Scans + line, 1 * Scans + line, TdvDisplay.ForegroundColour), Is.EqualTo(TdvDisplay.CellWidth), "cursor drawn at screen row 1");
            Assert.That(CountColour(pixels, 0, 4 * Scans + line, 4 * Scans + line, TdvDisplay.ForegroundColour), Is.EqualTo(0), "no cursor at screen row 4");
        }
    }
}
