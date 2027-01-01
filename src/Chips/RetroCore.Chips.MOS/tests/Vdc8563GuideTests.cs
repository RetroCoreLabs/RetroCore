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
    /// Parts of the VDC text picture as the Commodore 128 Programmer's Reference Guide, chapter 10,
    /// gives them: the last cursor line, the blink rates, the width of a character, the space between
    /// characters, double width pixels and smooth scrolling.
    /// </summary>
    [TestFixture]
    public class Vdc8563GuideTests
    {
        private const int Columns = 8;
        private const int Foreground = 14;
        private const int Background = 4;

        /// <summary>
        /// A screen of 8 by 3 characters, each its own code; the shape depends on code and line.
        /// </summary>
        private static Vdc8563Bench NewScreen(int lines)
        {
            Vdc8563Bench bench = new Vdc8563Bench(16384);
            bench.ProgramScreen(Columns, 3, lines, false, (Foreground << 4) | Background);
            bench.OpenMemory(Vdc8563Bench.CharacterBase);
            for (int code = 0; code < 64; code++)
            {
                for (int line = 0; line < 16; line++)
                {
                    bench.WriteNext(Shape(code, line));
                }
            }

            bench.OpenMemory(Vdc8563Bench.ScreenBase);
            for (int i = 0; i < 64; i++)
            {
                bench.WriteNext(i);
            }

            return bench;
        }

        private static int Shape(int code, int line)
        {
            return ((code * 37) + (line * 59) + 0x35) & 0xFF;
        }

        private static bool ShapePixel(int code, int line, int pixel)
        {
            return (Shape(code, line) & (0x80 >> pixel)) != 0;
        }

        private static void ExpectPixel(Vdc8563Bench bench, int x, int y, bool isForeground, string what)
        {
            uint[] picture = bench.Chip.GetDisplayBuffer()!;
            uint want = VdcPalette.Colors[isForeground ? Foreground : Background];
            uint got = picture[(y * bench.Chip.Capabilities.Width) + x];
            if (got != want)
            {
                Assert.Fail(what + ": pixel " + x + "," + y + " must be " + want.ToString("X8") + ", is " + got.ToString("X8"));
            }
        }

        /// <summary>
        /// R11(4-0): "The number of the last (bottom) scan line of the reverse-video cursor, plus 1".
        /// Mapping the Commodore 128 says the same ("one greater than the desired bottom scan line").
        /// Every pair with the first line below it.
        /// </summary>
        [Test]
        public void Cursor_EndsOneLineBeforeRegister11([Range(1, 8)] int register11)
        {
            for (int first = 0; first < register11; first++)
            {
                Vdc8563Bench bench = NewScreen(8);
                bench.Write(VdcRegister.CM, first);
                bench.Write(VdcRegister.CE, register11);
                bench.WritePair(VdcRegister.CP_HI, VdcRegister.CP_LO, 3);
                bench.RunFrame();
                for (int line = 0; line < 8; line++)
                {
                    bool isCursor = line >= first && line < register11;
                    bench.ExpectCellLine(3, 0, line, Shape(3, line) ^ (isCursor ? 0xFF : 0), Foreground, Background,
                        "lines " + first + " to " + (register11 - 1));
                }
            }
        }

        /// <summary>
        /// R10(6-5): 10 blinks at one sixteenth of the frame rate, so once in 16 frames; 11 at one
        /// thirty-second, once in 32 frames.
        /// </summary>
        [TestCase(0x40, 16)]
        [TestCase(0x60, 32)]
        public void Cursor_BlinksOnceInThatManyFrames(int mode, int frames)
        {
            Vdc8563Bench bench = NewScreen(8);
            bench.Write(VdcRegister.CM, mode);
            bench.Write(VdcRegister.CE, 8);
            Assert.That(FramesOfOneBlink(bench, 0), Is.EqualTo(frames));
        }

        /// <summary>
        /// R24(5): a character with the blink attribute blinks at one sixteenth of the frame rate
        /// when the bit is 0, at one thirty-second when it is 1. Mapping the Commodore 128: "once each
        /// 16 times the screen is refreshed", about four times per second at 60 frames.
        /// </summary>
        [TestCase(0x00, 16)]
        [TestCase(0x20, 32)]
        public void Character_BlinksOnceInThatManyFrames(int register24, int frames)
        {
            Vdc8563Bench bench = NewScreen(8);
            bench.Write(VdcRegister.HSS, 0x40);
            bench.Write(VdcRegister.VSS, register24);
            bench.Poke(Vdc8563Bench.AttributeBase, Foreground | Vdc8563Bench.AttributeBlink);
            Assert.That(FramesOfOneBlink(bench, 0), Is.EqualTo(frames));
        }

        private static int FramesOfOneBlink(Vdc8563Bench bench, int cell)
        {
            int firstChange = -1;
            bench.RunFrame();
            uint first = bench.CellLine(cell, 0, 0)[2]; // a one bit in the shape of code 0, line 0
            uint previous = first;
            for (int frame = 1; frame < 400; frame++)
            {
                bench.RunFrame();
                uint now = bench.CellLine(cell, 0, 0)[2];
                if (now != previous && now == first)
                {
                    if (firstChange >= 0)
                    {
                        return frame - firstChange;
                    }

                    firstChange = frame;
                }

                previous = now;
            }

            Assert.Fail("no blink in 400 frames");
            return 0;
        }

        /// <summary>
        /// R22(7-4) is the width of a character in pixels minus 1, R22(3-0) the displayed part (its
        /// width minus 1 when there is space after it). The space has the background colour; with
        /// R25(5), semigraphic mode, it repeats the last displayed pixel.
        /// </summary>
        [Test]
        public void SpaceBetweenCharacters([Values(8, 10)] int total, [Values(3, 5, 7)] int displayed, [Values] bool isSemigraphic)
        {
            Vdc8563Bench bench = NewScreen(8);
            bench.Chip.Version = 1; // the numbers are those of version 1 (guide, page 331)
            bench.Write(VdcRegister.CTH, ((total - 1) << 4) | (displayed - 1));
            bench.Write(VdcRegister.HSS, (isSemigraphic ? 0x20 : 0x00) | (total - 1));
            bench.RunFrame();

            Assert.That(bench.Chip.Capabilities.Width, Is.EqualTo(Columns * total), "width of the picture");
            for (int column = 0; column < Columns; column++)
            {
                for (int line = 0; line < 8; line++)
                {
                    for (int pixel = 0; pixel < total; pixel++)
                    {
                        bool isForeground = pixel < displayed
                            ? ShapePixel(column, line, pixel)
                            : isSemigraphic && ShapePixel(column, line, displayed - 1);
                        ExpectPixel(bench, (column * total) + pixel, line, isForeground, "character " + column);
                    }
                }
            }
        }

        /// <summary>
        /// R25(4): every pixel is twice as wide. In this mode the numbers in R22 are one larger.
        /// </summary>
        [Test]
        public void DoubleWidthPixels()
        {
            Vdc8563Bench bench = NewScreen(8);
            bench.Chip.Version = 1;
            bench.Write(VdcRegister.CTH, 0x89);
            bench.Write(VdcRegister.HSS, 0x10 | 8);
            bench.RunFrame();

            Assert.That(bench.Chip.Capabilities.Width, Is.EqualTo(Columns * 16), "width of the picture");
            for (int x = 0; x < Columns * 16; x++)
            {
                ExpectPixel(bench, x, 0, ShapePixel(x / 16, 0, (x % 16) / 2), "double width");
            }
        }

        /// <summary>
        /// R24(4-0): the picture moves up by that many scan lines, and the row below the last one
        /// comes in at the bottom.
        /// </summary>
        [Test]
        public void VerticalSmoothScroll([Range(1, 7)] int moved)
        {
            Vdc8563Bench bench = NewScreen(8);
            bench.Write(VdcRegister.VSS, 0x20 | moved);
            bench.RunFrame();
            for (int y = 0; y < 24; y++)
            {
                int source = y + moved;
                for (int x = 0; x < Columns * 8; x++)
                {
                    int code = ((source / 8) * Columns) + (x / 8);
                    ExpectPixel(bench, x, y, ShapePixel(code, source % 8, x % 8), "moved up " + moved);
                }
            }
        }

        /// <summary>
        /// R25(3-0): equal to R22(7-4) the picture is at rest; each one less moves it one pixel to the
        /// left, and the next character of the row (R27 above 0) comes in at the right. Mapping the
        /// Commodore 128 gives this for version 1 of the chip; version 0 counts the other way.
        /// </summary>
        [Test]
        public void HorizontalSmoothScroll([Range(1, 7)] int moved)
        {
            Vdc8563Bench bench = NewScreen(8);
            bench.Chip.Version = 1;
            bench.Write(VdcRegister.AI, 1);
            bench.Write(VdcRegister.HSS, 7 - moved);
            bench.RunFrame();
            for (int y = 0; y < 24; y++)
            {
                for (int x = 0; x < Columns * 8; x++)
                {
                    int source = x + moved;
                    int code = ((y / 8) * (Columns + 1)) + (source / 8);
                    ExpectPixel(bench, x, y, ShapePixel(code, y % 8, source % 8), "moved left " + moved);
                }
            }
        }

        /// <summary>
        /// R28(7-5): "if R9(4-0) is greater than 15, only bits 7 and 6 are used". Mapping the
        /// Commodore 128 says the same ("bit 5 is not used in the address selection").
        /// </summary>
        [Test]
        public void CharacterSetAddress_Above16Lines_IsBits7And6()
        {
            Vdc8563Bench bench = new Vdc8563Bench(65536);
            bench.ProgramScreen(4, 1, 17, false, (Foreground << 4) | Background);
            bench.WritePair(VdcRegister.DS_HI, VdcRegister.DS_LO, 0xFF00);
            bench.Write(VdcRegister.CB, 0x70); // bits 6 and 5, 4164 chips
            bench.Poke(0x4000, 0xA1);
            bench.Poke(0x6000, 0x7E);
            bench.RunFrame();
            bench.ExpectCellLine(0, 0, 0, 0xA1, Foreground, Background, "characters at $4000");
        }
    }
}
