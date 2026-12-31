//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Commodore.Bus;
using RetroCore.Chips.Commodore.Denise;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// Sprites in the picture and in the collision register. Amiga Hardware Reference Manual, chapters 4
    /// and 7. The window is the normal one, $2C81 to $2CC1.
    /// </summary>
    [TestFixture(ChipGeneration.Original)]
    [TestFixture(ChipGeneration.Enhanced)]
    [TestFixture(ChipGeneration.Advanced)]
    public class DeniseSpriteTests
    {
        // The same picture is asked of all three chip sets.
        private readonly ChipGeneration _chips;

        public DeniseSpriteTests(ChipGeneration chips)
        {
            _chips = chips;
        }

        private const uint Planes = 0x20000;
        private const uint PlaneSize = 0x4000;
        private const uint SpriteLists = 0x10000;
        private const int Line = 100;

        // The position whose first dot is the first dot of the window.
        private const int LeftEdge = 0x80;

        // Colour register n holds this value, so a dot tells which register it came from.
        private static uint Color(int register) => 0xFF000000 | ((uint)(register >> 4) * 0x110000) | ((uint)(register & 15) * 0x1100);

        // The pointers are not put back by the chip, so a small copper list does it, as programs do.
        private ChipSet Display(int control, bool high = false)
        {
            ChipSet set = new ChipSet(_chips);
            int[] list = new int[(14 * 4) + 2];
            for (int i = 0; i < 14; i++)
            {
                int register = i < 6 ? AmigaRegister.BPL1PTH + (i * 4) : AmigaRegister.SPR0PTH + ((i - 6) * 4);
                uint address = i < 6 ? Planes + ((uint)i * PlaneSize) : SpriteLists + ((uint)(i - 6) * 0x100);
                list[i * 4] = register;
                list[(i * 4) + 1] = (int)(address >> 16);
                list[(i * 4) + 2] = register + 2;
                list[(i * 4) + 3] = (int)(address & 0xFFFF);
            }
            list[^2] = 0xFFFF;
            list[^1] = 0xFFFE;
            set.Poke(0x1000, list);
            set.SetPointer(AmigaRegister.COP1LCH, 0x1000);
            set.Set(AmigaRegister.BPLCON0, control);
            set.Set(AmigaRegister.BPLCON2, 0x24);
            set.Set(AmigaRegister.DIWSTRT, 0x2C81);
            set.Set(AmigaRegister.DIWSTOP, 0x2CC1);
            set.Set(AmigaRegister.DDFSTRT, high ? 0x3C : 0x38);
            set.Set(AmigaRegister.DDFSTOP, high ? 0xD4 : 0xD0);
            for (int i = 0; i < 32; i++) set.Set(AmigaRegister.COLOR00 + (i * 2), ((i >> 4) << 8) | ((i & 15) << 4));
            set.Set(AmigaRegister.DMACON, 0x83A0);
            return set;
        }

        // A sprite of one line.
        private void Sprite(ChipSet set, int number, int start, int wordA, int wordB, int control = 0)
        {
            set.Poke(SpriteLists + ((uint)number * 0x100), (Line << 8) | (start >> 1), ((Line + 1) << 8) | control | (start & 1), wordA, wordB, 0, 0);
        }

        // The first words of the planes on the sprite's line.
        private void PlaneWords(ChipSet set, int bytesPerLine, params int[] words)
        {
            for (int i = 0; i < words.Length; i++) set.Poke(Planes + ((uint)i * PlaneSize) + (uint)((Line - 0x2C) * bytesPerLine), words[i]);
        }

        private static uint Dot(uint[] picture, int fromLeft, int line = Line, int half = 0) => ChipSet.Dot(picture, line, 0x81 + fromLeft, half);

        [Test]
        public void Position_CountsLowResolutionDots_AndTheWindowCutsTheRest()
        {
            ChipSet set = Display(0x1200);
            Sprite(set, 0, LeftEdge + 11, 0x8001, 0);
            // Ten dots lie left of the window: dots 10 and 15 of the sprite are 0 and 5 of the picture.
            Sprite(set, 2, LeftEdge - 10, 0xFFE1, 0);
            uint[] picture = set.WholePicture();
            Assert.Multiple(() =>
            {
                Assert.That(Dot(picture, 11), Is.EqualTo(Color(17)));
                Assert.That(Dot(picture, 11, half: 1), Is.EqualTo(Color(17)));
                Assert.That(Dot(picture, 26), Is.EqualTo(Color(17)));
                Assert.That(Dot(picture, 0), Is.EqualTo(Color(21)));
                Assert.That(Dot(picture, 1), Is.EqualTo(Color(0)));
                Assert.That(Dot(picture, 5), Is.EqualTo(Color(21)));
            });
            Assert.That(CountLit(picture), Is.EqualTo(4 * 4), "four dots, each two wide and two high, and nothing else");
        }

        [Test]
        public void EachPair_HasItsThreeColours()
        {
            ChipSet set = Display(0x1200);
            for (int i = 0; i < 8; i++) Sprite(set, i, LeftEdge + (i * 16), 0x5000, 0x3000);
            uint[] picture = set.WholePicture();
            Assert.Multiple(() =>
            {
                for (int i = 0; i < 8; i++)
                {
                    int first = 16 + ((i >> 1) * 4);
                    Assert.That(Dot(picture, i * 16), Is.EqualTo(Color(0)), "sprite " + i);
                    Assert.That(Dot(picture, (i * 16) + 1), Is.EqualTo(Color(first + 1)), "sprite " + i);
                    Assert.That(Dot(picture, (i * 16) + 2), Is.EqualTo(Color(first + 2)), "sprite " + i);
                    Assert.That(Dot(picture, (i * 16) + 3), Is.EqualTo(Color(first + 3)), "sprite " + i);
                }
            });
        }

        [Test]
        public void LowerSprite_IsInFront()
        {
            ChipSet set = Display(0x1200);
            Sprite(set, 0, LeftEdge, 0x8000, 0);
            Sprite(set, 1, LeftEdge, 0, 0xC000);
            Sprite(set, 2, LeftEdge, 0xE000, 0xE000);
            uint[] picture = set.WholePicture();
            Assert.That(Dot(picture, 0), Is.EqualTo(Color(17)));
            Assert.That(Dot(picture, 1), Is.EqualTo(Color(18)));
            Assert.That(Dot(picture, 2), Is.EqualTo(Color(23)));
        }

        [Test]
        public void AttachedPair_Has15Colours()
        {
            ChipSet set = Display(0x1200);
            // Dot n has number n: bits 0 and 1 from sprite 2, bits 2 and 3 from sprite 3.
            Sprite(set, 2, LeftEdge, 0x5555, 0x3333);
            Sprite(set, 3, LeftEdge, 0x0F0F, 0x00FF, control: 0x80);
            uint[] picture = set.WholePicture();
            Assert.Multiple(() =>
            {
                Assert.That(Dot(picture, 0), Is.EqualTo(Color(0)));
                for (int i = 1; i < 16; i++) Assert.That(Dot(picture, i), Is.EqualTo(Color(16 + i)), "number " + i);
            });
        }

        [Test]
        public void AttachBitInTheEvenSprite_DoesNothing()
        {
            ChipSet set = Display(0x1200);
            set.Set(AmigaRegister.DMACON, 0x0020);
            SkipFirstPicture(set);
            // By hand, the even sprite last: fetched words would write the odd sprite's bit after it.
            for (int sprite = 1; sprite >= 0; sprite--)
            {
                int registers = AmigaRegister.SPR0POS + (sprite * 8);
                set.Set(registers, LeftEdge >> 1);
                set.Set(registers + 2, sprite == 0 ? 0x80 : 0);
                set.Set(registers + 6, 0);
                set.Set(registers + 4, 0x8000);
            }
            Assert.That(Dot(RestOfPicture(set), 0), Is.EqualTo(Color(17)));
        }

        // Manual, table 7-1. Sprites 0, 2, 4 and 6 lie side by side on a playfield that is lit everywhere.
        [TestCase(0, 0)]
        [TestCase(1, 1)]
        [TestCase(2, 2)]
        [TestCase(3, 3)]
        [TestCase(4, 4)]
        [TestCase(7, 4)]
        public void OnePlayfield_LiesBehindAsManyPairsAsItsPlaceSays(int place, int pairsInFront)
        {
            ChipSet set = Display(0x1200);
            // Playfield 1's place must not matter.
            set.Set(AmigaRegister.BPLCON2, (place << 3) | (place == 0 ? 4 : 0));
            for (int pair = 0; pair < 4; pair++) Sprite(set, pair * 2, LeftEdge + (pair * 2), 0x8000, 0);
            PlaneWords(set, 40, 0xFFFF);
            uint[] picture = set.WholePicture();
            Assert.Multiple(() =>
            {
                for (int pair = 0; pair < 4; pair++)
                {
                    Assert.That(Dot(picture, pair * 2), Is.EqualTo(pair < pairsInFront ? Color(17 + (pair * 4)) : Color(1)), "pair " + pair);
                }
            });
        }

        // The manual's example in "Setting the Priority Control Register": playfield 2 covers playfield 1,
        // playfield 1 is before all sprites, playfield 2 between pairs 1 and 2.
        [Test]
        public void TwoPlayfields_HaveTheirOwnPlaces()
        {
            ChipSet set = Display(0x2600);
            set.Set(AmigaRegister.BPLCON2, 0x40 | (2 << 3));
            // Dots: playfield 1 only, playfield 2 only, both, none; under sprite 2, then under sprite 4.
            PlaneWords(set, 40, 0xAA00, 0x6600);
            Sprite(set, 2, LeftEdge, 0xF000, 0);
            Sprite(set, 4, LeftEdge + 4, 0xF000, 0);
            uint[] picture = set.WholePicture();
            Assert.Multiple(() =>
            {
                Assert.That(Dot(picture, 0), Is.EqualTo(Color(1)));
                Assert.That(Dot(picture, 1), Is.EqualTo(Color(21)));
                Assert.That(Dot(picture, 2), Is.EqualTo(Color(21)));
                Assert.That(Dot(picture, 3), Is.EqualTo(Color(21)));
                Assert.That(Dot(picture, 4), Is.EqualTo(Color(1)));
                Assert.That(Dot(picture, 5), Is.EqualTo(Color(9)));
                Assert.That(Dot(picture, 6), Is.EqualTo(Color(9)));
                Assert.That(Dot(picture, 7), Is.EqualTo(Color(25)));
            });
        }

        [TestCase(0x04, 21)]
        [TestCase(0x44, 9)]
        public void WhereBothPlayfieldsHaveADot_ThePlaceOfTheOneInFrontCounts(int control2, int expected)
        {
            ChipSet set = Display(0x2600);
            // Playfield 1 is behind all sprites (4), playfield 2 before them all (0).
            set.Set(AmigaRegister.BPLCON2, control2);
            PlaneWords(set, 40, 0x8000, 0x8000);
            Sprite(set, 2, LeftEdge, 0x8000, 0);
            Assert.That(Dot(set.WholePicture(), 0), Is.EqualTo(Color(expected)));
        }

        // Places 5 to 7 on the original chip; Lisa takes them as 4 (neither is in the Commodore manuals).
        [Test]
        public void PlaceAboveFour_HidesPartOfThePlayfield()
        {
            ChipSet five = Display(0x5200);
            five.Set(AmigaRegister.BPLCON2, 5 << 3);
            PlaneWords(five, 40, 0xC000, 0, 0, 0, 0x8000);
            uint[] picture = five.WholePicture();
            Assert.That(Dot(picture, 0), Is.EqualTo(Color(_chips == ChipGeneration.Advanced ? 17 : 16)), "plane 5 alone counts");
            Assert.That(Dot(picture, 1), Is.EqualTo(Color(1)));

            ChipSet two = Display(0x2600);
            two.Set(AmigaRegister.BPLCON2, 5);
            PlaneWords(two, 40, 0xC000, 0xA000);
            picture = two.WholePicture();
            Assert.That(Dot(picture, 0), Is.EqualTo(Color(_chips == ChipGeneration.Advanced ? 1 : 0)), "playfield 1 covers playfield 2 with the background colour");
            Assert.That(Dot(picture, 2), Is.EqualTo(Color(9)));
        }

        [Test]
        public void HighResolution_SpriteDotCoversTwoPlaneDots()
        {
            ChipSet set = Display(0x9200, high: true);
            set.Set(AmigaRegister.BPLCON2, 0);
            Sprite(set, 0, LeftEdge, 0xC000, 0);
            PlaneWords(set, 80, 0x4000);
            uint[] picture = set.WholePicture();
            Assert.That(Dot(picture, 0, half: 0), Is.EqualTo(Color(17)));
            Assert.That(Dot(picture, 0, half: 1), Is.EqualTo(Color(1)));
            Assert.That(Dot(picture, 1, half: 0), Is.EqualTo(Color(17)));
            Assert.That(Dot(picture, 1, half: 1), Is.EqualTo(Color(17)));
        }

        [Test]
        public void HoldAndModify_GoesOnFromThePlanesUnderTheSprite()
        {
            ChipSet set = Display(0x6A00);
            // Dot 1: colour 1 ($010), under a sprite. Dot 2: blue becomes 1.
            PlaneWords(set, 40, 0xC000, 0, 0, 0, 0x4000);
            Sprite(set, 0, LeftEdge, 0x8000, 0);
            uint[] picture = set.WholePicture();
            Assert.That(Dot(picture, 0), Is.EqualTo(Color(17)));
            Assert.That(Dot(picture, 1), Is.EqualTo(0xFF001111));
        }

        [Test]
        public void SpriteByHand_IsRepeatedDownTheScreenUntilItsControlWordIsWritten()
        {
            ChipSet set = Display(0x1200);
            set.Set(AmigaRegister.DMACON, 0x0020);
            SkipFirstPicture(set);
            set.RunTo(60, 0x20);
            set.Set(AmigaRegister.SPR0POS, LeftEdge >> 1);
            set.Set(AmigaRegister.SPR0POS + 2, 0);
            set.Set(AmigaRegister.SPR0POS + 6, 0);
            set.Set(AmigaRegister.SPR0POS + 4, 0x8000);
            set.RunTo(90, 0x20);
            set.Set(AmigaRegister.SPR0POS + 2, 0);
            uint[] picture = RestOfPicture(set);
            Assert.Multiple(() =>
            {
                Assert.That(Dot(picture, 0, 59), Is.EqualTo(Color(0)));
                Assert.That(Dot(picture, 0, 60), Is.EqualTo(Color(17)));
                Assert.That(Dot(picture, 0, 89), Is.EqualTo(Color(17)));
                Assert.That(Dot(picture, 0, 90), Is.EqualTo(Color(0)));
            });
        }

        [Test]
        public void PositionWrittenInTheMiddleOfALine_ShowsTheSpriteAgain()
        {
            ChipSet set = Display(0x1200);
            set.Set(AmigaRegister.DMACON, 0x0020);
            SkipFirstPicture(set);
            set.RunTo(60, 0x20);
            set.Set(AmigaRegister.SPR0POS, LeftEdge >> 1);
            set.Set(AmigaRegister.SPR0POS + 4, 0x8000);
            set.RunTo(60, 0x60);
            set.Set(AmigaRegister.SPR0POS, (LeftEdge + 100) >> 1);
            set.RunTo(61, 0x20);
            set.Set(AmigaRegister.SPR0POS + 2, 0);
            uint[] picture = RestOfPicture(set);
            Assert.That(Dot(picture, 0, 60), Is.EqualTo(Color(17)));
            Assert.That(Dot(picture, 100, 60), Is.EqualTo(Color(17)));
            Assert.That(CountLit(picture), Is.EqualTo(8));
        }

        // Not in the Commodore manuals.
        [Test]
        public void LineWithoutBitplaneWords_ShowsNoSprite()
        {
            ChipSet set = Display(0x0200);
            Sprite(set, 0, LeftEdge, 0xFFFF, 0);
            Assert.That(CountLit(set.WholePicture()), Is.Zero);
        }

        // CLXDAT bits: manual, chapter 7 and appendix A.
        [TestCase(0, 2, 0x0000, 9)]
        [TestCase(0, 4, 0x0000, 10)]
        [TestCase(0, 6, 0x0000, 11)]
        [TestCase(2, 4, 0x0000, 12)]
        [TestCase(2, 6, 0x0000, 13)]
        [TestCase(4, 6, 0x0000, 14)]
        [TestCase(1, 2, 0x1000, 9)]
        [TestCase(0, 7, 0x8000, 11)]
        public void TwoSprites_SetTheirBit(int one, int other, int control, int bit)
        {
            ChipSet set = Display(0x1200);
            // Planes 1 and 2 are compared with 1, which they never both are.
            set.Set(AmigaRegister.CLXCON, control | 0x00C3);
            Sprite(set, one, LeftEdge + 40, 0x0001, 0);
            Sprite(set, other, LeftEdge + 55, 0, 0x8000);
            set.WholePicture();
            Assert.That(set.Get(AmigaRegister.CLXDAT) & 0x7FFF, Is.EqualTo(1 << bit));
            Assert.That(set.Get(AmigaRegister.CLXDAT) & 0x7FFF, Is.Zero, "the read clears it");
        }

        [Test]
        public void OddSprite_CountsOnlyWithItsBitInClxcon()
        {
            ChipSet set = Display(0x1200);
            set.Set(AmigaRegister.CLXCON, 0x00C3);
            Sprite(set, 1, LeftEdge, 0x8000, 0);
            Sprite(set, 2, LeftEdge, 0x8000, 0);
            set.WholePicture();
            Assert.That(set.Get(AmigaRegister.CLXDAT) & 0x7FFF, Is.Zero);
        }

        // Sprite 2 over planes 1 and 2, both compared with 1. With one playfield the odd planes count only
        // where the even ones match too (that part is not in the Commodore manuals).
        [TestCase(0x2200, 0x8000, 0x0000, 0x0000)]
        [TestCase(0x2200, 0x0000, 0x8000, 0x0040)]
        [TestCase(0x2200, 0x8000, 0x8000, 0x0045)]
        [TestCase(0x2600, 0x8000, 0x0000, 0x0004)]
        [TestCase(0x2600, 0x0000, 0x8000, 0x0040)]
        [TestCase(0x2600, 0x8000, 0x8000, 0x0045)]
        public void SpriteAndPlanes_SetTheirBits(int control, int plane1, int plane2, int expected)
        {
            ChipSet set = Display(control);
            set.Set(AmigaRegister.CLXCON, 0x00C3);
            PlaneWords(set, 40, plane1, plane2);
            Sprite(set, 2, LeftEdge, 0x8000, 0);
            SkipFirstPicture(set);
            set.WholePicture();
            Assert.That(set.Get(AmigaRegister.CLXDAT) & 0x7FFF, Is.EqualTo(expected));
        }

        // Not in the Commodore manuals.
        [Test]
        public void SpriteDotLeftOfTheWindow_IsComparedOnce_OnTheOriginalChipOnly()
        {
            ChipSet set = Display(0x1200);
            // Plane 1 is compared with 0. The sprite has one dot, which the window cuts off.
            set.Set(AmigaRegister.CLXCON, 0x0040);
            Sprite(set, 0, LeftEdge - 1, 0x8000, 0);
            SkipFirstPicture(set);
            set.WholePicture();
            Assert.That(set.Get(AmigaRegister.CLXDAT) & 0x0022, Is.EqualTo(_chips == ChipGeneration.Advanced ? 0 : 0x0022));
        }

        [Test]
        public void ALookWithTheChipTools_DoesNotClearTheCollisions()
        {
            ChipSet set = Display(0x1200);
            set.Set(AmigaRegister.CLXCON, 0x00C3);
            Sprite(set, 0, LeftEdge, 0x8000, 0);
            Sprite(set, 2, LeftEdge, 0x8000, 0);
            set.WholePicture();
            Assert.That(ChipRegisterInspection.TryResolveRegister(set.Denise, "CLXDAT", out ChipRegisterDescriptor? register), Is.True);
            Assert.That(ChipRegisterInspection.ReadRegister(set.Denise, register!, 0, live: false) & 0x7FFF, Is.EqualTo(1 << 9));
            Assert.That(set.Get(AmigaRegister.CLXDAT) & 0x7FFF, Is.EqualTo(1 << 9), "still there for the program");
            Assert.That(ChipRegisterInspection.ReadRegister(set.Denise, register!, 0, live: false) & 0x7FFF, Is.Zero, "the read clears it");
        }

        [Test]
        public void DebuggerRead_DoesNotClearTheCollisions()
        {
            ChipSet set = Display(0x1200);
            set.WholePicture();
            int seen = set.Bus.PeekByte(ChipSet.Window + AmigaRegister.CLXDAT + 1);
            Assert.That(seen & 1, Is.EqualTo(1), "with no plane compared, odd and even planes always meet");
            Assert.That(set.Get(AmigaRegister.CLXDAT) & 1, Is.EqualTo(1));
        }

        // The copper sets the plane pointers at the start of a picture, so the first whole one is the second.
        private void SkipFirstPicture(ChipSet set)
        {
            set.RunTo(0, 0x10);
            set.Get(AmigaRegister.CLXDAT);
        }

        private uint[] RestOfPicture(ChipSet set)
        {
            _ = set.Denise.HasNewFrame;
            while (!set.Denise.HasNewFrame) set.Clock();
            return set.Denise.GetDisplayBuffer()!;
        }

        private int CountLit(uint[] picture)
        {
            int lit = 0;
            for (int i = 0; i < Denise8362.PictureWidth * Denise8362.PictureHeight; i++)
            {
                if (picture[i] != Color(0)) lit++;
            }
            return lit;
        }
    }
}
