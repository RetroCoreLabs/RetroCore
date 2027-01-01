//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Mullard.Tests
{
    /// <summary>
    /// Puts teletext codes on the screen of an <see cref="SAA5050"/> and gives back the picture of a cell.
    /// </summary>
    internal sealed class TeletextBench
    {
        /// <summary>
        /// The space that rows are filled with.
        /// </summary>
        public const int Space = 0x20;

        private readonly byte[] _screen = new byte[SAA5050.Columns * SAA5050.Rows];

        /// <summary>
        /// Makes an empty screen.
        /// </summary>
        public TeletextBench()
        {
            for (int i = 0; i < _screen.Length; i++)
            {
                _screen[i] = Space;
            }
        }

        /// <summary>
        /// The chip.
        /// </summary>
        public SAA5050 Chip { get; } = new SAA5050();

        /// <summary>
        /// The colours by their three bits: bit 0 red, bit 1 green, bit 2 blue.
        /// </summary>
        /// <param name="colour">
        /// The number of the colour.
        /// </param>
        /// <returns>
        /// The colour of a pixel.
        /// </returns>
        public static uint Colour(int colour)
        {
            uint red = (colour & 1) != 0 ? 0xFF0000u : 0;
            uint green = (colour & 2) != 0 ? 0x00FF00u : 0;
            uint blue = (colour & 4) != 0 ? 0x0000FFu : 0;
            return 0xFF000000u | red | green | blue;
        }

        /// <summary>
        /// Puts codes on a row, from its start, and draws the screen.
        /// </summary>
        /// <param name="row">
        /// The row.
        /// </param>
        /// <param name="codes">
        /// The codes.
        /// </param>
        /// <returns>
        /// This bench.
        /// </returns>
        public TeletextBench Show(int row, params int[] codes)
        {
            for (int i = 0; i < SAA5050.Columns; i++)
            {
                _screen[(row * SAA5050.Columns) + i] = i < codes.Length ? (byte)codes[i] : (byte)Space;
            }

            Chip.RenderFromBuffer(_screen);
            return this;
        }

        /// <summary>
        /// The pixels of a cell, line by line.
        /// </summary>
        /// <param name="column">
        /// The column.
        /// </param>
        /// <param name="row">
        /// The row.
        /// </param>
        /// <returns>
        /// The colours.
        /// </returns>
        public uint[] Cell(int column, int row = 0)
        {
            uint[] picture = Chip.GetDisplayBuffer()!;
            uint[] cell = new uint[SAA5050.CellWidth * SAA5050.CellHeight];
            for (int y = 0; y < SAA5050.CellHeight; y++)
            {
                for (int x = 0; x < SAA5050.CellWidth; x++)
                {
                    int line = (row * SAA5050.CellHeight) + y;
                    cell[(y * SAA5050.CellWidth) + x] = picture[(line * SAA5050.FramebufferWidth) + (column * SAA5050.CellWidth) + x];
                }
            }

            return cell;
        }

        /// <summary>
        /// The cell a code gives alone, in given colours: in the alphanumeric set or as graphics.
        /// </summary>
        /// <param name="code">
        /// The code.
        /// </param>
        /// <param name="isGraphics">
        /// Whether it comes after a graphics colour.
        /// </param>
        /// <param name="colour">
        /// The colour of the character.
        /// </param>
        /// <param name="background">
        /// The colour behind it.
        /// </param>
        /// <param name="isSeparated">
        /// Whether the blocks are separated.
        /// </param>
        /// <returns>
        /// The colours.
        /// </returns>
        public static uint[] Alone(int code, bool isGraphics, int colour, int background, bool isSeparated = false)
        {
            // In white on black, then with the two colours put in.
            TeletextBench bench = new TeletextBench();
            bench.Show(0, isGraphics ? 0x17 : 0x07, isSeparated ? 0x1A : 0x19, code);
            uint[] cell = bench.Cell(2);
            uint white = Colour(7);
            for (int i = 0; i < cell.Length; i++)
            {
                cell[i] = cell[i] == white ? Colour(colour) : Colour(background);
            }

            return cell;
        }

        /// <summary>
        /// A cell of one colour.
        /// </summary>
        /// <param name="colour">
        /// The colour.
        /// </param>
        /// <returns>
        /// The colours.
        /// </returns>
        public static uint[] Blank(int colour)
        {
            uint[] cell = new uint[SAA5050.CellWidth * SAA5050.CellHeight];
            for (int i = 0; i < cell.Length; i++)
            {
                cell[i] = Colour(colour);
            }

            return cell;
        }
    }
}
