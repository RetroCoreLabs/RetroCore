//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Locks BASIC 7.0's <c>SPRDEF</c> sprite editor to the screen it is supposed to draw.
    /// </summary>
    /// <remarks>
    /// <para><b>The bug report this closes</b></para>
    /// Reported as "commodore 128 basic command sprdef shows totally messed up screen. I assume
    /// its related to memory or mmu config failure". The MMU guess was wrong, and so was the
    /// follow-up guess that the editor was drawing to a page the VIC was not showing.
    ///
    /// <para>What SPRDEF actually does is switch the VIC into BITMAP mode - <c>$D011</c> goes
    /// <c>$1B</c> to <c>$3B</c>, setting BMM - with the video matrix at <c>$1C00</c> and the
    /// bitmap at <c>$2000</c>, which is BASIC 7.0's hi-res screen. The earlier diagnosis came
    /// from dumping <c>$1C00</c> as characters; in bitmap mode that page holds colour nibbles,
    /// so reading it as text shows nonsense whatever the machine is doing.</para>
    ///
    /// <para><b>Why this asserts the picture and not the registers</b></para>
    /// Registers only say the chip was told to draw something. Counting set bytes only says
    /// something was drawn. Neither can tell a sprite-editor grid from garbage, which was the
    /// whole question. So this reads the bitmap itself and checks the shape that makes it the
    /// editor: a grid exactly 24 cells wide and 21 tall - one cell per sprite pixel, which is
    /// the size of a C64/C128 sprite - closed by a solid column down its right edge and a solid
    /// rule along its bottom.
    ///
    /// <para>Those dimensions are what make the check meaningful. A renderer that drew a
    /// plausible-looking mess would not land on 24 by 21 by accident.</para>
    /// </remarks>
    [TestFixture]
    public class C128SprdefEditorTests
    {
        /// <summary>A C64/C128 sprite is 24 pixels wide, so the editor grid is 24 cells wide.</summary>
        private const int SpriteWidthCells = 24;

        /// <summary>A C64/C128 sprite is 21 pixels tall, so the editor grid is 21 cells tall.</summary>
        private const int SpriteHeightCells = 21;

        /// <summary>Set bits, of the 64 in an 8x8 cell, above which the cell counts as solid.</summary>
        /// <remarks>
        /// The grid's own cells are drawn as light outlines and sit far below this; the border
        /// column and rule are filled and sit far above it. The gap between the two is wide, so
        /// the exact threshold does not matter.
        /// </remarks>
        private const int SolidCellBits = 40;

        /// <summary>Reads one 8x8 bitmap cell and returns how many of its 64 bits are set.</summary>
        /// <param name="c128">The machine.</param>
        /// <param name="bitmapBase">Base address of the bitmap.</param>
        /// <param name="cellColumn">Cell column, 0-39.</param>
        /// <param name="cellRow">Cell row, 0-24.</param>
        /// <returns>Number of set bits in the cell, 0 to 64.</returns>
        private static int CellBits(C128Machine c128, int bitmapBase, int cellColumn, int cellRow)
        {
            // Bitmap layout is cell-linear: each 8x8 cell is 8 consecutive bytes, and cells run
            // left to right then down - the same order as text screen RAM.
            int cell = (cellRow * 40) + cellColumn;
            int bits = 0;
            for (int b = 0; b < 8; b++)
            {
                byte row = c128.Peek((uint)(bitmapBase + (cell * 8) + b));
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((row & (1 << bit)) != 0) bits++;
                }
            }

            return bits;
        }

        [Test]
        public void Sprdef_DrawsTheSpriteEditorGrid()
        {
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null)
            {
                Assert.Ignore("C128 ROMs not present");
                return;
            }

            c128.Reset();
            for (int i = 0; i < 200; i++) c128.Run(20_000);

            for (int i = 0; i < "SPRDEF\r".Length; i++)
            {
                ((IMatrixKeyboardMachine)c128).QueueChar("SPRDEF\r"[i]);
            }

            for (int i = 0; i < 600 && c128.Keyboard.QueuedCount > 0; i++)
            {
                c128.Run(8_000);
            }

            for (int i = 0; i < 160; i++) c128.Run(20_000);

            // SPRDEF must put the VIC into bitmap mode. Without this the rest of the test would
            // be reading a text screen as a bitmap and could pass or fail for the wrong reason.
            byte d011 = c128.Peek(0xD011);
            Assert.That(d011 & 0x20, Is.Not.Zero,
                "SPRDEF must set $D011 bit 5 (BMM) - the sprite editor draws on the hi-res "
                + "bitmap screen, not the text screen. $D011 = $" + d011.ToString("X2"));

            byte d018 = c128.Peek(0xD018);
            int bank = (~c128.Peek(0xDD00)) & 0x03;

            // In bitmap mode $D018 bit 3 alone selects the bitmap: 0 = bank+$0000, 1 = bank+$2000.
            int bitmapBase = (bank * 0x4000) + (((d018 >> 3) & 0x01) * 0x2000);

            // The grid's right-hand edge: a solid column of cells immediately past the sprite's
            // 24-cell width, running the full 21 rows.
            for (int row = 0; row < SpriteHeightCells; row++)
            {
                int bits = CellBits(c128, bitmapBase, SpriteWidthCells, row);
                Assert.That(bits, Is.GreaterThan(SolidCellBits),
                    "the sprite editor's right-hand border should be solid at column "
                    + SpriteWidthCells + ", row " + row + "; that cell has " + bits + " bits set");
            }

            // The grid's bottom rule: a solid row of cells right under the sprite's 21-cell
            // height, spanning its 24-cell width.
            for (int column = 0; column < SpriteWidthCells; column++)
            {
                int bits = CellBits(c128, bitmapBase, column, SpriteHeightCells);
                Assert.That(bits, Is.GreaterThan(SolidCellBits),
                    "the sprite editor's bottom rule should be solid at row " + SpriteHeightCells
                    + ", column " + column + "; that cell has " + bits + " bits set");
            }

            // And the grid itself is drawn but NOT solid - light outlines, one cell per sprite
            // pixel. Checking this stops a renderer that simply filled the whole area from
            // passing on the two border checks alone.
            int drawnCells = 0;
            for (int row = 0; row < SpriteHeightCells; row++)
            {
                for (int column = 0; column < SpriteWidthCells; column++)
                {
                    int bits = CellBits(c128, bitmapBase, column, row);
                    Assert.That(bits, Is.LessThanOrEqualTo(SolidCellBits),
                        "the editor grid's interior should be light outlines, not filled, at "
                        + "column " + column + ", row " + row + "; that cell has " + bits
                        + " bits set");
                    if (bits > 0) drawnCells++;
                }
            }

            Assert.That(drawnCells, Is.GreaterThan((SpriteWidthCells * SpriteHeightCells) / 2),
                "most of the editor grid's " + (SpriteWidthCells * SpriteHeightCells)
                + " cells should be drawn; only " + drawnCells + " were");
        }
    }
}
