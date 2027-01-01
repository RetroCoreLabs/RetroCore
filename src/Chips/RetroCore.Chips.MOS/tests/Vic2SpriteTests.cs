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
    /// The sprites: when their data is read, where and in which lines they are shown, and the counters MC and MCBASE.
    /// From [B] 3.8.1 (see <see cref="Vic2Bench"/>), rules 1 to 7a of the edition of 29 September 2024. The clock
    /// numbers there are those of the chip with 63 clocks.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Vic2SpriteTests
    {
        private const int Rows = 21;
        private const int FirstEarlyX = 0x164;
        private const int DataPointer = 0x20;
        private const int Data = DataPointer << 6;

        /// <summary>
        /// A chip without graphics whose sprites all take their data at the same place.
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        /// <returns>
        /// The chip.
        /// </returns>
        internal static Vic2Bench NewBench(bool longLine = false)
        {
            Vic2Bench bench = new Vic2Bench(longLine);
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Write(Vic2Bench.ControlY, 0x1B);
            for (int sprite = 0; sprite < 8; sprite++)
            {
                bench.Memory[0x7F8 + sprite] = DataPointer;
                bench.Write(Vic2Bench.SpriteColour + sprite, 1 + sprite);
            }
            return bench;
        }

        private static void FillData(Vic2Bench bench, int first, int second, int third)
        {
            for (int row = 0; row < Rows; row++)
            {
                bench.Memory[Data + (3 * row)] = (ushort)first;
                bench.Memory[Data + (3 * row) + 1] = (ushort)second;
                bench.Memory[Data + (3 * row) + 2] = (ushort)third;
            }
        }

        /// <summary>
        /// For each of the 256 values of Y: the data is read from the line equal to Y on, 21 rows of three bytes, each row
        /// twice with Y expansion, and again 256 lines below where the frame has such a line ([B] 3.8.1 rules 2,
        /// 3, 5, 7; [M]: reads go on in lines that are not visible, and Y 0-55 matches twice in 312 lines).
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and 263 lines, or 63 and 312.
        /// </param>
        /// <param name="expanded">
        /// Y expansion.
        /// </param>
        [Test]
        public void EveryY_ReadsItsRowsInItsLines([Values] bool longLine, [Values] bool expanded)
        {
            Vic2Bench bench = NewBench(longLine);
            int height = expanded ? 2 * Rows : Rows;
            bench.Write(Vic2Bench.SpriteExpandY, expanded ? 0xFF : 0);
            int[] rowOfLine = new int[bench.Lines];
            string wrong = string.Empty;
            for (int first = 0; first < 32; first++)
            {
                bench.RunTo(100, 1);
                bench.Write(Vic2Bench.SpriteOn, 0);
                bench.NextFrame();
                for (int sprite = 0; sprite < 8; sprite++)
                {
                    bench.Write((2 * sprite) + 1, first + (32 * sprite));
                }
                bench.Write(Vic2Bench.SpriteOn, 0xFF);
                bench.Settle();
                bench.NextFrame();
                for (int sprite = 0; sprite < 8; sprite++)
                {
                    Array.Fill(rowOfLine, -1);
                    for (int start = first + (32 * sprite); start < bench.Lines; start += 256)
                    {
                        // On the short frame the run from line 256 + Y is still on when line Y comes, and a DMA that is on
                        // does not start again (rule 2).
                        if (start + 256 < bench.Lines && height > bench.Lines - 256)
                        {
                            continue;
                        }
                        for (int i = 0; i < height; i++)
                        {
                            rowOfLine[(start + i) % bench.Lines] = expanded ? i >> 1 : i;
                        }
                    }
                    int clock = Vic2Documented.PointerClock(longLine, sprite);
                    for (int line = 0; line < bench.Lines; line++)
                    {
                        int next = line + 1 == bench.Lines ? 0 : line + 1;
                        int at = clock > 55 ? line : next;
                        int atSecond = clock == bench.ClocksPerLine ? next : at;
                        int clockSecond = clock == bench.ClocksPerLine ? 1 : clock + 1;
                        int row = rowOfLine[line];
                        int address = Data + (3 * row);
                        bool right = row < 0
                            ? bench.SecondRead(at, clock) == Vic2Bench.NoRead && bench.FirstRead(atSecond, clockSecond) == 0x3FFF
                            : bench.SecondRead(at, clock) == address && bench.FirstRead(atSecond, clockSecond) == address + 1
                                && bench.SecondRead(atSecond, clockSecond) == address + 2;
                        wrong += right || wrong.Length > 500 ? string.Empty : "Y " + (first + (32 * sprite)) + " line " + line + "; ";
                    }
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The dots of a sprite stand at its X, tried for each X of the window with a sprite of one dot; the sprite is shown
        /// in the 21 lines after Y ([B] 3.8.1).
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        [Test]
        public void EveryXOfTheWindow_ShowsTheDotThere([Values] bool longLine)
        {
            Vic2Bench bench = NewBench(longLine);
            FillData(bench, 0x80, 0, 0);
            string wrong = string.Empty;
            for (int sprite = 0; sprite < 8; sprite++)
            {
                bench.Write((2 * sprite) + 1, 55 + (sprite * 22));
            }
            bench.Write(Vic2Bench.SpriteOn, 0xFF);
            for (int first = 24; first < 344; first += 8)
            {
                for (int sprite = 0; sprite < 8; sprite++)
                {
                    bench.PlaceSprite(sprite, first + sprite, 55 + (sprite * 22));
                }
                Vic2Picture picture = bench.Draw();
                for (int line = 51; line < 251; line++)
                {
                    int since = line - 56;
                    int sprite = since < 0 ? 8 : since / 22;
                    bool shown = sprite < 8 && since % 22 < Rows;
                    for (int x = 24; x < 344; x++)
                    {
                        int expected = shown && x == first + sprite ? 1 + sprite : 0;
                        if (picture.At(x, line) != expected && wrong.Length < 500)
                        {
                            wrong += "line " + line + " X " + x + ": " + picture.At(x, line) + ", expected " + expected + "; ";
                        }
                    }
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// Every X from 0 to 511, also outside the picture, tried with two sprites of one dot at the same place that must hit
        /// each other: X $1F8 to $1FF is met on the chip with 65 clocks but never on the one with 63 ([B] 3.8.1; text
        /// of the test program spritexpos). $160 to $1A0 is left out: there these two sprites load their own data, and
        /// on 65 clocks the exact dots are an open question.
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        [Test]
        public void EveryX_IsMetIfItExists([Values] bool longLine)
        {
            Vic2Bench bench = NewBench(longLine);
            FillData(bench, 0x80, 0, 0);
            bench.Write(Vic2Bench.SpriteOn, 3);
            string wrong = string.Empty;
            for (int x = 0; x < 512; x++)
            {
                if (x >= 0x160 && x <= 0x1A0)
                {
                    continue;
                }
                int top = 40 + (24 * (x & 7));
                if (bench.Line > top)
                {
                    bench.NextFrame();
                }
                bench.RunTo(top, 20);
                bench.PlaceSprite(0, x, top);
                bench.PlaceSprite(1, x, top);
                bench.RunTo(top + 2, 20);
                bench.Read(Vic2Bench.SpriteHitSprite);
                bench.RunTo(top + 20, 20);
                bool met = bench.Read(Vic2Bench.SpriteHitSprite) == 3;
                wrong += met == (longLine || x < 0x1F8) ? string.Empty : "X " + x + "; ";
                bench.RunTo(top + 22, 20);
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// While a sprite loads its data it cannot start. Two sprites of one dot at the same X stop meeting at $163, and meet
        /// again at $17F when they are sprites 0 and 1, at $18F when they are 0 and 2 (text of the test program spritegap,
        /// seen on real chips). From $16F, where sprite 0 has its data, to the second place no dot is tried: the text
        /// does not say how the program places its two sprites, and that decides there.
        /// </summary>
        /// <param name="other">
        /// The sprite beside sprite 0.
        /// </param>
        /// <param name="again">
        /// The first X at which they meet again.
        /// </param>
        [TestCase(1, 0x17F)]
        [TestCase(2, 0x18F)]
        public void SpriteThatLoads_CannotStart(int other, int again)
        {
            Vic2Bench bench = NewBench();
            FillData(bench, 0x80, 0, 0);
            bench.Write(Vic2Bench.SpriteOn, 1 | (1 << other));
            string wrong = string.Empty;
            for (int x = 0x150; x < 0x1A0; x++)
            {
                if (x >= 0x16F && x < again)
                {
                    continue;
                }
                bench.PlaceSprite(0, x, 100);
                bench.PlaceSprite(other, x, 100);
                bench.NextFrame();
                bench.RunTo(103, 20);
                bench.Read(Vic2Bench.SpriteHitSprite);
                bench.RunTo(118, 20);
                bool meet = bench.Read(Vic2Bench.SpriteHitSprite) != 0;
                wrong += meet == (x < 0x163 || x >= again) ? string.Empty : "X " + x.ToString("X3") + "; ";
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// A sprite at X $164 or more starts in the line equal to Y itself, one line early ([B] 3.8.1). Tried with sprites
        /// 6 and 7 for every X up to $1A0, where the beam comes to the clocks in which they load.
        /// </summary>
        [Test]
        public void SpriteFrom164On_StartsOneLineEarly()
        {
            const int Top = 100;
            Vic2Bench bench = NewBench();
            FillData(bench, 0xFF, 0xFF, 0xFF);
            bench.Memory[0x3FFF] = 0xFF;
            bench.Write(Vic2Bench.SpriteOn, 0xC0);
            string wrong = string.Empty;
            for (int x = 0; x <= 0x1A0; x++)
            {
                bench.PlaceSprite(6, x, Top);
                bench.PlaceSprite(7, x, Top);
                bench.NextFrame();
                bench.RunTo(Top, 40);
                bench.Read(Vic2Bench.SpriteHitSprite);
                bench.RunTo(Top + 1, 6);
                bool early = bench.Peek(Vic2Bench.SpriteHitSprite) != 0;
                wrong += early == (x >= FirstEarlyX) ? string.Empty : "X " + x + "; ";
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The early line shows the three bytes that were on the lines in the sprite's clocks without DMA: $FF, the byte
        /// at $3FFF, $FF; and where the processor writes one of the chip's registers in such a clock, that byte (texts of
        /// the test programs sb_sprite_fetch and spritetrash). Sprite 6 at X $168, seen in the opened side border.
        /// </summary>
        /// <param name="first">
        /// Byte written in clock 7, or -1.
        /// </param>
        /// <param name="third">
        /// Byte written in clock 8, or -1.
        /// </param>
        [TestCase(-1, -1)]
        [TestCase(0xA5, -1)]
        [TestCase(-1, 0x3C)]
        [TestCase(0x81, 0x18)]
        public void EarlyLine_ShowsTheBytesOnTheLines(int first, int third)
        {
            const int Top = 100;
            const int Middle = 0x4D;
            const int UnusedRegister = 0x3E;
            Vic2Bench bench = NewBench();
            bench.Memory[0x3FFF] = Middle;
            bench.PlaceSprite(6, 0x168, Top);
            bench.Write(Vic2Bench.SpriteOn, 0x40);
            bench.Settle();
            bench.RunTo(Top, 7);
            if (first >= 0)
            {
                bench.Write(UnusedRegister, first);
            }
            bench.Tick();
            if (third >= 0)
            {
                bench.Write(UnusedRegister, third);
            }
            bench.RunTo(Top, 56);
            bench.Write(Vic2Bench.ControlX, 0);
            Vic2Picture picture = bench.Finish();
            int bits = ((first >= 0 ? first : 0xFF) << 16) | (Middle << 8) | (third >= 0 ? third : 0xFF);
            string wrong = string.Empty;
            for (int dot = 0; dot < 24; dot++)
            {
                int expected = ((bits >> (23 - dot)) & 1) != 0 ? 7 : 0;
                wrong += picture.At(0x168 + dot, Top) == expected ? string.Empty : "dot " + dot + "; ";
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The DMA is looked at in clocks 55 and 56 ([B] 3.8.1 rule 2): a sprite switched on, or given this line as Y, up to
        /// clock 55 is read; switched off or moved from clock 55 on it goes on for its 21 rows.
        /// </summary>
        /// <param name="byY">
        /// By the Y register and not by $D015.
        /// </param>
        /// <param name="on">
        /// Switched on and not off.
        /// </param>
        [Test]
        public void SpriteSwitched_InAnyClock([Values] bool byY, [Values] bool on)
        {
            Assert.That(SwitchDiffers(NewBench(), byY, on, 55), Is.Empty);
        }

        /// <summary>
        /// The check of the test above, for a chip with any length of line.
        /// </summary>
        /// <param name="bench">
        /// The chip.
        /// </param>
        /// <param name="byY">
        /// By the Y register and not by $D015.
        /// </param>
        /// <param name="on">
        /// Switched on and not off.
        /// </param>
        /// <param name="firstCheck">
        /// The first of the two clocks in which the DMA is looked at.
        /// </param>
        /// <returns>
        /// An empty text, or what differs.
        /// </returns>
        internal static string SwitchDiffers(Vic2Bench bench, bool byY, bool on, int firstCheck)
        {
            const int Sprite = 4;
            const int Top = 100;
            const int Elsewhere = 200;
            int register = byY ? (2 * Sprite) + 1 : Vic2Bench.SpriteOn;
            int active = byY ? Top : 1 << Sprite;
            int idle = byY ? Elsewhere : 0;
            int pointer = Vic2Documented.PointerClock(bench.LongLine, Sprite);
            bench.Write((2 * Sprite) + 1, Top);
            bench.Write(Vic2Bench.SpriteOn, 1 << Sprite);
            string wrong = string.Empty;
            for (int clock = 1; clock <= bench.ClocksPerLine; clock++)
            {
                bench.Write(register, on ? idle : active);
                bench.NextFrame();
                bench.RunTo(Top, clock);
                bench.Write(register, on ? active : idle);
                bench.RunTo(Top + 24, 20);
                int rows = 0;
                for (int line = Top; line < Top + 24; line++)
                {
                    int row = line - Top - 1;
                    rows += row >= 0 && bench.SecondRead(line, pointer + 1) == Data + (3 * row) + 2 ? 1 : 0;
                }
                bool read = on ? clock <= firstCheck : clock >= firstCheck;
                wrong += rows == (read ? Rows : 0) ? string.Empty : "clock " + clock + ": " + rows + " rows; ";
            }
            return wrong;
        }

        /// <summary>
        /// The display is switched on in clock 58 if Y is still the line then ([B] 3.8.1 rule 4). With Y moved down by five
        /// lines in clock 56 or 57 the data is read but shown only from the fifth row on.
        /// </summary>
        [Test]
        public void SpriteMovedBetweenDmaAndDisplay_IsShownLater()
        {
            Assert.That(MovedBeforeDisplayDiffers(NewBench(), 58), Is.Empty);
        }

        /// <summary>
        /// The check of the test above, for a chip with any length of line.
        /// </summary>
        /// <param name="bench">
        /// The chip.
        /// </param>
        /// <param name="displayCheck">
        /// The clock in which the display is switched on.
        /// </param>
        /// <returns>
        /// An empty text, or what differs.
        /// </returns>
        internal static string MovedBeforeDisplayDiffers(Vic2Bench bench, int displayCheck)
        {
            const int Top = 100;
            const int Later = 5;
            for (int row = 0; row < Rows; row++)
            {
                bench.Memory[Data + (3 * row)] = (ushort)(1 << (row & 7));
            }
            bench.Write(Vic2Bench.SpriteOn, 1);
            string wrong = string.Empty;
            for (int clock = displayCheck - 2; clock <= displayCheck + 2; clock++)
            {
                bench.PlaceSprite(0, 60, Top);
                bench.Settle();
                bench.RunTo(Top, clock);
                bench.Write(1, Top + Later);
                Vic2Picture picture = bench.Finish();
                int first = clock < displayCheck ? Later : 0;
                for (int row = 0; row < Rows; row++)
                {
                    for (int dot = 0; dot < 8; dot++)
                    {
                        int expected = row >= first && 7 - dot == (row & 7) ? 1 : 0;
                        bool right = picture.At(60 + dot, Top + 1 + row) == expected;
                        wrong += right ? string.Empty : "clock " + clock + " row " + row + " dot " + dot + "; ";
                    }
                }
            }
            return wrong;
        }

        /// <summary>
        /// A sprite is shown once in a line, also when its X is moved to the right after it was shown ([B] 3.8.1); moved before
        /// the beam came to it, it is shown at the new place only.
        /// </summary>
        [Test]
        public void SpriteMovedInTheLine_IsShownOnce()
        {
            const int Top = 100;
            const int Old = 60;
            const int New = 250;
            Vic2Bench bench = NewBench();
            FillData(bench, 0xFF, 0xFF, 0xFF);
            bench.PlaceSprite(0, Old, Top);
            bench.Write(Vic2Bench.SpriteOn, 1);
            bench.Settle();
            for (int row = 1; row <= Rows; row++)
            {
                // Clock 14 begins at X 4, clock 35 at X 172.
                bench.RunTo(Top + row, (row & 1) != 0 ? 14 : 35);
                bench.Write(0, New);
                bench.RunTo(Top + row, 60);
                bench.Write(0, Old);
            }
            Vic2Picture picture = bench.Finish();
            string wrong = string.Empty;
            for (int row = 1; row <= Rows; row++)
            {
                int x = (row & 1) != 0 ? New : Old;
                wrong += picture.Differs(Top + row, 24, x, 0);
                wrong += picture.Differs(Top + row, x, x + 24, 1);
                wrong += picture.Differs(Top + row, x + 24, 344, 0);
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// One sprite used again and again in a frame: each time its Y is set to a line below, it is read and shown from the
        /// start ([B] 3.8.1 rule 2), also with the last line of the one before as the new Y.
        /// </summary>
        [Test]
        public void SpriteUsedAgain_InTheSameFrame()
        {
            Vic2Bench bench = NewBench();
            for (int row = 0; row < Rows; row++)
            {
                bench.Memory[Data + (3 * row)] = (ushort)(row + 1);
            }
            bench.PlaceSprite(0, 100, 60);
            bench.Write(Vic2Bench.SpriteOn, 1);
            bench.Settle();
            for (int use = 1; use < 8; use++)
            {
                bench.RunTo(60 + (use * Rows), 30);
                bench.Write(1, 60 + (use * Rows));
            }
            Vic2Picture picture = bench.Finish();
            string wrong = string.Empty;
            for (int line = 61; line < 61 + (8 * Rows); line++)
            {
                int bits = ((line - 61) % Rows) + 1;
                for (int dot = 0; dot < 8; dot++)
                {
                    int expected = (bits >> (7 - dot)) & 1;
                    wrong += picture.At(100 + dot, line) == expected ? string.Empty : "line " + line + " dot " + dot + "; ";
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The Y expansion bit is taken away in each clock of a line that shows its row for the first time, so the flip-flop is
        /// clear: before clock 15 the row is not repeated, in clock 15 the counter gets the mixture, after it the row is
        /// repeated once ([B] 3.8.1 rules 1, 3, 7, 7a).
        /// </summary>
        [Test]
        public void ExpansionTakenOff_InAnyClock()
        {
            Assert.That(ExpansionOffDiffers(NewBench()), Is.Empty);
        }

        /// <summary>
        /// The check of the test above, for a chip with any length of line.
        /// </summary>
        /// <param name="bench">
        /// The chip.
        /// </param>
        /// <returns>
        /// An empty text, or what differs.
        /// </returns>
        internal static string ExpansionOffDiffers(Vic2Bench bench)
        {
            const int Top = 100;
            bench.Write(1, Top);
            bench.Write(Vic2Bench.SpriteOn, 1);
            int pointer = Vic2Documented.PointerClock(bench.LongLine, 0);
            string wrong = string.Empty;
            for (int clock = 1; clock <= bench.ClocksPerLine; clock++)
            {
                bench.Write(Vic2Bench.SpriteExpandY, 1);
                bench.NextFrame();
                // Lines 100 and 101 read row 0, 102 and 103 row 1: in line 103 MCBASE is 3, MC is 6, the flip-flop clear.
                bench.RunTo(Top + 3, clock);
                bench.Write(Vic2Bench.SpriteExpandY, 0);
                bench.RunTo(Top + 5, 1);
                int expected = clock < 15 ? 6 : clock == 15 ? Mixture(3) : 3;
                int found = bench.SecondRead(Top + 3, pointer) - Data;
                wrong += found == expected ? string.Empty : "clock " + clock + ": byte " + found + ", expected " + expected + "; ";
                found = bench.SecondRead(Top + 4, pointer) - Data;
                wrong += found == expected + 3 ? string.Empty : "clock " + clock + ", next line: byte " + found + "; ";
            }
            return wrong;
        }

        /// <summary>
        /// The mixture of the counters for every value MCBASE can have: 0 to 62 without 2, which only 63 could lead to, and
        /// with 63 the DMA is off ([B] 3.8.1 rules 7 and 7a, 3.14.7). Each value is reached through lines that add three and earlier mixtures, and all lines on the way are
        /// checked, with the count running over from 63 to 0.
        /// </summary>
        /// <param name="sprite">
        /// A sprite read behind the picture, and one read before it.
        /// </param>
        [Test]
        public void Mixture_ForEveryValueOfTheCounter([Values(0, 5)] int sprite)
        {
            Assert.That(MixtureDiffers(NewBench(), sprite), Is.Empty);
        }

        /// <summary>
        /// The check of the test above, for a chip with any length of line.
        /// </summary>
        /// <param name="bench">
        /// The chip.
        /// </param>
        /// <param name="sprite">
        /// The sprite.
        /// </param>
        /// <returns>
        /// An empty text, or what differs.
        /// </returns>
        internal static string MixtureDiffers(Vic2Bench bench, int sprite)
        {
            const int Top = 60;
            const int DmaOff = 63;
            const int Unreachable = 2;
            bench.Write((2 * sprite) + 1, Top);
            bench.Write(Vic2Bench.SpriteOn, 1 << sprite);

            // The shortest way to each value: from which value, and whether by a mixture.
            int[] from = new int[64];
            bool[] mixed = new bool[64];
            int[] queue = new int[64];
            Array.Fill(from, -1);
            from[0] = 0;
            int queued = 1;
            for (int i = 0; i < queued; i++)
            {
                for (int way = 0; way < 2 && queue[i] != DmaOff; way++)
                {
                    int next = way == 0 ? (queue[i] + 3) & 63 : Mixture(queue[i]);
                    if (from[next] < 0)
                    {
                        from[next] = queue[i];
                        mixed[next] = way == 1;
                        queue[queued++] = next;
                    }
                }
            }
            // Only 2 cannot be reached: it would follow 63, where the DMA ends.
            string wrong = queued == 63 && from[Unreachable] < 0 ? string.Empty : queued + " values can be reached; ";

            const int MostLines = 130;
            int[] values = new int[MostLines + 1];
            bool[] steps = new bool[MostLines + 1];
            for (int target = 0; target < DmaOff; target++)
            {
                if (target == Unreachable)
                {
                    continue;
                }

                // The way backwards, then the mixture, then up to the end of the sprite by threes.
                int length = 0;
                for (int value = target; value != 0; value = from[value])
                {
                    length++;
                }
                values[length] = target;
                steps[length] = true;
                for (int i = length; i > 0; i--)
                {
                    steps[i - 1] = mixed[values[i]];
                    values[i - 1] = from[values[i]];
                }
                int count = length + 1;
                values[count] = Mixture(target);
                while (values[count] != DmaOff && count < MostLines)
                {
                    steps[count] = false;
                    values[count + 1] = (values[count] + 3) & 63;
                    count++;
                }

                // The step from values[i] to values[i + 1] is made in clocks 15 and 16 of line Top + 1 + i. The bit must be on
                // through the clock 56 before a mixture, and is taken off in clock 15.
                bench.Write(Vic2Bench.SpriteExpandY, 0);
                bench.NextFrame();
                for (int i = 0; i < count; i++)
                {
                    bench.RunTo(Top + i, 30);
                    bench.Write(Vic2Bench.SpriteExpandY, steps[i] ? 1 << sprite : 0);
                    bench.RunTo(Top + 1 + i, 15);
                    bench.Write(Vic2Bench.SpriteExpandY, 0);
                }
                bench.RunTo(Top + count + 2, 30);
                int pointer = Vic2Documented.PointerClock(bench.LongLine, sprite);
                for (int i = 0; i <= count; i++)
                {
                    int line = Top + i + (pointer > 55 ? 0 : 1);
                    int expected = values[i] == DmaOff ? Vic2Bench.NoRead : Data + values[i];
                    int second = values[i] == DmaOff ? 0x3FFF : Data + ((values[i] + 1) & 63);
                    int third = values[i] == DmaOff ? Vic2Bench.NoRead : Data + ((values[i] + 2) & 63);
                    bool right = bench.SecondRead(line, pointer) == expected && bench.FirstRead(line, pointer + 1) == second
                        && bench.SecondRead(line, pointer + 1) == third;
                    if (!right && wrong.Length < 1000)
                    {
                        wrong += "mixture of " + target + ", line " + i + ": read " + bench.SecondRead(line, pointer).ToString("X4")
                            + ", expected " + expected.ToString("X4") + "; ";
                    }
                }
            }
            return wrong;
        }

        // Bits 5, 3, 1 are the AND of MCBASE and MC, bits 4, 2, 0 the OR; MC is three further by then.
        private static int Mixture(int counter)
        {
            int after = (counter + 3) & 63;
            return (0x2A & counter & after) | (0x15 & (counter | after));
        }

        /// <summary>
        /// The mixture against the values that the text of the test program spritecrunch gives from a real machine: 0 to 1,
        /// 1 to 5, 3 to 7, 4 to 5, 5 to 5. This keeps the formula of the test above honest.
        /// </summary>
        /// <param name="before">
        /// MCBASE before.
        /// </param>
        /// <param name="after">
        /// MCBASE after.
        /// </param>
        [TestCase(0, 1)]
        [TestCase(1, 5)]
        [TestCase(3, 7)]
        [TestCase(4, 5)]
        [TestCase(5, 5)]
        public void MixtureFormula_AgreesWithTheRealMachine(int before, int after)
        {
            Assert.That(Mixture(before), Is.EqualTo(after));
        }
    }
}
