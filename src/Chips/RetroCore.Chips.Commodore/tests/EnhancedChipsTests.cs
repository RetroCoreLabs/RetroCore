//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Commodore.Bus;
using RetroCore.Chips.Commodore.Denise;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// What Agnus 8372B and Denise 8373 have that the first chips have not. Source: Amiga Hardware Reference Manual,
    /// appendix C. What all chip sets share is in BitplaneTests, DeniseSpriteTests and PictureTimingTests.
    /// </summary>
    [TestFixture]
    public class EnhancedChipsTests
    {
        private const int Top = 0x2C;
        private const uint Black = 0xFF000000;
        private const uint White = 0xFFFFFFFF;
        private const uint Red = 0xFFFF0000;

        // A window over the whole picture with words written by hand: no memory is read.
        private static ChipSet Window(int control)
        {
            ChipSet set = new ChipSet(ChipGeneration.Enhanced);
            set.Set(AmigaRegister.BPLCON0, control);
            set.Set(AmigaRegister.BPLCON2, 0x24);
            set.Set(AmigaRegister.DIWSTRT, 0x2C81);
            set.Set(AmigaRegister.DIWSTOP, 0x2CC1);
            return set;
        }

        // The picture in which plane words were written at the start of the window of one line. Writes the register that
        // follows from each colour of "colors", then plane 2 and plane 1.
        private static uint[] LineWith(ChipSet set, int plane1, int plane2)
        {
            set.RunTo(0, 0x10);
            _ = set.Denise.HasNewFrame;
            set.RunTo(Top, 0x44);
            set.Set(AmigaRegister.BPL1DAT + 2, plane2);
            set.Set(AmigaRegister.BPL1DAT, plane1);
            while (!set.Denise.HasNewFrame) set.Clock();
            return set.Denise.GetDisplayBuffer()!;
        }

        private static uint Dot(uint[] picture, int dot, int half = 0) => ChipSet.Dot(picture, Top, dot, half);

        // A 35 ns dot, counted from the start of the window.
        private static uint FineDot(uint[] picture, int dot) =>
            picture[((Top - DeniseBase.FirstPictureLine) * 2 * FineDotDenise.WidePictureWidth) + ((0x81 - 100) * 4) + dot];

        // The first fine dot that is not black.
        private static int FirstLit(uint[] picture)
        {
            for (int i = 0; i < 1280; i++)
            {
                if (FineDot(picture, i) != Black) return i;
            }
            return -1;
        }

        // Loads the four colours of a super high resolution picture as the manual's table says: 2 bits for each part.
        private static void FineColors(ChipSet set, int register, params int[] colors)
        {
            for (int n = 0; n < 16; n++)
            {
                set.Set(AmigaRegister.COLOR00 + ((register + n) * 2), (colors[n & 3] << 2) | colors[n >> 2]);
            }
        }

        [Test]
        public void Identities()
        {
            ChipSet set = new ChipSet(ChipGeneration.Enhanced);
            Assert.That(set.Get(AmigaRegister.LISAID) & 0xFF, Is.EqualTo(0xFC));
            Assert.That(set.Get(AmigaRegister.VPOSR) & 0x7F00, Is.EqualTo(0x2000), "PAL");
        }

        [Test]
        public void SuperHighResolution_ShowsFourColours()
        {
            ChipSet set = Window(0x2240);
            // 2 bits for red, green and blue: black, white, red at two thirds, blue at one third.
            FineColors(set, 0, 0x000, 0x333, 0x200, 0x001);
            uint[] picture = LineWith(set, 0b0101_1100_0000_0001, 0b0011_1000_0000_0001);
            Assert.That(set.Denise.Capabilities.Width, Is.EqualTo(FineDotDenise.WidePictureWidth));
            uint[] expected = { Black, White, 0xFFAA0000, 0xFF000055, 0xFF000055, White, Black };
            int start = FirstLit(picture) - 1;
            for (int i = 0; i < expected.Length; i++) Assert.That(FineDot(picture, start + i), Is.EqualTo(expected[i]), "dot " + i);
            Assert.That(FineDot(picture, start + 15), Is.EqualTo(0xFF000055), "the last dot of the word");
            Assert.That(FineDot(picture, start + 16), Is.EqualTo(Black));
        }

        [Test]
        public void SuperHighResolution_HasTwoPlanes_AndNoMore()
        {
            ChipSet set = Window(0x3240);
            FineColors(set, 0, 0x000, 0x333, 0x333, 0x333);
            Assert.That(FirstLit(LineWith(set, 0xFFFF, 0xFFFF)), Is.EqualTo(-1));
        }

        /// <summary>
        /// Sprites 0 to 3 have dots of 70 ns there and colours in the same mixed form, sprites 4 to 7 are not seen.
        /// </summary>
        [TestCase(0, 32)]
        [TestCase(3, 32)]
        [TestCase(4, 0)]
        public void SuperHighResolution_Sprites(int sprite, int width)
        {
            ChipSet set = Window(0x2240);
            FineColors(set, 0, 0, 0, 0, 0);
            FineColors(set, 16, 0x000, 0x300, 0x333, 0x333);
            set.RunTo(Top, 0x30);
            set.Set(AmigaRegister.SPR0POS + (sprite * 8), 0x60);
            set.Set(AmigaRegister.SPR0POS + (sprite * 8) + 2, 0);
            set.Set(AmigaRegister.SPR0POS + (sprite * 8) + 4, 0xFFFF);
            uint[] picture = LineWith(set, 0, 0);
            int lit = 0;
            for (int i = 0; i < 1280; i++)
            {
                uint dot = FineDot(picture, i);
                if (dot == Black) continue;
                Assert.That(dot, Is.EqualTo(Red));
                lit++;
            }
            Assert.That(lit, Is.EqualTo(width));
        }

        /// <summary>
        /// SPRxCTL bit 4 is a step of 70 ns, which the first four sprites have.
        /// </summary>
        [TestCase(0, 1)]
        [TestCase(5, 0)]
        public void SpritePlace_HasAHalfStep(int sprite, int half)
        {
            int[] first = new int[2];
            for (int step = 0; step < 2; step++)
            {
                ChipSet set = Window(0x0200);
                for (int i = 17; i < 32; i++) set.Set(AmigaRegister.COLOR00 + (i * 2), 0xF00);
                set.RunTo(Top, 0x30);
                set.Set(AmigaRegister.SPR0POS + (sprite * 8), 0x60);
                set.Set(AmigaRegister.SPR0POS + (sprite * 8) + 2, step << 4);
                set.Set(AmigaRegister.SPR0POS + (sprite * 8) + 4, 0x7FFF);
                uint[] picture = LineWith(set, 0, 0);
                while (Dot(picture, 0x81 + (first[step] / 2), first[step] % 2) != Red) first[step]++;
            }
            Assert.That(first[1] - first[0], Is.EqualTo(half));
        }

        /// <summary>
        /// BRDRBLNK counts only with bit 0 of BPLCON0.
        /// </summary>
        [TestCase(0x1200, 0x20, Red)]
        [TestCase(0x1201, 0x00, Red)]
        [TestCase(0x1201, 0x20, Black)]
        public void Border_CanBeBlack(int control, int control3, uint border)
        {
            ChipSet set = Window(control);
            set.Set(AmigaRegister.COLOR00, 0xF00);
            set.Set(AmigaRegister.BPLCON3, control3);
            uint[] picture = LineWith(set, 0, 0);
            Assert.That(Dot(picture, 0x70), Is.EqualTo(border), "left of the window");
            Assert.That(Dot(picture, 0x100), Is.EqualTo(Red), "in the window");
        }

        [TestCase(0x0024, 0xFF777777)]
        [TestCase(0x0224, White)]
        public void HalfBright_CanBeSwitchedOff(int control2, uint color)
        {
            ChipSet set = Window(0x6200);
            set.Set(AmigaRegister.BPLCON2, control2);
            set.Set(AmigaRegister.COLOR00 + 2, 0xFFF);
            set.Set(AmigaRegister.BPL1DAT + 10, 0xFFFF);
            uint[] picture = LineWith(set, 0xFFFF, 0);
            int dot = 0x81;
            while (Dot(picture, dot) == Black) dot++;
            Assert.That(Dot(picture, dot), Is.EqualTo(color));
        }

        /// <summary>
        /// DIWHIGH gives both ends their ninth bit, until one of the older registers is written.
        /// </summary>
        [Test]
        public void WindowHigh_MovesBothEnds()
        {
            ChipSet set = Window(0x1201);
            set.Set(AmigaRegister.COLOR00, 0xF00);
            set.Set(AmigaRegister.BPLCON3, 0x20);
            set.Set(AmigaRegister.DIWSTRT, 0x2C10);
            set.Set(AmigaRegister.DIWSTOP, 0x2C90);
            set.Set(AmigaRegister.DIWHIGH, 0x2120);
            uint[] picture = LineWith(set, 0, 0);
            Assert.That(Dot(picture, 0x100), Is.EqualTo(Black));
            Assert.That(Dot(picture, 0x118), Is.EqualTo(Red));
            Assert.That(Dot(picture, 0x198), Is.EqualTo(Black));

            set.Set(AmigaRegister.DIWSTRT, 0x2C81);
            picture = LineWith(set, 0, 0);
            Assert.That(Dot(picture, 0x100), Is.EqualTo(Red), "the start is below $100 again");
        }

        /// <summary>
        /// The picture of 640 x 480 dots on a monitor with 31 kHz: 114 colour clocks a line, 525 lines.
        /// </summary>
        [Test]
        public void ProgrammedBeam_MakesAPictureOfItsOwnSize()
        {
            ChipSet set = Window(0x2240);
            set.Set(AmigaRegister.HTOTAL, 113);
            set.Set(AmigaRegister.VTOTAL, 524);
            set.Set(AmigaRegister.VBSTRT, 0);
            set.Set(AmigaRegister.VBSTOP, 29);
            set.Set(AmigaRegister.BEAMCON0, 0x1B88);
            _ = set.WholePicture();
            _ = set.WholePicture();
            Assert.That(set.Agnus.Beam.ClocksOfLineBefore, Is.EqualTo(114));
            Assert.That(set.Denise.Capabilities.Height, Is.InRange(480, 525));
        }
    }
}
