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
    /// The VDC picture moved sideways and up, with empty pixels in the cells and as a bitmap, for both
    /// versions of the chip. PRG is the "Commodore 128 Programmer's Reference Guide", chapter 10,
    /// MAPPING is "Mapping the Commodore 128", registers 22 to 29.
    /// </summary>
    [TestFixture]
    public class Vdc8563PictureTests
    {
        private const int Columns = 6;
        private const int Foreground = 14;
        private const int Background = 4;

        /// <summary>
        /// PRG p.330, the table for 5 of 8 pixels: register 25 goes from 7 to 0, register 22 with it,
        /// and the picture moves a pixel to the left each time with the empty pixels in place.
        /// </summary>
        [TestCase(7, 4)]
        [TestCase(6, 3)]
        [TestCase(5, 2)]
        [TestCase(4, 1)]
        [TestCase(3, 0)]
        [TestCase(2, 7)]
        [TestCase(1, 6)]
        [TestCase(0, 5)]
        public void Scroll_With5Of8Pixels_TheBooksTable(int register25, int displayed)
        {
            Vdc8563Bench bench = NewScreen(0x00);
            bench.Chip.Version = 1;
            bench.Write(VdcRegister.AI, 1);
            bench.Write(VdcRegister.CTH, 0x70 | displayed);
            bench.Write(VdcRegister.HSS, register25);
            bench.RunFrame();
            int moved = 7 - register25;
            for (int x = 0; x < Columns * 8; x++)
            {
                int source = x + moved;
                ExpectPixel(bench, x, 0, source % 8 < 5 && ShapePixel(source / 8, 0, source % 8));
            }
        }

        /// <summary>
        /// PRG p.330: register 22 bits 3-0 less than bits 7-4 plus one means empty pixels, and its
        /// rule then gives none displayed when the two halves are equal; one above gives all. On
        /// version 1.
        /// </summary>
        [TestCase(0x77, 0)]
        [TestCase(0x78, 8)]
        [TestCase(0x7F, 8)]
        public void EqualHalvesOfRegister22_ShowNothing(int register22, int shown)
        {
            Vdc8563Bench bench = NewScreen(0x00);
            bench.Chip.Version = 1;
            bench.Write(VdcRegister.CTH, register22);
            bench.Write(VdcRegister.HSS, 7);
            bench.RunFrame();
            for (int x = 0; x < Columns * 8; x++)
            {
                ExpectPixel(bench, x, 1, x % 8 < shown && ShapePixel(x / 8, 1, x % 8));
            }
        }

        /// <summary>
        /// PRG p.331: version 0 is at rest with 0 in register 25. MAPPING p.450: each one more moves
        /// the picture a pixel to the right.
        /// </summary>
        [Test]
        public void Version0_MovesToTheRight([Range(0, 7)] int moved)
        {
            Vdc8563Bench bench = NewScreen(0x00);
            bench.Write(VdcRegister.HSS, moved);
            bench.RunFrame();
            for (int x = 0; x < Columns * 8; x++)
            {
                int source = x - moved;
                ExpectPixel(bench, x, 2, source >= 0 && ShapePixel(source / 8, 2, source % 8));
            }
        }

        /// <summary>
        /// MAPPING p.451: semigraphic mode repeats the last active pixel through the empty ones. A byte
        /// has eight pixels, so a wider cell with no displayed part set smaller repeats the eighth.
        /// </summary>
        [Test]
        public void Semigraphic_RepeatsTheEighthPixelInAWideCell([Values] bool isSemigraphic)
        {
            Vdc8563Bench bench = NewScreen(0x00);
            bench.Chip.Version = 1;
            bench.Write(VdcRegister.CTH, 0xAB);
            bench.Write(VdcRegister.HSS, 10 | (isSemigraphic ? 0x20 : 0));
            bench.RunFrame();
            Assert.That(bench.Chip.Capabilities.Width, Is.EqualTo(Columns * 11));
            for (int x = 0; x < Columns * 11; x++)
            {
                int pixel = x % 11;
                ExpectPixel(bench, x, 0, pixel < 8 ? ShapePixel(x / 11, 0, pixel) : isSemigraphic && ShapePixel(x / 11, 0, 7));
            }
        }

        /// <summary>
        /// PRG p.328: in double width both halves of register 22 are one larger. 5 of 8 pixels is then
        /// $85 for a picture at rest (register 25 equal to register 22 bits 7-4).
        /// </summary>
        [Test]
        public void DoubleWidth_WithEmptyPixelsAndMoved([Values(0, 1, 3)] int moved)
        {
            Vdc8563Bench bench = NewScreen(0x00);
            bench.Chip.Version = 1;
            bench.Write(VdcRegister.AI, 1);
            bench.Write(VdcRegister.CTH, 0x80 | (5 - moved));
            bench.Write(VdcRegister.HSS, 0x10 | (8 - moved));
            bench.RunFrame();
            for (int x = 0; x < Columns * 16; x++)
            {
                int source = (x / 2) + moved;
                ExpectPixel(bench, x, 0, source % 8 < 5 && ShapePixel(source / 8, 0, source % 8));
            }
        }

        /// <summary>
        /// PRG p.328-329: moved up, a bitmap begins at a later scan line and its attributes follow the
        /// character rows. Register 27 counts between the lines and between the rows of attributes.
        /// </summary>
        [Test]
        public void Bitmap_MovedUp_WithARowStep([Values(0, 1, 7)] int moved)
        {
            const int step = Columns + 3;
            Vdc8563Bench bench = new Vdc8563Bench(16384);
            bench.ProgramScreen(Columns, 2, 8, true, 0x00);
            bench.Write(VdcRegister.HSS, 0xC0);
            bench.Write(VdcRegister.AI, 3);
            bench.Write(VdcRegister.VSS, 0x20 | moved);
            bench.OpenMemory(Vdc8563Bench.ScreenBase);
            for (int i = 0; i < step * 24; i++)
            {
                bench.WriteNext(Shape(i, 0));
            }
            bench.OpenMemory(Vdc8563Bench.AttributeBase);
            for (int i = 0; i < step * 3; i++)
            {
                bench.WriteNext(((i % 15) << 4) | 0x0F);
            }

            bench.RunFrame();
            uint[] picture = bench.Chip.GetDisplayBuffer()!;
            for (int y = 0; y < 16; y++)
            {
                for (int x = 0; x < Columns * 8; x++)
                {
                    int line = y + moved;
                    int attribute = ((line / 8) * step) + (x / 8);
                    int colour = ShapePixel((line * step) + (x / 8), 0, x % 8) ? 15 : attribute % 15;
                    Assert.That(picture[(y * Columns * 8) + x], Is.EqualTo(VdcPalette.Colors[colour]), "pixel " + x + "," + y);
                }
            }
        }

        /// <summary>
        /// MAPPING p.452: "There is no cursor on the graphic display"; p.451: semigraphic mode has no
        /// effect there.
        /// </summary>
        [Test]
        public void Bitmap_HasNoCursorAndNoSemigraphicMode()
        {
            Vdc8563Bench bench = NewScreen(0x00);
            bench.Chip.Version = 1;
            bench.Write(VdcRegister.CM, 0x00);
            bench.Write(VdcRegister.CE, 8);
            bench.Write(VdcRegister.CTH, 0x74);
            bench.Write(VdcRegister.HSS, 0xA7);
            bench.Poke(Vdc8563Bench.ScreenBase, 0xFF);
            bench.RunFrame();
            for (int x = 0; x < 8; x++)
            {
                ExpectPixel(bench, x, 0, x < 5);
            }
        }

        /// <summary>
        /// Cursor lines no document describes, as RetroCore draws them: equal values give one line, a
        /// first line past the end goes round the bottom of the cell.
        /// </summary>
        [TestCase(3, 3, 0x08)]
        [TestCase(6, 2, 0xC3)]
        [TestCase(0, 0, 0x01)]
        public void CursorLines_EqualOrTurnedRound(int first, int end, int lines)
        {
            Vdc8563Bench bench = NewScreen(0x00);
            bench.Write(VdcRegister.CM, first);
            bench.Write(VdcRegister.CE, end);
            bench.WritePair(VdcRegister.CP_HI, VdcRegister.CP_LO, 1);
            bench.RunFrame();
            for (int line = 0; line < 8; line++)
            {
                int pattern = Shape(1, line) ^ ((lines & (1 << line)) != 0 ? 0xFF : 0);
                bench.ExpectCellLine(1, 0, line, pattern, Foreground, Background, "cursor " + first + " to " + end);
            }
        }

        // ── Helpers ──

        /// <summary>
        /// A screen of 6 by 2 characters, each its own code.
        /// </summary>
        private static Vdc8563Bench NewScreen(int register25)
        {
            Vdc8563Bench bench = new Vdc8563Bench(16384);
            bench.ProgramScreen(Columns, 2, 8, false, (Foreground << 4) | Background);
            bench.Write(VdcRegister.HSS, register25);
            bench.OpenMemory(Vdc8563Bench.CharacterBase);
            for (int code = 0; code < 32; code++)
            {
                for (int line = 0; line < 16; line++)
                {
                    bench.WriteNext(Shape(code, line));
                }
            }
            bench.OpenMemory(Vdc8563Bench.ScreenBase);
            for (int i = 0; i < 32; i++)
            {
                bench.WriteNext(i);
            }
            return bench;
        }

        private static int Shape(int code, int line) => ((code * 37) + (line * 59) + 0x35) & 0xFF;

        private static bool ShapePixel(int code, int line, int pixel) => (Shape(code, line) & (0x80 >> pixel)) != 0;

        private static void ExpectPixel(Vdc8563Bench bench, int x, int y, bool isForeground)
        {
            uint got = bench.Chip.GetDisplayBuffer()![(y * bench.Chip.Capabilities.Width) + x];
            Assert.That(got, Is.EqualTo(VdcPalette.Colors[isForeground ? Foreground : Background]), "pixel " + x + "," + y);
        }
    }
}
