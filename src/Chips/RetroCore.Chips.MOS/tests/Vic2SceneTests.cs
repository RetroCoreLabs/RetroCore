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
    /// Whole pictures of random graphics with eight random sprites on them, every dot compared with the rules of [B]
    /// 3.7.3, 3.8.1, 3.8.2 (see <see cref="Vic2Bench"/>): expansion, multicolour, priority and collisions.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Vic2SceneTests
    {
        private const int Scenes = 40;
        private const int WindowRight = 344;

        /// <summary>
        /// Among sprites the lowest number is in front; the front sprite's bit in $D01B alone decides between it and the
        /// graphics; the collision registers have the bits of all sprites with a dot on another sprite's or on a foreground
        /// dot ([B] 3.8.2). The first and the later chip show the same.
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        /// <param name="mode">
        /// ECM, BMM, MCM as bits 2, 1, 0.
        /// </param>
        [Test]
        public void EveryDot_OfRandomScenes([Values] bool longLine, [Range(0, 7)] int mode)
        {
            Vic2Bench bench = new Vic2Bench(longLine);
            Vic2Numbers numbers = new Vic2Numbers(70 + mode);
            Vic2Documented documented = new Vic2Documented(longLine) { Ecm = (mode & 4) != 0, Bmm = (mode & 2) != 0 };
            Span<byte> background = stackalloc byte[4];
            Span<int> sprites = stackalloc int[2];
            string wrong = string.Empty;
            for (int scene = 0; scene < Scenes && wrong.Length < 500; scene++)
            {
                numbers.Fill(bench.Memory);
                bench.Chip.IsLaterChip = (scene & 1) != 0;
                int scroll = numbers.Next(8);
                documented.Pointers = 0x18 | (numbers.Next(4) << 4);
                bench.Write(Vic2Bench.Pointers, documented.Pointers);
                bench.Write(Vic2Bench.ControlY, 0x1B | ((mode & 6) << 4));
                bench.Write(Vic2Bench.ControlX, 0x08 | ((mode & 1) << 4) | scroll);
                for (int register = Vic2Bench.Background; register < Vic2Bench.SpriteColour + 8; register++)
                {
                    bench.Write(register, numbers.Next(16));
                }
                for (int i = 0; i < 4; i++)
                {
                    background[i] = (byte)(bench.Peek(Vic2Bench.Background + i) & 15);
                }
                bench.Write(Vic2Bench.SpriteExpandX, numbers.Next(256));
                bench.Write(Vic2Bench.SpriteExpandY, numbers.Next(256));
                bench.Write(Vic2Bench.SpriteMulticolour, numbers.Next(256));
                bench.Write(Vic2Bench.SpriteBehind, numbers.Next(256));
                bench.Write(Vic2Bench.SpriteOn, scene == 0 ? 0xFF : numbers.Next(256));
                // In half of the scenes the sprites stand close together, for many on one dot.
                int spreadX = (scene & 2) != 0 ? 40 : 264;
                int spreadY = (scene & 2) != 0 ? 20 : 145;
                for (int sprite = 0; sprite < 8; sprite++)
                {
                    bench.PlaceSprite(sprite, 32 + numbers.Next(spreadX), 60 + numbers.Next(spreadY));
                }
                bench.Settle();
                bench.Read(Vic2Bench.SpriteHitSprite);
                bench.Read(Vic2Bench.SpriteHitGraphics);
                Vic2Picture picture = bench.Finish();
                sprites.Clear();
                for (int line = 51; line < 251; line++)
                {
                    for (int x = 32; x < WindowRight; x++)
                    {
                        int dot = x - 24 - scroll;
                        int vc = documented.RowStart(line) + (dot >> 3);
                        int pointer = bench.Memory[documented.Matrix + vc];
                        int data = bench.Memory[documented.GraphicsAddress(pointer, vc, documented.RowLine(line))];
                        int graphics = Vic2Documented.GraphicsDot(mode, pointer, data, dot & 7, background, out bool foreground);
                        int expected = WithSprites(bench, documented.Matrix, line, x, graphics, foreground, sprites);
                        if (picture.At(x, line) != expected && wrong.Length < 500)
                        {
                            wrong += "scene " + scene + " line " + line + " X " + x + ": " + picture.At(x, line) + ", expected " + expected + "; ";
                        }
                    }
                }
                int found = bench.Read(Vic2Bench.SpriteHitSprite);
                wrong += found == sprites[0] ? string.Empty : "scene " + scene + " $D01E: " + found + ", expected " + sprites[0] + "; ";
                found = bench.Read(Vic2Bench.SpriteHitGraphics);
                wrong += found == sprites[1] ? string.Empty : "scene " + scene + " $D01F: " + found + ", expected " + sprites[1] + "; ";
            }
            Assert.That(wrong, Is.Empty);
        }

        // Lays the sprites over a dot and adds the collisions to the two sums: with sprites, with graphics.
        private static int WithSprites(Vic2Bench bench, int matrix, int line, int x, int graphics, bool foreground, Span<int> collisions)
        {
            int shown = 0;
            int front = -1;
            int colour = 0;
            for (int sprite = 0; sprite < 8; sprite++)
            {
                int bits = SpriteBits(bench, matrix, sprite, line, x);
                if (bits == 0)
                {
                    continue;
                }
                shown |= 1 << sprite;
                if (front < 0)
                {
                    front = sprite;
                    int register = bits == 1 ? Vic2Bench.SpriteColour01 : bits == 3 ? Vic2Bench.SpriteColour11 : Vic2Bench.SpriteColour + sprite;
                    colour = bench.Peek(register) & 15;
                }
            }
            if (front < 0)
            {
                return graphics;
            }
            collisions[0] |= (shown & (shown - 1)) != 0 ? shown : 0;
            collisions[1] |= foreground ? shown : 0;
            bool behind = ((bench.Peek(Vic2Bench.SpriteBehind) >> front) & 1) != 0;
            return behind && foreground ? graphics : colour;
        }

        // The two bits of a sprite at a dot: 0 transparent, 1 $D025, 2 its own colour, 3 $D026 ([B] 3.8.1).
        private static int SpriteBits(Vic2Bench bench, int matrix, int sprite, int line, int x)
        {
            int left = bench.Peek(2 * sprite) | (((bench.Peek(Vic2Bench.SpriteXHigh) >> sprite) & 1) << 8);
            int column = x - left;
            int row = line - bench.Peek((2 * sprite) + 1) - 1;
            if (((bench.Peek(Vic2Bench.SpriteOn) >> sprite) & 1) == 0 || column < 0 || row < 0)
            {
                return 0;
            }
            column >>= (bench.Peek(Vic2Bench.SpriteExpandX) >> sprite) & 1;
            row >>= (bench.Peek(Vic2Bench.SpriteExpandY) >> sprite) & 1;
            if (column >= 24 || row >= 21)
            {
                return 0;
            }
            int data = (bench.Memory[matrix + 0x3F8 + sprite] & 0xFF) << 6;
            int value = bench.Memory[data + (3 * row) + (column >> 3)] & 0xFF;
            return ((bench.Peek(Vic2Bench.SpriteMulticolour) >> sprite) & 1) != 0
                ? (value >> (6 - (column & 6))) & 3
                : ((value >> (7 - (column & 7))) & 1) << 1;
        }
    }
}
