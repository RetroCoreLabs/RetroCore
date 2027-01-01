//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Motorola.Video.MC6847;
using NUnit.Framework;

namespace RetroCore.Chips.Motorola.Tests.Video
{
    /// <summary>
    /// Tests for the characters and the block graphics of the MC6847 against Motorola's data sheets: MC6847/MC6847Y (1984)
    /// for the size, the place and the blocks, MC6847T1 Figure 24 (page 23) for the dots.
    /// </summary>
    [TestFixture]
    public class MC6847FontTests
    {
        // One line of a block: the 8 dots for a pattern of lit elements and a line of the cell.
        private delegate byte BlockLine(int elements, int line);

        private const int Characters = 64;
        private const int Rows = 12;

        // Page 18: 5 by 7 dots, "two columns to the right and three rows down within the 8x12 character element".
        [Test]
        public void EveryCharacter_LiesInItsFiveBySevenDots()
        {
            Assert.That(Font.Mc6847, Has.Length.EqualTo(Characters * Rows));
            for (int character = 0; character < Characters; character++)
            {
                for (int row = 0; row < Rows; row++)
                {
                    int allowed = row >= 3 && row <= 9 ? 0b0011_1110 : 0;
                    Assert.That(Font.Mc6847[(character * Rows) + row] & ~allowed, Is.Zero,
                        $"character {character:X2}h row {row}");
                }
            }
        }

        // The dots as MC6847T1 Figure 24 (page 23) draws them. The order of the codes is Figure 20 of the MC6847 sheet
        // (page 20): 01h = A, 11h = Q, 1Eh = up arrow, 34h = 4.
        [TestCase(0x01, "..#../.#.#./#...#/#...#/#####/#...#/#...#", TestName = "Letter_A")]
        [TestCase(0x02, "####./.#..#/.#..#/.###./.#..#/.#..#/####.", TestName = "Letter_B")]
        [TestCase(0x11, ".###./#...#/#...#/#...#/#.#.#/#..#./.##.#", TestName = "Letter_Q")]
        [TestCase(0x1E, "..#../.###./#.#.#/..#../..#../..#../..#..", TestName = "Letter_UpArrow")]
        [TestCase(0x20, "...../...../...../...../...../...../.....", TestName = "Letter_Space")]
        [TestCase(0x34, "...#./..##./.#.#./#..#./#####/...#./...#.", TestName = "Letter_4")]
        [TestCase(0x3F, ".###./#...#/....#/...#./..#../...../..#..", TestName = "Letter_QuestionMark")]
        public void Character_HasTheDotsOfTheFigure(int code, string figure)
        {
            string[] rows = figure.Split('/');
            for (int row = 0; row < rows.Length; row++)
            {
                int expected = 0;
                for (int column = 0; column < rows[row].Length; column++)
                {
                    if (rows[row][column] == '#') expected |= 0b0010_0000 >> column;
                }

                Assert.That(Font.Mc6847T1[(code * Rows) + 1 + row], Is.EqualTo((byte)expected), $"row {row}");
            }
        }

        // Only the space is empty, and no two characters look the same.
        [Test]
        public void EveryCharacter_IsDifferent()
        {
            for (int first = 0; first < Characters; first++)
            {
                for (int second = first + 1; second < Characters; second++)
                {
                    bool same = Font.Mc6847.AsSpan(first * Rows, Rows).SequenceEqual(Font.Mc6847.AsSpan(second * Rows, Rows));
                    Assert.That(same, Is.False, $"{first:X2}h and {second:X2}h");
                }
            }
        }

        // Table 3 (page 19) and Figure 21 (page 21): four blocks of 4 by 6 dots, L3 top left, L2 top right, L1 and L0 below.
        [TestCase(0b1000, 0, 5, 0xF0)]
        [TestCase(0b0100, 0, 5, 0x0F)]
        [TestCase(0b0010, 6, 11, 0xF0)]
        [TestCase(0b0001, 6, 11, 0x0F)]
        public void SemigraphicsFour_EachBitLightsItsBlock(int bits, int firstRow, int lastRow, int dots)
        {
            CheckBlock(Font.Semigraphics4, 16, bits, firstRow, lastRow, dots);
        }

        // Table 3 (page 19) and Figure 21 (page 21): six blocks of 4 by 4 dots, L5 top left, L4 top right, and so on down.
        [TestCase(0b100000, 0, 3, 0xF0)]
        [TestCase(0b010000, 0, 3, 0x0F)]
        [TestCase(0b001000, 4, 7, 0xF0)]
        [TestCase(0b000100, 4, 7, 0x0F)]
        [TestCase(0b000010, 8, 11, 0xF0)]
        [TestCase(0b000001, 8, 11, 0x0F)]
        public void SemigraphicsSix_EachBitLightsItsBlock(int bits, int firstRow, int lastRow, int dots)
        {
            CheckBlock(Font.Semigraphics6, 64, bits, firstRow, lastRow, dots);
        }

        // In every pattern of the table the block is lit when its bit is set, and dark when it is not.
        private static void CheckBlock(BlockLine table, int patterns, int bits, int firstRow, int lastRow, int dots)
        {
            for (int pattern = 0; pattern < patterns; pattern++)
            {
                int expected = (pattern & bits) != 0 ? dots : 0;
                for (int row = firstRow; row <= lastRow; row++)
                {
                    Assert.That(table(pattern, row) & dots, Is.EqualTo(expected), $"pattern {pattern} row {row}");
                }
            }
        }
    }
}
