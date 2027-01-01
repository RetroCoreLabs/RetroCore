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
    /// At which dot of the line a register written in the middle of it is seen. The numbers are not in the
    /// Commodore manuals. H is the count (as in VHPOSR) in which Denise gets the word.
    /// </summary>
    [TestFixture(ChipGeneration.Original)]
    [TestFixture(ChipGeneration.Enhanced)]
    [TestFixture(ChipGeneration.Advanced)]
    public class PictureTimingTests
    {
        // The same picture is asked of all three chip sets.
        private readonly ChipGeneration _chips;

        public PictureTimingTests(ChipGeneration chips)
        {
            _chips = chips;
        }

        private const int Line = 100;
        private const uint List = 0x1000;
        private const uint Black = 0xFF000000;
        private const uint White = 0xFFFFFFFF;
        private const uint Red = 0xFFFF0000;
        private const uint Plane = 0x10000;

        // The copper waits for count $50 and fetches the second word of its MOVE in $54.
        private const int H = 0x54;

        // A black screen with a window, colour 1 white and sprite colour 17 red.
        private ChipSet Screen(int control)
        {
            ChipSet set = new ChipSet(_chips);
            set.Set(AmigaRegister.BPLCON0, control);
            set.Set(AmigaRegister.BPLCON2, 0x24);
            set.Set(AmigaRegister.DIWSTRT, 0x2C81);
            set.Set(AmigaRegister.DIWSTOP, 0x2CC1);
            set.Set(AmigaRegister.DDFSTRT, 0x38);
            set.Set(AmigaRegister.DDFSTOP, 0xD0);
            set.Set(AmigaRegister.COLOR00, 0x000);
            set.Set(AmigaRegister.COLOR00 + 2, 0xFFF);
            set.Set(AmigaRegister.COLOR00 + 34, 0xF00);
            set.Set(AmigaRegister.COLOR00 + 38, 0xFFF);
            return set;
        }

        // Writes one register in count H of the line, by the copper, and gives back the picture.
        private uint[] WriteAtH(ChipSet set, int register, int value)
        {
            set.Poke(List,
                AmigaRegister.BPL1PTH, (int)(Plane >> 16),
                AmigaRegister.BPL1PTH + 2, (int)(Plane & 0xFFFF),
                (Line << 8) | 0x51, 0xFFFE,
                register, value,
                0xFFFF, 0xFFFE);
            set.SetPointer(AmigaRegister.COP1LCH, List);
            // Started at the end of a picture, so that the one looked at is the first in which it writes.
            set.RunTo(310, 0x10);
            set.Set(AmigaRegister.DMACON, 0x8380);
            return set.WholePicture();
        }

        private static uint Dot(uint[] picture, int dot) => ChipSet.Dot(picture, Line, dot);

        private void SpriteByHand(ChipSet set, int start, int wordA)
        {
            set.Set(AmigaRegister.SPR0POS, start >> 1);
            set.Set(AmigaRegister.SPR0POS + 2, start & 1);
            set.Set(AmigaRegister.SPR0POS + 6, 0);
            if (wordA != 0) set.Set(AmigaRegister.SPR0POS + 4, wordA);
        }

        private int LitDots(uint[] picture, int from, int to)
        {
            int lit = 0;
            for (int dot = from; dot <= to; dot++)
            {
                if (Dot(picture, dot) != Black) lit++;
            }
            return lit;
        }

        [Test]
        public void Colour_ChangesAtTwiceTheCountLessEight()
        {
            uint[] picture = WriteAtH(Screen(0x0200), AmigaRegister.COLOR00, 0xF00);
            Assert.That(Dot(picture, (2 * H) - 9), Is.EqualTo(Black));
            // Lisa shows it one high resolution dot later (not in the Commodore documents).
            Assert.That(ChipSet.Dot(picture, Line, (2 * H) - 8, 0), Is.EqualTo(_chips == ChipGeneration.Advanced ? Black : Red));
            Assert.That(ChipSet.Dot(picture, Line, (2 * H) - 8, 1), Is.EqualTo(Red));
        }

        // A demo does this. The row of the short picture is the last one of the buffer, with no room for a second.
        [Test]
        public void InterlaceOff_OnTheLastLineOfAShortPicture_KeepsTheLineInItsRow()
        {
            ChipSet set = Screen(0x0204);
            do set.RunTo(311, 0x80);
            while (set.Agnus.Beam.LongFrame);
            set.Set(AmigaRegister.COLOR00, 0xF00);
            set.Set(AmigaRegister.BPLCON0, 0x0200);
            _ = set.Denise.HasNewFrame;
            set.Clock(227);
            Assert.That(set.Denise.HasNewFrame, Is.True);
            uint[] picture = set.Denise.GetDisplayBuffer()!;
            Assert.That(picture[picture.Length - 100], Is.EqualTo(Red));
        }

        [Test]
        public void InterlaceOn_InTheMiddleOfALine_StillFillsBothRowsOfTheLine()
        {
            ChipSet set = Screen(0x0200);
            set.RunTo(Line - 1, 0x10);
            set.Set(AmigaRegister.COLOR00, 0xF00);
            set.RunTo(Line, 0x80);
            set.Set(AmigaRegister.BPLCON0, 0x0204);
            _ = set.Denise.HasNewFrame;
            while (!set.Denise.HasNewFrame) set.Clock();
            uint[] picture = set.Denise.GetDisplayBuffer()!;
            int row = (Line - DeniseBase.FirstPictureLine) * 2;
            Assert.That(picture[(row * DeniseBase.PictureWidth) + 200], Is.EqualTo(Red));
            Assert.That(picture[((row + 1) * DeniseBase.PictureWidth) + 200], Is.EqualTo(Red));
        }

        // What a slot of the processor shows must be the same as a slot of the copper with the same count.
        // Every kind of dot is tried: background, plane, half-bright, two playfields, hold-and-modify, sprite.
        // With hold-and-modify the two dots of the slot can both keep a colour from before; then nothing changes.
        [TestCase(0x0200, 0, false, true)]
        [TestCase(0x1200, 1, false, true)]
        [TestCase(0x9200, 1, false, true)]
        [TestCase(0x6200, 63, false, true)]
        [TestCase(0x6600, 7, false, true)]
        [TestCase(0x6A00, 0x0F, false, true)]
        [TestCase(0x6A00, 0x4F, false, false)]
        [TestCase(0x6A00, 0x8F, false, false)]
        [TestCase(0x6A00, 0xCF, false, true)]
        [TestCase(0x1200, 1, true, true)]
        public void ColourFromTheProcessor_IsSeenAtTheSameDotAsFromTheCopper(int control, int planes, bool sprite, bool changes)
        {
            int seen = 0;
            for (int colour = 0; colour < 32; colour++)
            {
                int register = AmigaRegister.COLOR00 + (colour * 2);
                ChipSet copper = PlaneScreen(control, planes, sprite);
                copper.Poke(List, (Line << 8) | 0x51, 0xFFFE, register, 0x5A3, 0xFFFF, 0xFFFE);
                // With six planes the copper gets its slot later.
                copper.RunTo(0, 0x10);
                _ = copper.Denise.HasNewFrame;
                while (copper.Denise.ColorRegister(colour) != 0x5A3) copper.Clock();
                int count = copper.Agnus.Beam.Horizontal;
                Assert.That(copper.Agnus.Beam.Line, Is.EqualTo(Line));
                uint[] expected = RestOfThePicture(copper);

                ChipSet processor = PlaneScreen(control, planes, sprite);
                processor.Poke(List, 0xFFFF, 0xFFFE);
                processor.RunTo(0, 0x10);
                _ = processor.Denise.HasNewFrame;
                processor.RunTo(Line, count);
                processor.Set(register, 0x5A3);
                uint[] picture = RestOfThePicture(processor);
                for (int dot = 129; dot < 400; dot++)
                {
                    for (int half = 0; half < 2; half++)
                    {
                        Assert.That(ChipSet.Dot(picture, Line, dot, half), Is.EqualTo(ChipSet.Dot(expected, Line, dot, half)), $"colour {colour}, dot {dot}.{half}");
                    }
                }
                // The line above is the same but for the write.
                for (int dot = (2 * count) - 8; dot <= (2 * count) - 7; dot++)
                {
                    if (Dot(expected, dot) != ChipSet.Dot(expected, Line - 1, dot)) seen++;
                }
            }
            Assert.That(seen != 0, Is.EqualTo(changes), "a colour changes in the two dots of the slot");
        }

        private uint[] RestOfThePicture(ChipSet set)
        {
            while (!set.Denise.HasNewFrame) set.Clock();
            return set.Denise.GetDisplayBuffer()!;
        }

        // Every plane whose bit is set in the number is lit everywhere; all 32 colours differ. The beam is
        // at the end of the picture before, and the copper is on.
        private ChipSet PlaneScreen(int control, int planes, bool sprite)
        {
            ChipSet set = Screen(control);
            for (int i = 0; i < 32; i++) set.Set(AmigaRegister.COLOR00 + (i * 2), 0x123 + (i * 0x71));
            bool high = (control & 0x8000) != 0;
            if (high)
            {
                set.Set(AmigaRegister.DDFSTRT, 0x3C);
                set.Set(AmigaRegister.DDFSTOP, 0xD4);
            }
            // Every line shows the same words again.
            set.Set(AmigaRegister.BPL1MOD, high ? -80 : -40);
            set.Set(AmigaRegister.BPL1MOD + 2, high ? -80 : -40);
            Fill(set);
            for (int plane = 0; plane < 6; plane++)
            {
                set.SetPointer(AmigaRegister.BPL1PTH + (plane * 4), (planes & (1 << plane)) != 0 ? Plane : Plane + 0x8000);
            }
            if ((control & 0x0800) != 0)
            {
                // Hold-and-modify: colour register, new blue, new red, new green, so that the kept colour is
                // another one after every dot. Bits 6 and 7 of the number say with which of them it begins.
                int shift = planes >> 6;
                int five = (0x55555 >> shift) & 0xFFFF;
                int six = (0x33333 >> shift) & 0xFFFF;
                for (uint i = 0; i < 40; i += 2)
                {
                    set.Poke(Plane + 0xC000 + i, five);
                    set.Poke(Plane + 0xD000 + i, six);
                }
                set.SetPointer(AmigaRegister.BPL1PTH + 16, Plane + 0xC000);
                set.SetPointer(AmigaRegister.BPL1PTH + 20, Plane + 0xD000);
            }
            if (sprite) SpriteByHand(set, 156, 0xFFFF);
            set.SetPointer(AmigaRegister.COP1LCH, List);
            set.RunTo(310, 0x10);
            set.Set(AmigaRegister.DMACON, 0x8380);
            return set;
        }

        [Test]
        public void WindowStart_CountsFromTwiceTheCountLessSix()
        {
            for (int start = (2 * H) - 7; start <= (2 * H) - 6; start++)
            {
                ChipSet set = Screen(0x1200);
                // On the lines before the window does not open: a start at 1 is not met.
                set.Set(AmigaRegister.DIWSTRT, 0x2C01);
                Fill(set);
                uint[] picture = WriteAtH(set, AmigaRegister.DIWSTRT, 0x2C00 | start);
                Assert.That(Dot(picture, 200), Is.EqualTo(start == (2 * H) - 6 ? White : Black), $"start {start}");
            }
        }

        [Test]
        public void PlanePriority_ChangesAtTwiceTheCountLessSix()
        {
            // Two playfields. Colour 1 is white, colour 9 red; both planes are lit everywhere.
            ChipSet set = Screen(0x2600);
            set.Set(AmigaRegister.COLOR00 + 18, 0xF00);
            set.Set(AmigaRegister.BPL1MOD, -40);
            set.Set(AmigaRegister.BPL1MOD + 2, -40);
            Fill(set);
            set.SetPointer(AmigaRegister.BPL1PTH + 4, Plane);
            uint[] picture = WriteAtH(set, AmigaRegister.BPLCON2, 0x40);
            Assert.That(Dot(picture, (2 * H) - 7), Is.EqualTo(White));
            Assert.That(Dot(picture, (2 * H) - 6), Is.EqualTo(Red));
        }

        [Test]
        public void SpritePosition_OldAndNewAreBothComparedAtTwiceTheCountLessSeven()
        {
            const int Meeting = (2 * H) - 7;
            Assert.Multiple(() =>
            {
                // The new place: SPRxPOS holds even places, bit 0 stays in SPRxCTL.
                Assert.That(MovedSprite(300 | 1, Meeting), Is.EqualTo(16), "new place at the meeting dot");
                Assert.That(MovedSprite(300 | 1, Meeting - 2), Is.Zero, "new place already passed");
                Assert.That(MovedSprite(Meeting, 400 | 1), Is.EqualTo(16), "old place at the meeting dot");
                Assert.That(MovedSprite(Meeting + 2, 400 | 1), Is.Zero, "old place no longer counts");
            });
        }

        // How many dots of the sprite are seen left of dot 250.
        private int MovedSprite(int before, int after)
        {
            ChipSet set = Screen(0x1200);
            SpriteByHand(set, before, 0xFFFF);
            return LitDots(WriteAtH(set, AmigaRegister.SPR0POS, after >> 1), 129, 250);
        }

        [TestCase((2 * H) - 8, 16)]
        [TestCase((2 * H) - 7, 0)]
        public void SpriteWord_NewOneIsShownFromTwiceTheCountLessSeven(int start, int dots)
        {
            ChipSet set = Screen(0x1200);
            SpriteByHand(set, start, 0xFFFF);
            uint[] picture = WriteAtH(set, AmigaRegister.SPR0POS + 4, 0x0000);
            Assert.That(LitDots(picture, 129, 448), Is.EqualTo(dots));
        }

        [TestCase((2 * H) - 7, 0)]
        [TestCase((2 * H) - 6, 16)]
        [TestCase((2 * H) - 5, 0)]
        [TestCase((2 * H) - 4, 16)]
        public void SpriteSwitchedOnInTheLine_StartsFromTwiceTheCountLessSix_ButNotOneDotLater(int start, int dots)
        {
            ChipSet set = Screen(0x1200);
            SpriteByHand(set, start, 0);
            uint[] picture = WriteAtH(set, AmigaRegister.SPR0POS + 4, 0xFFFF);
            Assert.That(LitDots(picture, 129, 448), Is.EqualTo(dots));
        }

        private void Fill(ChipSet set)
        {
            for (uint i = 0; i < 0x4000; i += 2) set.Poke(Plane + i, 0xFFFF);
        }
    }
}
