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
    /// Every read of the chip in every clock, against the line diagrams of [B] 3.6.3 (see
    /// <see cref="Vic2Bench"/>) for lines of 63 and of 65 clocks.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Vic2MemoryReadTests
    {
        private const int BandLines = 24;

        /// <summary>
        /// Every combination of sprites reads its pointers and bytes in its own clocks, together with bad lines,
        /// other lines of text, or idle lines ([B] 3.6.3, 3.7.2 rule 3, 3.8.1 rule 5).
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        /// <param name="picture">
        /// DEN: true for text with bad lines, false for idle lines only.
        /// </param>
        [Test]
        public void EveryClock_WithEverySpriteCombination_ReadsAsInTheDiagram([Values] bool longLine, [Values] bool picture)
        {
            Vic2Bench bench = new Vic2Bench(longLine);
            Vic2Documented documented = new Vic2Documented(longLine) { Den = picture };
            new Vic2Numbers(1).Fill(bench.Memory);
            bench.Write(Vic2Bench.ControlY, picture ? 0x1B : 0x0B);
            bench.Write(Vic2Bench.ControlX, 0x08);
            bench.Write(Vic2Bench.Pointers, documented.Pointers);
            bench.Settle();
            string wrong = string.Empty;
            int lines = 0;
            for (int mask = 0; mask < 256; mask++)
            {
                if (bench.Line > 245 - BandLines)
                {
                    bench.NextFrame();
                }
                if (bench.Line < 40)
                {
                    bench.RunTo(40, 10);
                }
                int top = bench.Line;
                documented.Sprites = mask;
                documented.SpriteTop = top;
                bench.Write(Vic2Bench.SpriteOn, mask);
                for (int sprite = 0; sprite < 8; sprite++)
                {
                    bench.Write((2 * sprite) + 1, top);
                }
                bench.RunTo(top + BandLines, 10);
                for (int line = top + 1; line < top + BandLines; line++)
                {
                    string differs = documented.ReadsDiffer(bench, line);
                    wrong += differs.Length > 0 && wrong.Length < 1000 ? "sprites " + mask + " " + differs : string.Empty;
                    lines++;
                }
            }
            Assert.That(wrong, Is.Empty);
            Assert.That(lines, Is.EqualTo(256 * (BandLines - 1)));
        }

        /// <summary>
        /// Every clock of a whole frame in each of the eight modes with each YSCROLL: refresh, text and bitmap
        /// addresses, idle reads, $39FF with ECM ([B] 3.5, 3.6.3, 3.7.2, 3.7.3, 3.13; the later chips read the same).
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        /// <param name="later">
        /// The later chip.
        /// </param>
        /// <param name="mode">
        /// ECM, BMM, MCM as bits 2, 1, 0.
        /// </param>
        [Test]
        public void WholeFrame_InEveryMode_ReadsAsInTheDiagram([Values] bool longLine, [Values] bool later, [Range(0, 7)] int mode)
        {
            Vic2Bench bench = new Vic2Bench(longLine, later);
            new Vic2Numbers(2 + mode).Fill(bench.Memory);
            bench.Write(Vic2Bench.ControlX, 0x08 | ((mode & 1) << 4));
            Vic2Documented documented = new Vic2Documented(longLine)
            {
                Ecm = (mode & 4) != 0,
                Bmm = (mode & 2) != 0,
            };
            bench.Write(Vic2Bench.Pointers, documented.Pointers);
            string wrong = string.Empty;
            for (int scroll = 0; scroll < 8; scroll++)
            {
                documented.ScrollY = scroll;
                bench.Write(Vic2Bench.ControlY, 0x18 | ((mode & 6) << 4) | scroll);
                bench.Settle();
                bench.NextFrame();
                bench.RunTo(0, 11);
                for (int line = 0; line < bench.Lines; line++)
                {
                    string differs = documented.ReadsDiffer(bench, line);
                    wrong += differs.Length > 0 && wrong.Length < 1000 ? "YSCROLL " + scroll + " " + differs : string.Empty;
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// Every value of $D018 with every byte of memory different: video matrix, character base, bitmap base
        /// and sprite pointers ([B] 3.7.3.1, 3.7.3.3, 3.8.1). Bit 0 has no effect ([B] 3.2).
        /// </summary>
        /// <param name="bitmap">
        /// BMM.
        /// </param>
        [Test]
        public void EveryMemoryPointer_GivesTheAddressesOfTheDocument([Values] bool bitmap)
        {
            Vic2Bench bench = new Vic2Bench();
            new Vic2Numbers(11).Fill(bench.Memory);
            Vic2Documented documented = new Vic2Documented(false) { Bmm = bitmap };
            bench.Write(Vic2Bench.ControlY, bitmap ? 0x3B : 0x1B);
            string wrong = string.Empty;
            for (int value = 0; value < 256; value++)
            {
                bench.Write(Vic2Bench.Pointers, value);
                documented.Pointers = value;
                bench.NextFrame();
                bench.RunTo(200, 1);
                for (int line = 45; line < 199; line++)
                {
                    string differs = documented.ReadsDiffer(bench, line);
                    wrong += differs.Length > 0 && wrong.Length < 1000 ? "$D018 " + value + " " + differs : string.Empty;
                }
                bench.NextFrame();
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The pointer of a sprite is read again in every line, and each of its 256 values gives the address of 64
        /// bytes ([B] 3.8.1).
        /// </summary>
        [Test]
        public void SpritePointer_OfEveryValue_IsReadInEveryLine()
        {
            Vic2Bench bench = new Vic2Bench();
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Write(Vic2Bench.SpriteOn, 0xFF);
            int pointer = 0;
            int wrong = 0;
            for (int band = 0; band < 2; band++)
            {
                for (int sprite = 0; sprite < 8; sprite++)
                {
                    bench.Write((2 * sprite) + 1, 150);
                }
                bench.NextFrame();
                bench.RunTo(150, 20);
                for (int row = 0; row < 20; row++)
                {
                    int line = 150 + row;
                    for (int sprite = 0; sprite < 8; sprite++)
                    {
                        bench.Memory[0x7F8 + sprite] = (ushort)((pointer + sprite) & 0xFF);
                    }
                    bench.RunTo(line + 1, 20);
                    for (int sprite = 0; sprite < 8; sprite++)
                    {
                        int clock = Vic2Documented.PointerClock(false, sprite);
                        int at = clock > 55 ? line : line + 1;
                        int address = (((pointer + sprite) & 0xFF) << 6) + (3 * row);
                        wrong += bench.SecondRead(at, clock) == address ? 0 : 1;
                        wrong += bench.FirstRead(at, clock + 1) == address + 1 ? 0 : 1;
                        wrong += bench.SecondRead(at, clock + 1) == address + 2 ? 0 : 1;
                    }
                    pointer += 8;
                }
            }
            Assert.That(pointer, Is.GreaterThanOrEqualTo(256));
            Assert.That(wrong, Is.Zero);
        }

        /// <summary>
        /// $D018 has no store of its own: a value written in a clock counts for the graphics read of the next clock,
        /// but the pointers of the row stay until the next bad line ([B] 3.7.3, 3.14.3).
        /// </summary>
        [Test]
        public void MemoryPointer_WrittenInAnyClock_CountsFromTheNextRead()
        {
            Vic2Bench bench = new Vic2Bench();
            new Vic2Numbers(12).Fill(bench.Memory);
            Vic2Documented before = new Vic2Documented(false) { Pointers = 0x18 };
            bench.Write(Vic2Bench.ControlY, 0x1B);
            string wrong = string.Empty;
            for (int clock = 15; clock <= 62; clock++)
            {
                bench.Write(Vic2Bench.Pointers, 0x18);
                bench.Settle();
                bench.RunTo(94, clock);     // the fourth line of a row
                bench.Write(Vic2Bench.Pointers, 0x4C);
                bench.RunTo(100, 1);
                int row = before.RowStart(94);
                for (int read = 16; read <= 55; read++)
                {
                    int code = bench.Memory[0x400 + row + read - 16] & 0xFF;
                    int address = (read <= clock ? 0x2000 : 0x3000) + (code * 8) + 3;
                    int next = 0x3000 + (code * 8) + 4;
                    wrong += bench.FirstRead(94, read) == address ? string.Empty : "written in " + clock + ", read " + read + "; ";
                    wrong += bench.FirstRead(95, read) == next ? string.Empty : "written in " + clock + ", next line, read " + read + "; ";
                }
                // Pointers of sprites 0-2 follow in the same line, the character pointers in line 99.
                for (int sprite = 0; sprite < 3; sprite++)
                {
                    int read = 58 + (2 * sprite);
                    int address = (read <= clock ? 0x07F8 : 0x13F8) + sprite;
                    wrong += bench.FirstRead(94, read) == address ? string.Empty : "written in " + clock + ", sprite " + sprite + "; ";
                }
                wrong += bench.SecondRead(99, 15) == 0x1000 + row + 40 ? string.Empty : "next bad line; ";
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// Without a function of its own for the second half, all reads go to the one that is given (the machine's
        /// memory is the same in both halves then).
        /// </summary>
        [Test]
        public void OneFunctionForBothHalves_GetsAllReads()
        {
            Vic2Bench bench = new Vic2Bench();
            int matrix = 0;
            bench.Write(Vic2Bench.ControlY, 0x1B);
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Settle();
            bench.RunTo(99, 10);
            bench.Chip.SetMemoryFetcher(address =>
            {
                matrix += address >= 0x400 && address < 0x7E8 ? 1 : 0;
                return 0;
            });
            for (int i = 0; i < 50; i++)
            {
                bench.Chip.Tick();
            }
            Assert.That(matrix, Is.EqualTo(40));
        }

        /// <summary>
        /// The five refresh reads are in clocks 11 to 15 on both lengths of line ([B] 3.6.3).
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        [Test]
        public void RefreshIsNext_BeforeClocks11To15([Values] bool longLine)
        {
            Vic2Bench bench = new Vic2Bench(longLine);
            int wrong = 0;
            for (int i = 0; i < bench.Lines * bench.ClocksPerLine; i++)
            {
                bench.Tick();
                bool expected = bench.Clock >= 10 && bench.Clock <= 14;
                wrong += bench.Chip.RefreshIsNext == expected ? 0 : 1;
            }
            Assert.That(wrong, Is.Zero);
        }
    }
}
