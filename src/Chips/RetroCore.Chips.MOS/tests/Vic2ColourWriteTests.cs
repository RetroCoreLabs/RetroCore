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
    /// The dot at which a new colour is seen. Marko Mäkelä, "The memory accesses of the MOS 6569 VIC-II and MOS 8566
    /// VIC-IIe" (3 June 1994): the new colour shows 8.5 dots after the start of the clock of the write; the later chips
    /// show a grey dot before it. On the scale of [B] (see <see cref="Vic2Bench"/>) that is dot 1 of the eight dots that begin
    /// at X 8 x (clock - 14).
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Vic2ColourWriteTests
    {
        private const int Old = 2;
        private const int New = 5;
        private const int LightGrey = 15;

        /// <summary>
        /// The border colour, written in every clock whose dots are in the picture.
        /// </summary>
        /// <param name="later">
        /// The later chip.
        /// </param>
        [Test]
        public void BorderColour_InEveryClock([Values] bool later)
        {
            Vic2Bench bench = new Vic2Bench(false, later);
            Assert.That(ChangeDiffers(bench, Vic2Bench.BorderColour, 13, 61, -8, 384), Is.Empty);
        }

        /// <summary>
        /// The four background colours, written in every clock of the window. Extended colour text takes each from the
        /// character code ([B] 3.7.3.5).
        /// </summary>
        /// <param name="later">
        /// The later chip.
        /// </param>
        /// <param name="number">
        /// The background register.
        /// </param>
        [Test]
        public void BackgroundColours_InEveryClock([Values] bool later, [Range(0, 3)] int number)
        {
            Vic2Bench bench = new Vic2Bench(false, later);
            Array.Fill(bench.Memory, (ushort)(number << 6), 0x400, 0x400);
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Write(Vic2Bench.ControlY, 0x5B);
            Assert.That(ChangeDiffers(bench, Vic2Bench.Background + number, 17, 56, 24, 344), Is.Empty);
        }

        /// <summary>
        /// The colours of the sprites, written in the clocks in which they are shown.
        /// </summary>
        /// <param name="later">
        /// The later chip.
        /// </param>
        /// <param name="register">
        /// $D025, $D026 or the colour of a sprite.
        /// </param>
        [Test]
        public void SpriteColours_InEveryClock([Values] bool later, [Range(Vic2Bench.SpriteColour01, Vic2Bench.SpriteColour + 7)] int register)
        {
            Vic2Bench bench = new Vic2Bench(false, later);
            int sprite = Math.Max(0, register - Vic2Bench.SpriteColour);
            bool multicolour = register < Vic2Bench.SpriteColour;
            Array.Fill(bench.Memory, (ushort)(register == Vic2Bench.SpriteColour01 ? 0x55 : 0xFF), 0x800, 0x40);
            bench.Memory[0x7F8 + sprite] = 0x20;
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Write(Vic2Bench.ControlY, 0x1B);
            bench.Write(Vic2Bench.SpriteMulticolour, multicolour ? 1 : 0);
            bench.Write(Vic2Bench.SpriteExpandX, 1 << sprite);
            bench.Write(Vic2Bench.SpriteExpandY, 1 << sprite);
            bench.Write(Vic2Bench.SpriteOn, 1 << sprite);
            bench.PlaceSprite(sprite, 160, 50);
            // X 160 begins the dots of clock 34; the sprite is 48 dots wide and 42 lines high.
            Assert.That(ChangeDiffers(bench, register, 34, 39, 160, 208), Is.Empty);
        }

        // Writes the new colour in clock c of a line of its own and the old one again in the next line.
        private static string ChangeDiffers(Vic2Bench bench, int register, int firstClock, int lastClock, int left, int right)
        {
            const int FirstLine = 52;
            bench.Write(register, Old);
            bench.Settle();
            for (int clock = firstClock; clock <= lastClock; clock++)
            {
                int line = FirstLine + (2 * (clock - firstClock));
                bench.RunTo(line, clock);
                bench.Write(register, New);
                bench.RunTo(line + 1, 3);
                bench.Write(register, Old);
            }
            Vic2Picture picture = bench.Finish();
            string wrong = string.Empty;
            for (int clock = firstClock; clock <= lastClock; clock++)
            {
                int line = FirstLine + (2 * (clock - firstClock));
                int first = 8 * (clock - 14);
                // The border colour is seen on both sides of the window only.
                for (int x = left; x < right; x++)
                {
                    if (register == Vic2Bench.BorderColour && x >= 24 && x < 344)
                    {
                        continue;
                    }
                    int expected = x < first ? Old : x > first ? New : bench.Chip.IsLaterChip ? LightGrey : Old;
                    wrong += picture.At(x, line) == expected || wrong.Length > 500 ? string.Empty
                        : "clock " + clock + " X " + x + ": " + picture.At(x, line) + ", expected " + expected + "; ";
                }
            }
            return wrong;
        }
    }
}
