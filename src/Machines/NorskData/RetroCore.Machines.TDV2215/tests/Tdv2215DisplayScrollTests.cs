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
    /// The display follows the video timer's first displayed row. The firmware scrolls by rotating
    /// rows in the character RAM (its routine at 0x0685 maps rows mod 25) and advancing the TMS9927's
    /// first displayed row with the up-scroll command, so the renderer must start at that RAM row.
    /// Written for "the graphics render wrong" once a host had scrolled the screen.
    /// </summary>
    [TestFixture]
    public class Tdv2215DisplayScrollTests
    {
        private const uint VtcPort = 0x30;

        private static (Tms9927 vtc, TdvDisplay display) NewDisplay()
        {
            Tms9927 vtc = new Tms9927(VtcPort);
            IIODevice io = vtc;
            // The firmware's register load: 80 x 25, 14 scans per row, 402 lines.
            io.WritePort(VtcPort + 0x0, 0x6F);
            io.WritePort(VtcPort + 0x1, 0x6F);
            io.WritePort(VtcPort + 0x2, 0x6D);
            io.WritePort(VtcPort + 0x3, 0x18);
            io.WritePort(VtcPort + 0x4, 0x49);
            io.WritePort(VtcPort + 0x5, 0x20);
            io.WritePort(VtcPort + 0x6, 0x18);
            io.WritePort(VtcPort + 0xE, 0x00);   // start timing chain
            TdvDisplay display = new TdvDisplay(vtc, Tdv2215Roms.U63, Tdv2215Roms.U55);
            display.Reset();
            return (vtc, display);
        }

        private static void PutText(TdvDisplay display, int ramRow, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                display.WriteCharacter((uint)(0x6000 + (ramRow << 8) + i), (byte)text[i], 0);
            }
        }

        [Test]
        public void WithoutScroll_ScreenRowIsRamRow()
        {
            (Tms9927 vtc, TdvDisplay display) = NewDisplay();
            Assert.That(vtc.FirstDisplayedRow, Is.EqualTo(0));
            PutText(display, 0, "TOP");
            PutText(display, 24, "BOTTOM");
            Assert.That(display.GetRowText(0), Does.StartWith("TOP"));
            Assert.That(display.GetRowText(24), Does.StartWith("BOTTOM"));
        }

        [Test]
        public void UpScroll_MovesTheTopOfTheScreenToTheNextRamRow()
        {
            (Tms9927 vtc, TdvDisplay display) = NewDisplay();
            PutText(display, 0, "ROW0");
            PutText(display, 1, "ROW1");
            PutText(display, 24, "ROW24");

            ((IIODevice)vtc).WritePort(VtcPort + 0xB, 0x00);   // up-scroll: first displayed row = 1
            Assert.That(vtc.FirstDisplayedRow, Is.EqualTo(1));

            Assert.That(display.GetRowText(0), Does.StartWith("ROW1"), "screen row 0 must now show RAM row 1");
            Assert.That(display.GetRowText(23), Does.StartWith("ROW24"), "screen row 23 shows RAM row 24");
            Assert.That(display.GetRowText(24), Does.StartWith("ROW0"), "the old top row wraps to the bottom");

            // The framebuffer agrees with the text: the glyph of 'R' from RAM row 1 is drawn on the
            // top pixel rows, so the first cell has lit pixels there.
            uint[]? pixels = display.GetDisplayBuffer();
            Assert.That(pixels, Is.Not.Null);
            int lit = 0;
            for (int y = 0; y < 14; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    if (pixels![y * TdvDisplay.PixelWidth + x] == TdvDisplay.ForegroundColour) lit++;
                }
            }
            Assert.That(lit, Is.GreaterThan(0), "the first cell on screen must show a glyph after the scroll");
        }

        [Test]
        public void TwentyFiveUpScrolls_ComeBackToRamRowZero()
        {
            (Tms9927 vtc, TdvDisplay display) = NewDisplay();
            PutText(display, 0, "HOME");
            for (int i = 0; i < 25; i++)
            {
                ((IIODevice)vtc).WritePort(VtcPort + 0xB, 0x00);
            }
            Assert.That(vtc.FirstDisplayedRow, Is.EqualTo(0));
            Assert.That(display.GetRowText(0), Does.StartWith("HOME"));
        }
    }
}
