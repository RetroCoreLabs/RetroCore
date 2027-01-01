//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The collision registers $D01E and $D01F: [B] 3.8.2 (see <see cref="Vic2Bench"/>).
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Vic2CollisionTests
    {
        private const int Top = 100;
        private const int Data = 0x800;

        private static Vic2Bench NewBench(int spriteByte, bool foreground)
        {
            Vic2Bench bench = new Vic2Bench();
            Array.Fill(bench.Memory, (ushort)(foreground ? 0x1FF : 0));
            for (int sprite = 0; sprite < 8; sprite++)
            {
                bench.Memory[0x7F8 + sprite] = Data >> 6;
            }
            for (int i = 0; i < 64; i++)
            {
                bench.Memory[Data + i] = (ushort)(i % 3 == 0 ? spriteByte : 0);
            }
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Write(Vic2Bench.ControlY, 0x1B);
            return bench;
        }

        /// <summary>
        /// All 256 sets of sprites at one place: $D01E holds the set if it has two or more sprites, $D01F holds it if they stand
        /// on foreground. Reading empties the register, and it fills again in the next frame.
        /// </summary>
        /// <param name="foreground">
        /// Graphics full of foreground, or none.
        /// </param>
        [Test]
        public void EverySetOfSprites_AtOnePlace([Values] bool foreground)
        {
            Vic2Bench bench = NewBench(0xFF, foreground);
            for (int sprite = 0; sprite < 8; sprite++)
            {
                bench.PlaceSprite(sprite, 150, Top);
            }
            string wrong = string.Empty;
            for (int set = 0; set < 256; set++)
            {
                bench.Write(Vic2Bench.SpriteOn, set);
                bench.NextFrame();
                bench.Read(Vic2Bench.SpriteHitSprite);
                bench.Read(Vic2Bench.SpriteHitGraphics);
                bench.RunTo(Top + 30, 1);
                bool several = (set & (set - 1)) != 0;
                bool right = bench.Peek(Vic2Bench.SpriteHitSprite) == (several ? set : 0);
                right &= bench.Peek(Vic2Bench.SpriteHitGraphics) == (foreground ? set : 0);
                bench.Read(Vic2Bench.SpriteHitSprite);
                bench.Read(Vic2Bench.SpriteHitGraphics);
                bench.Tick();
                right &= bench.Peek(Vic2Bench.SpriteHitSprite) == 0 && bench.Peek(Vic2Bench.SpriteHitGraphics) == 0;
                wrong += right ? string.Empty : set + "; ";
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// Two sprites of one dot hit only when the dots are the same, for each pair of sprites and each distance around it, in
        /// the picture and under the side border ([B] 3.8.2: the border does not matter).
        /// </summary>
        /// <param name="x">
        /// The place of the first sprite.
        /// </param>
        [TestCase(150)]
        [TestCase(4)]
        [TestCase(346)]
        public void TwoSpritesOfOneDot_HitOnlyOnTheSameDot(int x)
        {
            Vic2Bench bench = NewBench(0x80, false);
            string wrong = string.Empty;
            for (int first = 0; first < 8; first++)
            {
                for (int second = first + 1; second < 8; second++)
                {
                    int set = (1 << first) | (1 << second);
                    bench.Write(Vic2Bench.SpriteOn, set);
                    for (int distance = -3; distance <= 3; distance++)
                    {
                        bench.PlaceSprite(first, x, Top);
                        bench.PlaceSprite(second, x + distance, Top);
                        bench.NextFrame();
                        bench.Read(Vic2Bench.SpriteHitSprite);
                        bench.RunTo(Top + 30, 1);
                        int found = bench.Read(Vic2Bench.SpriteHitSprite);
                        wrong += found == (distance == 0 ? set : 0) ? string.Empty : first + " and " + second + " at distance " + distance + "; ";
                    }
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// In multicolour the bits 00 are transparent and 01, 10 and 11 count, for sprites as well as for graphics under them
        /// ([B] 3.8.2; "01" of a sprite counts, unlike that of the graphics).
        /// </summary>
        /// <param name="bits">
        /// The two bits of every wide dot of the sprite.
        /// </param>
        [Test]
        public void MulticolourSprite_CountsWithAllButTransparentDots([Range(0, 3)] int bits)
        {
            Vic2Bench bench = NewBench(bits * 0x55, true);
            bench.PlaceSprite(2, 150, Top);
            bench.PlaceSprite(5, 150, Top);
            bench.Write(Vic2Bench.SpriteMulticolour, 0x24);
            bench.Write(Vic2Bench.SpriteOn, 0x24);
            bench.Settle();
            bench.RunTo(Top + 30, 1);
            Assert.That(bench.Read(Vic2Bench.SpriteHitSprite), Is.EqualTo(bits == 0 ? 0 : 0x24));
            Assert.That(bench.Read(Vic2Bench.SpriteHitGraphics), Is.EqualTo(bits == 0 ? 0 : 0x24));
        }

        /// <summary>
        /// Collisions gather until the register is read: two pairs that meet at different places give all four bits ([B] 3.8.2).
        /// The priority of a sprite does not matter.
        /// </summary>
        [Test]
        public void Collisions_GatherUntilTheyAreRead()
        {
            Vic2Bench bench = NewBench(0xFF, true);
            bench.PlaceSprite(0, 50, Top);
            bench.PlaceSprite(1, 50, Top);
            bench.PlaceSprite(6, 250, Top + 40);
            bench.PlaceSprite(7, 250, Top + 40);
            bench.Write(Vic2Bench.SpriteBehind, 0x41);
            bench.Write(Vic2Bench.SpriteOn, 0xC3);
            bench.Settle();
            bench.Read(Vic2Bench.SpriteHitSprite);
            bench.Read(Vic2Bench.SpriteHitGraphics);
            bench.RunTo(Top + 30, 1);
            Assert.That(bench.Peek(Vic2Bench.SpriteHitSprite), Is.EqualTo(0x03));
            Assert.That(bench.Peek(Vic2Bench.SpriteHitGraphics), Is.EqualTo(0x03));
            bench.RunTo(Top + 70, 1);
            Assert.That(bench.Read(Vic2Bench.SpriteHitSprite), Is.EqualTo(0xC3));
            Assert.That(bench.Read(Vic2Bench.SpriteHitGraphics), Is.EqualTo(0xC3));
        }
    }
}
