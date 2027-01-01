//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Tiki100.Video;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// The screen of the Tiki-100 against its maker's manual.
    /// </summary>
    /// <remarks>
    /// "Manual" is KONTIKI-100 Teknisk beskrivelse, rev. C, Tiki Data 1984. "Drawing" is a circuit
    /// drawing in the same book: page 2.9 (video RAM and its addresses) and page 2.11 (the counters,
    /// the shift register and the palette).
    /// </remarks>
    [TestFixture]
    public class TikiDisplayManualTests
    {
        // The machine calls the screen once for each period of its 4 MHz clock. The crystal of the
        // screen is 20.01782 MHz (Manual page 3.7) and a line is 80 x 16 = 1280 of its periods.
        private const double TicksPerLine = 1280.0 * 4_000_000 / 20_017_820;
        private const int TicksPerPicture = 79_801;
        private const int LinesPerPicture = 312;

        private const byte Dots1024 = 0x10;
        private const byte Dots512 = 0x20;
        private const byte Dots256 = 0x30;

        private static TikiDisplay NewDisplay() => new TikiDisplay(0x0000, 32 * 1024, "display");

        private static void Run(TikiDisplay display, int ticks)
        {
            for (int i = 0; i < ticks; i++) display.Tick();
        }

        private static void RunToTheEndOfThePicture(TikiDisplay display)
        {
            bool done = false;
            void Finished() => done = true;
            display.PictureDone += Finished;
            for (int i = 0; i < 2 * TicksPerPicture && !done; i++) display.Tick();
            display.PictureDone -= Finished;
            Assert.That(done, Is.True, "no picture came to its end");
        }

        private static void RunLines(TikiDisplay display, double lines) => Run(display, (int)System.Math.Ceiling(lines * TicksPerLine));

        // A grey-blue colour of its own for each palette entry, so that a dot tells its entry.
        private static byte ColourOf(int entry) => (byte)(entry * 0x11);

        private static uint ArgbOf(byte colour)
        {
            int red = 7 - (colour >> 5);
            int green = 7 - ((colour >> 2) & 7);
            int blue = 3 - (colour & 3);
            return 0xFF000000u
                | ((uint)System.Math.Round(red * 255 / 7.0) << 16)
                | ((uint)System.Math.Round(green * 255 / 7.0) << 8)
                | (uint)(blue * 85);
        }

        // Fills the palette through the two ports, one entry a line, and leaves the wanted mode.
        private static void SetPaletteAndMode(TikiDisplay display, byte mode)
        {
            for (int entry = 0; entry < 16; entry++)
            {
                display.WritePaletteRegister(ColourOf(entry));
                display.SetVideoMode((byte)(0x80 | mode | entry));
                RunLines(display, 1);
            }

            display.SetVideoMode(mode);
        }

        private static uint[] Picture(TikiDisplay display)
        {
            Run(display, 2 * TicksPerPicture);
            return display.GetDisplayBuffer()!;
        }

        private static void AssertEntries(uint[] picture, int firstDot, int[] entries, int dotsEach, string what)
        {
            for (int i = 0; i < entries.Length; i++)
            {
                for (int dot = 0; dot < dotsEach; dot++)
                {
                    int place = firstDot + (i * dotsEach) + dot;
                    Assert.That(picture[place], Is.EqualTo(ArgbOf(ColourOf(entries[i]))), $"{what}: dot {place} wants entry {entries[i]}");
                }
            }
        }

        // ── Where the bytes stand ──

        /// <summary>
        /// Byte 0 is top left, byte 127 top right, byte 128 starts line 1 and byte 32767 is bottom right (Manual page 1.29, figure 4.1).
        /// </summary>
        [Test]
        public void Bytes_StandWhereFigure41PutsThem()
        {
            TikiDisplay display = NewDisplay();
            SetPaletteAndMode(display, Dots256);
            display.Write(0, 0x01);
            display.Write(127, 0x20);
            display.Write(128, 0x03);
            display.Write(32767, 0x40);
            uint[] picture = Picture(display);

            AssertEntries(picture, 0, new int[] { 1, 0 }, 4, "byte 0");
            AssertEntries(picture, 1024 - 8, new int[] { 0, 2 }, 4, "byte 127");
            AssertEntries(picture, 1024, new int[] { 3, 0 }, 4, "byte 128");
            AssertEntries(picture, (256 * 1024) - 8, new int[] { 0, 4 }, 4, "byte 32767");
        }

        /// <summary>
        /// The picture is 1024 places wide and 256 lines high in every mode (Manual page 1.29).
        /// </summary>
        [Test]
        public void Picture_Is1024By256()
        {
            TikiDisplay display = NewDisplay();
            Assert.That(display.Capabilities.Width, Is.EqualTo(1024));
            Assert.That(display.Capabilities.Height, Is.EqualTo(256));
            Assert.That(display.GetDisplayBuffer(), Has.Length.EqualTo(1024 * 256));
        }

        // ── Dots and colours in the three modes ──

        /// <summary>
        /// 256 dots: every fourth shift the 4 lowest bits become one dot, 4 places wide (Manual page 1.32).
        /// </summary>
        [Test]
        public void Mode3_FourBitsMakeOneDot()
        {
            TikiDisplay display = NewDisplay();
            SetPaletteAndMode(display, Dots256);
            display.Write(0, 0x21);
            display.Write(1, 0x43);
            display.Write(2, 0x65);
            AssertEntries(Picture(display), 0, new int[] { 1, 2, 3, 4, 5, 6, 0 }, 4, "256 dots");
        }

        /// <summary>
        /// 512 dots: the holding register is loaded every second shift and takes 4 bits, so the two
        /// bits of the next dot come along (Drawing page 2.11, U106 and U109).
        /// </summary>
        [Test]
        public void Mode2_TwoBitsMakeADot_AndTheNextDotGivesTheUpperHalfOfTheEntry()
        {
            TikiDisplay display = NewDisplay();
            SetPaletteAndMode(display, Dots512);
            display.Write(0, 0b_11_01_10_01);
            display.Write(1, 0b_00_00_10_00);
            AssertEntries(Picture(display), 0, new int[] { 0b1001, 0b0110, 0b1101, 0b0011, 0b1000, 0b0010, 0, 0 }, 2, "512 dots");
        }

        /// <summary>
        /// 1024 dots: the holding register is loaded on every shift and takes 4 bits (Drawing page 2.11,
        /// U106 and U109). The lowest bit is the dot; the three above it are the next dots.
        /// </summary>
        [Test]
        public void Mode1_OneBitMakesADot_AndTheNextThreeGiveTheUpperBitsOfTheEntry()
        {
            TikiDisplay display = NewDisplay();
            SetPaletteAndMode(display, Dots1024);
            display.Write(0, 0b_0000_1101);
            AssertEntries(Picture(display), 0, new int[] { 0b1101, 0b0110, 0b0011, 0b0001, 0, 0, 0, 0 }, 1, "1024 dots");
        }

        /// <summary>
        /// Both bits low gives 1024 dots as 01 does: the selector of the load pulse has both inputs at
        /// a fixed high level (Drawing page 2.11, U109; the correction by hand on Manual page 1.30).
        /// </summary>
        [Test]
        public void Mode0_IsTheSameAsMode1()
        {
            TikiDisplay display = NewDisplay();
            SetPaletteAndMode(display, Dots256);
            display.SetVideoMode(0x00);
            display.Write(0, 0b_0000_1101);
            AssertEntries(Picture(display), 0, new int[] { 0b1101, 0b0110, 0b0011, 0b0001, 0, 0, 0, 0 }, 1, "mode 00");
        }

        /// <summary>
        /// Behind the 16 bits of a word the shift register takes in bit 1 of the horizontal address,
        /// which already is one word ahead (Drawing page 2.11, serial input of U102).
        /// </summary>
        [TestCase(0, 0)]
        [TestCase(1, 1)]
        [TestCase(2, 1)]
        [TestCase(3, 0)]
        [TestCase(62, 1)]
        [TestCase(63, 0)]
        public void EndOfAWord_TakesInTheAddressBit(int word, int bit)
        {
            TikiDisplay display = NewDisplay();
            SetPaletteAndMode(display, Dots1024);
            int upper = bit * 0b1110;
            AssertEntries(Picture(display), (word * 16) + 13, new int[] { upper & 0b1000, upper & 0b1100, upper }, 1, $"word {word}");
        }

        // ── Colours ──

        /// <summary>
        /// Bits 7 to 5 are red, 4 to 2 green, 1 and 0 blue (Manual page 1.28). The palette chips turn
        /// their outputs round and the register behind them does not (Drawing page 2.11), so 0 is full light.
        /// </summary>
        [TestCase(0x00, 0xFFFFFFFFu)]
        [TestCase(0xFF, 0xFF000000u)]
        [TestCase(0x1F, 0xFFFF0000u)]
        [TestCase(0xE3, 0xFF00FF00u)]
        [TestCase(0xFC, 0xFF0000FFu)]
        [TestCase(0x7F, 0xFF920000u)]
        [TestCase(0xBF, 0xFF490000u)]
        [TestCase(0xDF, 0xFF240000u)]
        [TestCase(0xFB, 0xFF002400u)]
        [TestCase(0xFD, 0xFF0000AAu)]
        [TestCase(0xFE, 0xFF000055u)]
        public void ColourByte_GivesItsThreeParts(int colour, uint argb)
        {
            TikiDisplay display = NewDisplay();
            display.WritePaletteRegister((byte)colour);
            display.SetVideoMode(0x80 | Dots256);
            Assert.That(Picture(display)[0], Is.EqualTo(argb));
        }

        /// <summary>
        /// The colour goes into the palette at the end of the line, not with the port write (Manual page 1.33).
        /// </summary>
        [Test]
        public void Palette_IsWrittenAtTheEndOfTheLine()
        {
            TikiDisplay display = NewDisplay();
            display.WritePaletteRegister(0x35);
            display.SetVideoMode(0x80 | Dots256 | 9);
            Run(display, 255);
            Assert.That(display.PeekIndirectRegister(0, 0x19), Is.EqualTo(0xFF), "the line is not over");
            Assert.That(display.PaletteApplyCount, Is.Zero);
            Run(display, 1);
            Assert.That(display.PeekIndirectRegister(0, 0x19), Is.EqualTo(0x35), "the line is over");
            Assert.That(display.PaletteApplyCount, Is.EqualTo(1));
        }

        /// <summary>
        /// The write is done again at the end of every line until bit 7 is 0 (Manual page 1.33), and a
        /// new colour in the register follows with it.
        /// </summary>
        [Test]
        public void PaletteWrite_IsRepeatedUntilBit7IsClear()
        {
            TikiDisplay display = NewDisplay();
            display.WritePaletteRegister(0x35);
            display.SetVideoMode(0x80 | 9);
            RunLines(display, 2);
            display.WritePaletteRegister(0x46);
            RunLines(display, 1);
            Assert.That(display.PeekIndirectRegister(0, 0x19), Is.EqualTo(0x46));
            Assert.That(display.PaletteApplyCount, Is.EqualTo(3));

            display.SetVideoMode(9);
            display.WritePaletteRegister(0x57);
            RunLines(display, 3);
            Assert.That(display.PeekIndirectRegister(0, 0x19), Is.EqualTo(0x46), "bit 7 is clear");
            Assert.That(display.PaletteApplyCount, Is.EqualTo(3));
        }

        /// <summary>
        /// The pulse that writes the palette comes on every line, the dark ones too: it also starts the
        /// horizontal counter again (Manual page 1.33; Drawing page 2.11).
        /// </summary>
        [Test]
        public void PaletteWrite_GoesOnWhileThePictureIsDark()
        {
            TikiDisplay display = NewDisplay();
            display.SetVideoMode(0x80);
            Run(display, TicksPerPicture);
            Assert.That(display.PaletteApplyCount, Is.EqualTo(LinesPerPicture));
        }

        // ── Scrolling ──

        /// <summary>
        /// The scroll register is added to the line address, round at 256 (Manual pages 1.30 and 1.32).
        /// </summary>
        [Test]
        public void Scroll_MovesThePicture()
        {
            TikiDisplay display = NewDisplay();
            SetPaletteAndMode(display, Dots256);
            display.Write(3 * 128, 0x07);
            display.WriteScrollRegister(3);
            AssertEntries(Picture(display), 0, new int[] { 7, 0 }, 4, "line 3 is on top");
            display.WriteScrollRegister(4);
            AssertEntries(Picture(display), 255 * 1024, new int[] { 7, 0 }, 4, "one line more puts it at the bottom");
        }

        /// <summary>
        /// The adders stand behind the switch between the beam and the CPU, so the CPU is moved as well (Manual page 1.31, figure 4.2).
        /// </summary>
        [Test]
        public void Scroll_MovesTheAddressesOfTheCpuToo()
        {
            TikiDisplay display = NewDisplay();
            display.Write(0x0005, 0x77);
            display.WriteScrollRegister(3);
            Assert.That(display.Read(0x0005), Is.Zero);
            Assert.That(display.Read(0x8000 - (3 * 128) + 5), Is.EqualTo(0x77));
            display.Write(0x0006, 0x88);
            display.WriteScrollRegister(0);
            Assert.That(display.Read((3 * 128) + 6), Is.EqualTo(0x88));
        }

        // ── The beam ──

        /// <summary>
        /// 312 lines of 64 microseconds: 16.4 ms with a picture and 3.6 ms without (Manual page 1.34, figure 4.3).
        /// </summary>
        [Test]
        public void Pictures_Come50TimesASecond()
        {
            TikiDisplay display = NewDisplay();
            int pictures = 0;
            int lines = 0;
            long now = 0;
            long first = 0;
            long last = 0;
            display.PictureDone += () =>
            {
                if (pictures == 0)
                {
                    first = now;
                    lines = 0;
                }

                pictures++;
                last = now;
            };
            display.OnHsync += active => { if (active && pictures is > 0 and < 11) lines++; };
            while (pictures < 11 && now < 13 * TicksPerPicture)
            {
                now++;
                display.Tick();
            }

            Assert.That((last - first) / 10.0, Is.EqualTo(LinesPerPicture * TicksPerLine).Within(0.2));
            Assert.That(lines, Is.EqualTo(10 * LinesPerPicture));
            Assert.That(first, Is.EqualTo(((255 * 80) + 64) / 80.0 * TicksPerLine).Within(2), "the first picture ends with line 255");
            Assert.That(display.Capabilities.RefreshRate, Is.EqualTo(50.12).Within(0.01));
            Assert.That(display.GetDisplayStatistics().FrameCount, Is.EqualTo(11));
            Assert.That(display.HasNewFrame, Is.True);
        }

        /// <summary>
        /// The line pulse is 4.8 microseconds (Manual page 1.34, figure 4.3): word times 66 to 71 of 80 (Drawing page 2.11).
        /// </summary>
        [Test]
        public void LinePulse_Is4Point8Microseconds()
        {
            TikiDisplay display = NewDisplay();
            long now = 0;
            long up = 0;
            long down = 0;
            display.OnHsync += active =>
            {
                if (active) up = now;
                else down = now;
            };
            while (down == 0 && now < 2 * TicksPerPicture)
            {
                now++;
                display.Tick();
            }

            Assert.That(up, Is.EqualTo(66 / 80.0 * TicksPerLine).Within(1));
            Assert.That((down - up) / 4.0, Is.EqualTo(4.8).Within(0.26));
        }

        /// <summary>
        /// The picture pulse takes dark lines 20 to 23 (Drawing page 2.11, the gates on the vertical counter).
        /// </summary>
        [Test]
        public void PicturePulse_ComesTwentyLinesAfterThePicture_AndLastsFour()
        {
            TikiDisplay display = NewDisplay();
            long now = 0;
            long picture = 0;
            long up = 0;
            long down = 0;
            display.PictureDone += () => picture = now;
            display.OnVsync += active =>
            {
                if (active) up = now;
                else down = now;
            };
            while (down == 0 && now < 2 * TicksPerPicture)
            {
                now++;
                display.Tick();
            }

            Assert.That(up - picture, Is.EqualTo(20 * TicksPerLine).Within(1));
            Assert.That(down - up, Is.EqualTo(4 * TicksPerLine).Within(1));
        }

        /// <summary>
        /// The beam takes each word from memory as it gets there (Manual page 1.32): a byte written behind the beam waits for the next picture.
        /// </summary>
        [Test]
        public void Beam_ReadsMemoryAsItGoes()
        {
            TikiDisplay display = NewDisplay();
            SetPaletteAndMode(display, Dots256);
            RunToTheEndOfThePicture(display);
            RunLines(display, 56 + 100);

            display.Write(50 * 128, 0x05);
            display.Write(200 * 128, 0x06);
            RunToTheEndOfThePicture(display);
            uint[] picture = display.GetDisplayBuffer()!;
            AssertEntries(picture, 50 * 1024, new int[] { 0 }, 4, "behind the beam");
            AssertEntries(picture, 200 * 1024, new int[] { 6 }, 4, "ahead of the beam");

            RunToTheEndOfThePicture(display);
            AssertEntries(picture, 50 * 1024, new int[] { 5 }, 4, "the next picture");
        }

        // ── Reset ──

        /// <summary>
        /// The reset line goes to the sound chip, which holds the scroll value, and to nothing on the
        /// two screen drawings (Drawing pages 2.9 and 2.11): memory, palette and mode stay.
        /// </summary>
        [Test]
        public void Reset_ClearsTheScrollOnly()
        {
            TikiDisplay display = NewDisplay();
            SetPaletteAndMode(display, Dots256);
            display.Write(0, 0x09);
            display.WriteScrollRegister(5);
            display.Reset();

            Assert.That(display.PeekIndirectRegister(0, (int)TikiDisplayRegister.Scroll), Is.Zero);
            Assert.That(display.PeekIndirectRegister(0, (int)TikiDisplayRegister.Mode), Is.EqualTo(Dots256));
            Assert.That(display.Read(0), Is.EqualTo(0x09));
            AssertEntries(Picture(display), 0, new int[] { 9, 0 }, 4, "the picture is still there");
        }

        // ── What a debugger sees ──

        /// <summary>
        /// The register view shows what was written, and nothing for numbers that are no register.
        /// </summary>
        [Test]
        public void RegisterView_ShowsWhatWasWritten()
        {
            TikiDisplay display = NewDisplay();
            display.SetVideoMode(0x3A);
            display.WritePaletteRegister(0x42);
            display.WriteScrollRegister(0x99);
            Assert.That(display.PeekIndirectRegister(0, 0), Is.EqualTo(0x3A));
            Assert.That(display.PeekIndirectRegister(0, 1), Is.EqualTo(0x42));
            Assert.That(display.PeekIndirectRegister(0, 2), Is.EqualTo(0x99));
            Assert.That(display.PeekIndirectRegister(0, 3), Is.Zero);
            Assert.That(display.PeekIndirectRegister(0, 0x10), Is.EqualTo(0xFF));
            Assert.That(display.PeekIndirectRegister(0, 0x20), Is.Zero);
            Assert.That(display.PeekIndirectRegister(0, -1), Is.Zero);
            Assert.That(display.PeekIndirectRegister(1, 0), Is.Zero);
        }

        /// <summary>
        /// Each kind of write is counted.
        /// </summary>
        [Test]
        public void Writes_AreCounted()
        {
            TikiDisplay display = NewDisplay();
            display.SetVideoMode(0x10);
            display.SetVideoMode(0x20);
            display.WritePaletteRegister(1);
            display.Write(0, 1);
            display.Write(1, 1);
            display.Write(2, 1);
            Assert.That(display.ModeRegisterWriteCount, Is.EqualTo(2));
            Assert.That(display.PaletteWriteCount, Is.EqualTo(1));
            Assert.That(display.VramWriteCount, Is.EqualTo(3));
        }
    }
}
