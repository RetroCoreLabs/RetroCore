//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.Video.VDC;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The cursor of the VDC: its modes, its place on the screen, its first scan line, and that it
    /// reverses what is under it.
    /// </summary>
    /// <remarks>
    /// Source: Commodore 128 Programmer's Reference Guide, chapter 10, R10, R11, R14/R15 and R24(6).
    /// </remarks>
    [TestFixture]
    public class Vdc8563CursorTests
    {
        private const int Columns = 10;
        private const int Rows = 4;
        private const int ModeSolid = 0x00;
        private const int ModeNone = 0x20;
        private const int ModeBlink16 = 0x40;
        private const int ModeBlink32 = 0x60;
        private const int Shape = 0x35;

        /// <summary>
        /// A screen full of one character, with the cursor to the bottom of the cell.
        /// </summary>
        private static Vdc8563Bench NewScreen(int lines, int cursorMode, int firstLine, int place)
        {
            Vdc8563Bench bench = new Vdc8563Bench(16384);
            bench.ProgramScreen(Columns, Rows, lines, false, 0xE4);
            bench.OpenMemory(Vdc8563Bench.CharacterBase);
            for (int i = 0; i < 16; i++)
            {
                bench.WriteNext(Shape + i);
            }

            bench.Write(VdcRegister.CM, cursorMode | firstLine);
            bench.Write(VdcRegister.CE, 31); // past the last line of every cell used here
            bench.WritePair(VdcRegister.CP_HI, VdcRegister.CP_LO, place);
            return bench;
        }

        private static void ExpectScreen(Vdc8563Bench bench, int lines, int cursorCell, int firstLine, bool isScreenReversed, string what)
        {
            for (int cell = 0; cell < Columns * Rows; cell++)
            {
                for (int line = 0; line < lines; line++)
                {
                    int pattern = Shape + line;
                    if (isScreenReversed)
                    {
                        pattern ^= 0xFF;
                    }

                    if (cell == cursorCell && line >= firstLine)
                    {
                        pattern ^= 0xFF;
                    }

                    bench.ExpectCellLine(cell % Columns, cell / Columns, line, pattern, 14, 4, what);
                }
            }
        }

        /// <summary>
        /// A solid cursor (mode 00) reverses its cell from the first line of register 10 on, in every
        /// frame, and only its cell. Every cell of the screen.
        /// </summary>
        [Test]
        public void SolidCursor_ReversesItsCellOnly_AtEveryPlace([Values] bool isScreenReversed)
        {
            for (int cell = 0; cell < Columns * Rows; cell++)
            {
                Vdc8563Bench bench = NewScreen(8, ModeSolid, 2, Vdc8563Bench.ScreenBase + cell);
                bench.Write(VdcRegister.VSS, isScreenReversed ? 0x60 : 0x20);
                bench.RunFrame();
                ExpectScreen(bench, 8, cell, 2, isScreenReversed, "cursor in cell " + cell);
            }
        }

        /// <summary>
        /// Every first line, 0 to 31. A first line past the cell shows no cursor.
        /// </summary>
        [Test]
        public void FirstLine_EveryValue([Range(0, 31)] int firstLine, [Values(8, 12)] int lines)
        {
            Vdc8563Bench bench = NewScreen(lines, ModeSolid, firstLine, 13);
            bench.RunFrame();
            ExpectScreen(bench, lines, 13, firstLine, false, "first line " + firstLine);
        }

        /// <summary>
        /// Registers 14/15 hold a memory address, not a place on the screen: the cursor moves on the
        /// screen when the start of the screen moves, and an address off the screen shows no cursor.
        /// </summary>
        [Test]
        public void Place_IsAnAddressInScreenMemory([Values(0x0000, 0x0005, 0x0100, 0x07F0)] int start)
        {
            for (int offset = -2; offset < (Columns * Rows) + 2; offset++)
            {
                Vdc8563Bench bench = NewScreen(8, ModeSolid, 0, (start + offset) & 0xFFFF);
                bench.WritePair(VdcRegister.DS_HI, VdcRegister.DS_LO, start);
                bench.RunFrame();
                ExpectScreen(bench, 8, offset, 0, false, "screen at " + start + ", cursor at offset " + offset);
            }
        }

        /// <summary>
        /// With R27 bytes left out between the rows the cursor is still found by its address, and it
        /// is not shown when its address lies in the bytes left out.
        /// </summary>
        [Test]
        public void Place_WithARowStep()
        {
            const int extra = 3;
            for (int address = 0; address < (Columns + extra) * Rows; address++)
            {
                Vdc8563Bench bench = NewScreen(8, ModeSolid, 0, address);
                bench.Write(VdcRegister.AI, extra);
                bench.RunFrame();
                int row = address / (Columns + extra);
                int column = address % (Columns + extra);
                int cell = column < Columns ? (row * Columns) + column : -1;
                ExpectScreen(bench, 8, cell, 0, false, "cursor at address " + address);
            }
        }

        /// <summary>
        /// Mode 01 shows no cursor in any frame; mode 00 shows it in every frame.
        /// </summary>
        [Test]
        public void SolidAndNone_DoNotBlink([Values] bool isShown)
        {
            Vdc8563Bench bench = NewScreen(8, isShown ? ModeSolid : ModeNone, 0, 7);
            for (int frame = 0; frame < 140; frame++)
            {
                bench.RunFrame();
                ExpectScreen(bench, 8, isShown ? 7 : -1, 0, false, "frame " + frame);
            }
        }

        /// <summary>
        /// Modes 10 and 11 blink: the cursor is shown and hidden in turn, always for the same number
        /// of frames, and mode 10 (1/16 of the frame rate) is twice as fast as mode 11 (1/32).
        /// </summary>
        [Test]
        public void BlinkModes_Mode10IsTwiceAsFastAsMode11()
        {
            int fast = FramesOfOneBlink(ModeBlink16);
            int slow = FramesOfOneBlink(ModeBlink32);
            Assert.That(slow, Is.EqualTo(2 * fast));
        }

        /// <summary>
        /// Frames from one appearance of the cursor to the next, the same three times over.
        /// </summary>
        private static int FramesOfOneBlink(int mode)
        {
            Vdc8563Bench bench = NewScreen(8, mode, 0, 7);
            int[] appearances = new int[4];
            int found = 0;
            bool wasShown = true;
            for (int frame = 0; frame < 600 && found < 4; frame++)
            {
                bench.RunFrame();
                bool isShown = bench.CellLine(7, 0, 0)[0] == VdcPalette.Colors[14]; // bit 7 of the shape is 0
                if (isShown && !wasShown)
                {
                    appearances[found] = frame;
                    found++;
                }

                ExpectScreen(bench, 8, isShown ? 7 : -1, 0, false, "frame " + frame);
                wasShown = isShown;
            }

            Assert.That(found, Is.EqualTo(4), "times the cursor came back in 600 frames");
            int length = appearances[1] - appearances[0];
            Assert.That(appearances[2] - appearances[1], Is.EqualTo(length), "the second blink");
            Assert.That(appearances[3] - appearances[2], Is.EqualTo(length), "the third blink");
            return length;
        }

        /// <summary>
        /// The cursor, the reverse attribute and the reverse screen each reverse once: all eight
        /// combinations. An underline under the cursor is reversed with the rest.
        /// </summary>
        [Test]
        public void Cursor_ReversesOnceMore([Values] bool hasCursor, [Values] bool isCharacterReversed, [Values] bool isScreenReversed, [Values] bool isUnderlined)
        {
            Vdc8563Bench bench = NewScreen(8, hasCursor ? ModeSolid : ModeNone, 0, 0);
            int attribute = 0x0C | (isCharacterReversed ? Vdc8563Bench.AttributeReverse : 0)
                | (isUnderlined ? Vdc8563Bench.AttributeUnderline : 0);
            bench.Write(VdcRegister.HSS, 0x40);
            bench.Write(VdcRegister.VSS, isScreenReversed ? 0x60 : 0x20);
            bench.Write(VdcRegister.UL, 7);
            bench.Poke(Vdc8563Bench.AttributeBase, attribute);
            bench.RunFrame();
            for (int line = 0; line < 8; line++)
            {
                int pattern = Vdc8563Bench.Decorate(Shape + line, line, attribute, 7, isScreenReversed);
                bench.ExpectCellLine(0, 0, line, hasCursor ? pattern ^ 0xFF : pattern, 12, 4, "the cell");
            }
        }
    }
}
