//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Reflection;
using NUnit.Framework;
using RetroCore.Chips.Commodore.Bus;
using RetroCore.Chips.Commodore.Denise;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// What Lisa has that the first Denise has not, in pictures made together with Alice. Source: AA chip set
    /// specification. What both chips share is in BitplaneTests, DeniseSpriteTests and PictureTimingTests, which
    /// run on both.
    /// </summary>
    [TestFixture]
    public class LisaTests
    {
        private const uint List = 0x1000;
        private const uint Empty = 0x8000;
        private const uint Sprite0 = 0x9000;
        private const uint Planes = 0x100000;
        private const uint PlaneSize = 0x10000;
        private const uint Black = 0xFF000000;
        private const uint White = 0xFFFFFFFF;
        private const uint Red = 0xFFFF0000;
        private const int Top = 0x2C;

        // The normal window, with the pointers of eight planes and eight sprites put back in every picture.
        private static ChipSet Display(int control, int fetchMode = 0, int start = 0x38, int stop = 0xD0)
        {
            ChipSet set = new ChipSet(ChipGeneration.Advanced);
            int[] list = new int[(16 * 4) + 2];
            for (int i = 0; i < 16; i++)
            {
                uint address = i < 8 ? Planes + ((uint)i * PlaneSize) : i == 8 ? Sprite0 : Empty;
                int register = (i < 8 ? AmigaRegister.BPL1PTH : AmigaRegister.SPR0PTH - 32) + (i * 4);
                list[i * 4] = register;
                list[(i * 4) + 1] = (int)(address >> 16);
                list[(i * 4) + 2] = register + 2;
                list[(i * 4) + 3] = (int)(address & 0xFFFF);
            }
            list[^2] = 0xFFFF;
            list[^1] = 0xFFFE;
            set.Poke(List, list);
            set.SetPointer(AmigaRegister.COP1LCH, List);
            set.Set(AmigaRegister.FMODE, fetchMode);
            set.Set(AmigaRegister.BPLCON0, control);
            set.Set(AmigaRegister.BPLCON2, 0x24);
            set.Set(AmigaRegister.DIWSTRT, 0x2C81);
            set.Set(AmigaRegister.DIWSTOP, 0x2CC1);
            set.Set(AmigaRegister.DDFSTRT, start);
            set.Set(AmigaRegister.DDFSTOP, stop);
            set.Set(AmigaRegister.DMACON, 0x83A0);
            return set;
        }

        // Palette entry n of 256, 24 bits, as a program loads it: bank, high halves, low halves.
        private static void Color(ChipSet set, int index, int color)
        {
            int bank = (index >> 5) << 13;
            int register = AmigaRegister.COLOR00 + ((index & 31) * 2);
            set.Set(AmigaRegister.BPLCON3, bank | 0x0C00);
            set.Set(register, ((color >> 12) & 0xF00) | ((color >> 8) & 0x0F0) | ((color >> 4) & 0x00F));
            set.Set(AmigaRegister.BPLCON3, bank | 0x0E00);
            set.Set(register, ((color >> 8) & 0xF00) | ((color >> 4) & 0x0F0) | (color & 0x00F));
            set.Set(AmigaRegister.BPLCON3, 0x0C00);
        }

        // The first dots of the first line, each with its number in up to eight planes.
        private static void Dots(ChipSet set, params int[] numbers)
        {
            for (int plane = 0; plane < 8; plane++)
            {
                int word = 0;
                for (int i = 0; i < numbers.Length; i++) word |= ((numbers[i] >> plane) & 1) << (15 - i);
                set.Poke(Planes + ((uint)plane * PlaneSize), word);
            }
        }

        private static uint Dot(uint[] picture, int dot, int half = 0) => ChipSet.Dot(picture, Top, 0x81 + dot, half);

        private static int Lit(uint[] picture, uint background = Black)
        {
            int lit = 0;
            for (int i = 0; i < picture.Length; i++)
            {
                if (picture[i] != background) lit++;
            }
            return lit;
        }

        [Test]
        public void WithoutPictureData_TheShiftersStopCounting()
        {
            // They counted on for ever, and after 76 seconds without a picture the number went below zero.
            ChipSet set = new ChipSet(ChipGeneration.Advanced);
            set.Clock(10 * 227);
            string before = ShifterPlaces(set.Denise);
            set.Clock(10 * 227);
            Assert.That(ShifterPlaces(set.Denise), Is.EqualTo(before));
        }

        private static string ShifterPlaces(DeniseBase chip)
        {
            string places = "";
            string[] names = { "_odd", "_even" };
            for (int i = 0; i < names.Length; i++)
            {
                object shifter = typeof(Lisa).GetField(names[i], BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(chip)!;
                places += shifter.GetType().GetField("Place")!.GetValue(shifter) + " ";
            }
            return places;
        }

        [Test]
        public void Identity_IsThatOfLisa()
        {
            Assert.That(new ChipSet(ChipGeneration.Advanced).Get(AmigaRegister.LISAID), Is.EqualTo(0x00F8));
        }

        [Test]
        public void EightPlanes_Give256ColoursOf24Bits()
        {
            ChipSet set = Display(0x0010);
            Color(set, 0xA5, 0x123456);
            Color(set, 0xFF, 0xFEDCBA);
            Dots(set, 0xA5, 0xFF);
            uint[] picture = set.WholePicture();
            Assert.That(Dot(picture, 0), Is.EqualTo(0xFF123456));
            Assert.That(Dot(picture, 1), Is.EqualTo(0xFFFEDCBA));
        }

        [Test]
        public void ColourRegisters_CanBeReadWithRdram()
        {
            ChipSet set = Display(0x0010);
            Color(set, 0xA5, 0x123456);
            set.Set(AmigaRegister.BPLCON2, 0x0124);
            set.Set(AmigaRegister.BPLCON3, 0xA000);
            set.Clock(2);
            Assert.That(set.Get(AmigaRegister.COLOR00 + 10), Is.EqualTo(0x135));
            set.Set(AmigaRegister.BPLCON3, 0xA200);
            set.Clock(2);
            Assert.That(set.Get(AmigaRegister.COLOR00 + 10), Is.EqualTo(0x246));
        }

        [Test]
        public void ColourMask_ChangesTheNumberOfThePlanes()
        {
            ChipSet set = Display(0x1200);
            Color(set, 0x80, 0x00FF00);
            Color(set, 0x81, 0xFF0000);
            set.Set(AmigaRegister.BPLCON4, 0x8011);
            Dots(set, 1, 0);
            uint[] picture = set.WholePicture();
            Assert.That(Dot(picture, 0), Is.EqualTo(Red));
            Assert.That(Dot(picture, 1), Is.EqualTo(0xFF00FF00));
            Assert.That(ChipSet.Dot(picture, Top, 0x70), Is.EqualTo(Black), "the border has colour 0");
        }

        [Test]
        public void HoldAndModifyWithEightPlanes_ChangesSixBitsOfOnePart()
        {
            ChipSet set = Display(0x0810);
            Color(set, 3, 0x818283);
            // Colour 3; then blue, red and green to $FC, whose low two bits stay as they were.
            Dots(set, 3 << 2, 0xFC | 1, 0xFC | 2, 0xFC | 3);
            uint[] picture = set.WholePicture();
            Assert.That(Dot(picture, 0), Is.EqualTo(0xFF818283));
            Assert.That(Dot(picture, 1), Is.EqualTo(0xFF8182FF));
            Assert.That(Dot(picture, 2), Is.EqualTo(0xFFFD82FF));
            Assert.That(Dot(picture, 3), Is.EqualTo(0xFFFDFEFF));
        }

        [Test]
        public void SixPlanesWithoutHalfBright_Give64Colours()
        {
            ChipSet set = Display(0x6200);
            Color(set, 1, 0x808080);
            Color(set, 33, 0x123456);
            Dots(set, 33);
            Assert.That(Dot(set.WholePicture(), 0), Is.EqualTo(0xFF404040));
            set.Set(AmigaRegister.BPLCON2, 0x0224);
            Assert.That(Dot(set.WholePicture(), 0), Is.EqualTo(0xFF123456));
        }

        // Playfield 2 is planes 2, 4, 6 and 8, and its colours begin where PF2OF says.
        [TestCase(0x0C00, 8 + 9)]
        [TestCase(0x1000, 16 + 9)]
        [TestCase(0x1C00, 128 + 9)]
        public void TwoPlayfieldsOfFourPlanes(int control3, int color)
        {
            ChipSet set = Display(0x0610);
            Color(set, 15, 0x0000FF);
            Color(set, color, 0xFF0000);
            set.Set(AmigaRegister.BPLCON3, control3);
            Dots(set, 0x82, 0x55, 0xFF);
            uint[] picture = set.WholePicture();
            Assert.That(Dot(picture, 0), Is.EqualTo(Red));
            Assert.That(Dot(picture, 1), Is.EqualTo(0xFF0000FF));
            Assert.That(Dot(picture, 2), Is.EqualTo(0xFF0000FF), "playfield 1 is in front");
        }

        // The same picture for every width of a fetch: a lit dot at each end of the line.
        [TestCase(0x1200, 0, 0x38, 0xD0, 40)]
        [TestCase(0x1200, 1, 0x38, 0xC8, 40)]
        [TestCase(0x1200, 2, 0x38, 0xC8, 40)]
        [TestCase(0x1200, 3, 0x38, 0xB8, 40)]
        [TestCase(0x9200, 0, 0x3C, 0xD4, 80)]
        [TestCase(0x9200, 1, 0x38, 0xD0, 80)]
        [TestCase(0x9200, 3, 0x38, 0xC8, 80)]
        [TestCase(0x8210, 3, 0x38, 0xC8, 80)]
        public void Line_HasBothItsEnds(int control, int fetchMode, int start, int stop, int bytes)
        {
            ChipSet set = Display(control, fetchMode, start, stop);
            Color(set, 1, 0xFFFFFF);
            set.Poke(Planes, 0x8000);
            // With FMODE 2 the first word of a long comes twice, so the last word shown is the one before.
            set.Poke(Planes + (uint)bytes - (fetchMode == 2 ? 4u : 2u), 0x0001);
            uint[] picture = set.WholePicture();
            int dots = bytes * 8;
            int high = dots / 640;
            Assert.That(Dot(picture, 0), Is.EqualTo(White));
            Assert.That(Dot(picture, 319, 1), Is.EqualTo(White));
            // A dot of low resolution is two wide, and each line is there twice.
            int width = high == 1 ? 1 : 2;
            Assert.That(Lit(picture), Is.EqualTo((fetchMode == 2 ? 4 : 2) * width * 2));
        }

        [Test]
        public void MorePlanesThanTheFetchAllows_ShowNothing()
        {
            ChipSet set = Display(0x8210, 0, 0x3C, 0xD4);
            Color(set, 1, 0xFFFFFF);
            Array.Fill(set.Ram, (byte)0xFF, (int)Planes, 0x5000);
            Assert.That(Lit(set.WholePicture()), Is.Zero);
        }

        // Alice fetches nothing then, but a word that the copper writes is not shown either.
        [TestCase(0xC200, 16 * 2)]
        [TestCase(0xD200, 0)]
        public void WordWrittenByHand_IsShownOnlyWithAPossiblePlaneCount(int control, int lit)
        {
            ChipSet set = Display(control);
            Color(set, 1, 0xFFFFFF);
            set.Set(AmigaRegister.DMACON, 0x0100);
            set.Poke(List + 128, 0x6461, 0xFFFE, AmigaRegister.BPL1DAT, 0xFFFF, 0xFFFF, 0xFFFE);
            Assert.That(Lit(set.WholePicture()), Is.EqualTo(lit));
        }

        [Test]
        public void SuperHighResolution_ShowsEveryDot_InAPictureOfTwiceTheWidth()
        {
            ChipSet set = Display(0x1240, 3, 0x38, 0xD0);
            Color(set, 1, 0xFFFFFF);
            set.Poke(Planes, 0b1101_0000_0000_0001);
            uint[] picture = set.WholePicture();
            Assert.That(set.Denise.Capabilities.Width, Is.EqualTo(1504));
            Assert.That(set.Denise.Capabilities.YFactor, Is.EqualTo(2), "the shape of the picture stays");
            Assert.That(picture.Length, Is.EqualTo(1504 * 572));
            for (int row = 0; row < 2; row++)
            {
                string dots = "";
                for (int i = 0; i < 18; i++) dots += WideDot(picture, row, i) == White ? '1' : '0';
                Assert.That(dots, Is.EqualTo("110100000000000100"), "row " + row);
            }
        }

        [Test]
        public void SwitchedOffAgain_ThePictureHasItsUsualWidth()
        {
            ChipSet set = Display(0x1240, 3, 0x38, 0xD0);
            _ = set.WholePicture();
            set.Set(AmigaRegister.BPLCON0, 0x9200);
            uint[] picture = set.WholePicture();
            Assert.That(set.Denise.Capabilities.Width, Is.EqualTo(DeniseBase.PictureWidth));
            Assert.That(set.Denise.Capabilities.YFactor, Is.EqualTo(1));
            Assert.That(picture.Length, Is.EqualTo(DeniseBase.PictureWidth * DeniseBase.PictureHeight));
        }

        /// <summary>
        /// The width of the dots changes in the middle of a line: the dots before it stay, as two each, and so do the
        /// lines without super high resolution.
        /// </summary>
        [Test]
        public void SuperHighResolution_FromTheMiddleOfALineOn_KeepsWhatIsDrawn()
        {
            ChipSet set = Display(0x0200);
            Color(set, 0, 0xFF0000);
            set.RunTo(0, 0x10);
            _ = set.Denise.HasNewFrame;
            set.RunTo(Top, 0x80);
            set.Set(AmigaRegister.BPLCON0, 0x0240);
            Color(set, 0, 0xFFFFFF);
            set.RunTo(Top + 1, 0x20);
            set.Set(AmigaRegister.BPLCON0, 0x0200);
            while (!set.Denise.HasNewFrame) set.Clock();
            uint[] picture = set.Denise.GetDisplayBuffer()!;
            Assert.That(set.Denise.Capabilities.Width, Is.EqualTo(1504));
            int row = (Top - DeniseBase.FirstPictureLine) * 2 * 1504;
            int whites = 0;
            for (int i = 0; i < 1504; i++) if (picture[row + i] == White) whites++;
            Assert.That(picture[row], Is.EqualTo(Red), "drawn before");
            Assert.That(picture[row + 1503], Is.EqualTo(White), "drawn after");
            // From count $80 or the one after it to $F1, eight dots each; the colour is seen one 70 ns dot late.
            Assert.That(whites, Is.InRange((0xF1 - 0x80) * 8, (0xF1 - 0x80 + 1) * 8));
            for (int i = 0; i < 1504; i++)
            {
                Assert.That(picture[row - 1504 + i], Is.EqualTo(Red), "the line above");
                Assert.That(picture[row + (2 * 1504) + i], Is.EqualTo(White), "the line below");
            }
        }

        // A 35 ns dot, counted from the left edge of the window.
        private static uint WideDot(uint[] picture, int row, int dot)
        {
            return picture[((((Top - DeniseBase.FirstPictureLine) * 2) + row) * 1504) + ((0x81 - 100) * 4) + dot];
        }

        // One step is 35 ns: bits 9 and 8, then 3 to 0, then 11 and 10. Four steps are a low resolution dot.
        [TestCase(0x0000, 0, 0)]
        [TestCase(0x0200, 0, 1)]
        [TestCase(0x0001, 1, 0)]
        [TestCase(0x0400, 16, 0)]
        [TestCase(0x0800, 32, 0)]
        [TestCase(0x0E0F, 63, 1)]
        public void Scroll_GoesInFineStepsOverTheWholeFetch(int control1, int dot, int half)
        {
            ChipSet set = Display(0x1200, 3, 0x38, 0xB8);
            Color(set, 1, 0xFFFFFF);
            set.Set(AmigaRegister.BPLCON1, control1);
            set.Poke(Planes, 0x8000);
            uint[] picture = set.WholePicture();
            Assert.That(Dot(picture, dot, half), Is.EqualTo(White));
            Assert.That(Dot(picture, half == 0 ? dot : dot + 1, 1 - half), Is.EqualTo(White));
            Assert.That(Lit(picture), Is.EqualTo(4));
        }

        // A sprite on the first line, one row: control words and data as one fetch each.
        private static void OneSprite(ChipSet set, int width, int control2, params int[] words)
        {
            int position = (Top << 8) | (0x80 >> 1);
            int step = width / 16;
            set.Poke(Sprite0, new int[step * 6]);
            set.Poke(Sprite0, position);
            set.Poke(Sprite0 + ((uint)step * 2), ((Top + 1) << 8) | control2);
            set.Poke(Sprite0 + ((uint)step * 4), words);
        }

        [TestCase(0, 16)]
        [TestCase(4, 32)]
        [TestCase(12, 64)]
        public void Sprite_IsAsWideAsItsFetch(int fetchMode, int width)
        {
            ChipSet set = Display(0x1200, fetchMode);
            Color(set, 17, 0xFF0000);
            int[] words = new int[width / 16];
            Array.Fill(words, 0xFFFF);
            OneSprite(set, width, 0, words);
            uint[] picture = set.WholePicture();
            Assert.That(Dot(picture, 0), Is.EqualTo(Red));
            Assert.That(Dot(picture, width - 1, 1), Is.EqualTo(Red));
            Assert.That(Lit(picture), Is.EqualTo(width * 2 * 2));
        }

        // SPRES, bits 7 and 6 of BPLCON3: 140, 70 or 35 ns for a dot of the sprite.
        [TestCase(0x0C40, 0x1200, 32)]
        [TestCase(0x0C80, 0x1200, 16)]
        [TestCase(0x0CC0, 0x1200, 8)]
        [TestCase(0x0C00, 0x9200, 32)]
        [TestCase(0x0C00, 0x1240, 16)]
        public void SpriteDots_HaveTheirOwnWidth(int control3, int control, int halfDots)
        {
            ChipSet set = Display(control);
            Color(set, 17, 0xFF0000);
            set.Set(AmigaRegister.BPLCON3, control3);
            OneSprite(set, 16, 0, 0xFFFF);
            uint[] picture = set.WholePicture();
            // Two rows, and in super high resolution two dots of the picture for 70 ns.
            Assert.That(Lit(picture), Is.EqualTo(halfDots * 2 * (picture.Length / (DeniseBase.PictureWidth * DeniseBase.PictureHeight))));
        }

        [Test]
        public void Sprite_StartsInTheMiddleOfADot()
        {
            ChipSet set = Display(0x1200);
            Color(set, 17, 0xFF0000);
            OneSprite(set, 16, 0x10, 0x8000);
            uint[] picture = set.WholePicture();
            Assert.That(Dot(picture, 0, 0), Is.EqualTo(Black));
            Assert.That(Dot(picture, 0, 1), Is.EqualTo(Red));
            Assert.That(Dot(picture, 1, 0), Is.EqualTo(Red));
            Assert.That(Lit(picture), Is.EqualTo(4));
        }

        [Test]
        public void SpriteColours_BeginWhereBplcon4Says()
        {
            ChipSet set = Display(0x1200);
            Color(set, 0xA1, 0xFF0000);
            Color(set, 0x71, 0x00FF00);
            set.Set(AmigaRegister.BPLCON4, 0x00A7);
            OneSprite(set, 16, 0, 0x8000);
            Assert.That(Dot(set.WholePicture(), 0), Is.EqualTo(Red));

            // The same words for sprite 1.
            set.Poke(List + (8 * 8) + 2, (int)(Empty >> 16), AmigaRegister.SPR0PTH + 2, (int)(Empty & 0xFFFF));
            set.Poke(List + (9 * 8) + 2, (int)(Sprite0 >> 16), AmigaRegister.SPR0PTH + 6, (int)(Sprite0 & 0xFFFF));
            set.WholePicture();
            Assert.That(Dot(set.WholePicture(), 0), Is.EqualTo(0xFF00FF00));
        }

        // The border bits of BPLCON3 act only with ECSENA, bit 0 of BPLCON0.
        [TestCase(0x1200, 0x0C22, 0xFF00FF00, 0xFF00FF00)]
        [TestCase(0x1201, 0x0C20, Black, Black)]
        [TestCase(0x1201, 0x0C02, Red, 0xFF00FF00)]
        [TestCase(0x1201, 0x0C22, Red, Black)]
        public void Border_CanBeBlackAndShowSprites(int control, int control3, uint atSprite, uint beside)
        {
            ChipSet set = Display(control);
            Color(set, 0, 0x00FF00);
            Color(set, 17, 0xFF0000);
            set.Set(AmigaRegister.BPLCON3, control3);
            OneSprite(set, 16, 0, 0xFFFF);
            set.Poke(Sprite0, (Top << 8) | (0x70 >> 1));
            uint[] picture = set.WholePicture();
            Assert.That(ChipSet.Dot(picture, Top, 0x72), Is.EqualTo(atSprite));
            Assert.That(ChipSet.Dot(picture, Top + 1, 0x72), Is.EqualTo(beside));
        }

        [Test]
        public void WindowHigh_GivesStepsOf70Nanoseconds()
        {
            ChipSet set = Display(0x1200);
            Color(set, 1, 0xFFFFFF);
            Array.Fill(set.Ram, (byte)0xFF, (int)Planes, 40);
            // Line $2C to $12C, dot $81 and a half to $1A1 and a half.
            set.Set(AmigaRegister.DIWSTOP, 0x2CA1);
            set.Set(AmigaRegister.DIWHIGH, 0x3110);
            uint[] picture = set.WholePicture();
            Assert.That(Dot(picture, 0, 0), Is.EqualTo(Black));
            Assert.That(Dot(picture, 0, 1), Is.EqualTo(White));
            Assert.That(ChipSet.Dot(picture, Top, 0x1A1, 0), Is.EqualTo(White));
            Assert.That(ChipSet.Dot(picture, Top, 0x1A1, 1), Is.EqualTo(Black));
        }

        // The planes match only where plane 8 has the asked value.
        [TestCase(0x80, 0x02, 0x80, true)]
        [TestCase(0x80, 0x02, 0x00, false)]
        [TestCase(0x40, 0x00, 0x40, false)]
        public void Collisions_LookAtPlanes7And8(int enable, int match, int number, bool meets)
        {
            ChipSet set = Display(0x0010);
            OneSprite(set, 16, 0, 0x8000);
            set.Set(AmigaRegister.CLXCON, 0);
            set.Clock(2);
            set.Set(AmigaRegister.CLXCON2, enable | match);
            Dots(set, number);
            set.WholePicture();
            _ = set.Get(AmigaRegister.CLXDAT);
            set.WholePicture();
            int group = enable == 0x80 ? 0x0020 : 0x0002;
            Assert.That((set.Get(AmigaRegister.CLXDAT) & group) != 0, Is.EqualTo(meets));
        }
    }
}
