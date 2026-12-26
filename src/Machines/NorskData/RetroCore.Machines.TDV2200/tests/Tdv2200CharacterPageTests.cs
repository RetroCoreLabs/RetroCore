//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.TexasInstruments;
using NUnit.Framework;
using RetroCore.Machines.TdvFamily;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// The 9 S character ROM U63 is 16 KB, four pages of 4 KB. Attribute bits 6-7 pick the page
    /// (GUESS, NOT VALIDATED on a board; see tdv2200-9s-hardware-facts.md, research notes
    /// 2026-12-09): with Extended Control Off the firmware stores ESC [ as character 02 with
    /// attribute 40, and page 1 holds the Norwegian AE there.
    /// </summary>
    [TestFixture]
    public class Tdv2200CharacterPageTests
    {
        private const uint VtcPort = 0x30;
        private const int Scans = 14;

        [Test]
        public void Attribute40_DrawsFromPage1_Attribute00_FromPage0()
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
            io.WritePort(VtcPort + 0xC, 79);
            io.WritePort(VtcPort + 0xD, 24);
            byte[] u63 = Tdv2200TestRoms.U63;
            TdvDisplay display = new TdvDisplay(vtc, u63, Tdv2200TestRoms.U55, null, 8);
            display.Reset();
            display.WriteCharacter(0x6000, 0x02, 0x40);
            display.WriteCharacter(0x6001, 0x02, 0x00);
            uint[] pixels = display.GetDisplayBuffer()!;

            bool pagesDiffer = false;
            for (int scan = 0; scan < Scans - 2; scan++)
            {
                byte page1 = u63[0x1000 + (0x02 << 4) + scan];
                byte page0 = u63[(0x02 << 4) + scan];
                pagesDiffer |= page1 != page0;
                Assert.That(Dots(pixels, 0, scan), Is.EqualTo(page1), "attribute 40, scan " + scan);
                Assert.That(Dots(pixels, 1, scan), Is.EqualTo(page0), "attribute 00, scan " + scan);
            }
            Assert.That(pagesDiffer, Is.True, "page 0 and page 1 hold different glyphs at 02");
        }

        // The eight ROM dots of one cell's scan line, read back from the picture (bit 7 = left).
        private static byte Dots(uint[] pixels, int column, int scan)
        {
            int value = 0;
            for (int x = 0; x < 8; x++)
            {
                uint p = pixels[scan * TdvDisplay.PixelWidth + column * TdvDisplay.CellWidth + x];
                if (p == TdvDisplay.ForegroundColour)
                {
                    value |= 0x80 >> x;
                }
            }
            return (byte)value;
        }
    }
}
