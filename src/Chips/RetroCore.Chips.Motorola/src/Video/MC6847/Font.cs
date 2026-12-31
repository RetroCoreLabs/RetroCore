//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Motorola.Video.MC6847
{
    /// <summary>
    /// The dots of the 64 characters inside the MC6847 and of its block graphics.
    /// </summary>
    /// <remarks>
    /// <para><b>Where the characters come from</b></para>
    /// Two data sheets of Motorola:
    ///  - MC6847/MC6847Y data sheet (1984): 64 characters of 5 by 7 dots (Table 3, page 19) in the order of Figure 20
    ///    (page 20), placed two columns to the right and three rows down in a cell of 8 by 12 dots (page 18). Its
    ///    Figure 19 (page 20) draws the dots of one character only, the B; Figure 20 prints the others as plain type.
    ///  - MC6847T1 data sheet, Figure 24 "Character ROM pattern" (page 23): the dots of every character of the later
    ///    MC6847T1. The dots here were read from that drawing.
    /// So the shapes are those of the MC6847T1, and the place in the cell is that of the MC6847. No drawing by Motorola of
    /// the other 63 characters of the first MC6847 was found; a shape may differ from that chip.
    /// <para><b>What was chosen where the two sheets differ</b></para>
    ///  - B: Figure 19 of the MC6847 sheet has its upright line in the first column, Figure 24 in the second. The MC6847T1
    ///    sheet prints the first form too, as a "typical character" (its Figure 23), beside its real pattern in Figure 24,
    ///    so that drawing is an example and not the pattern of the chip. Figure 24 is followed.
    ///  - Comma and semicolon: the MC6847T1 has room below the seven rows and lets them reach two rows into it. The MC6847
    ///    has seven rows only, so both are moved up two rows, with the same shape.
    /// <para><b>Where the block graphics come from</b></para>
    /// MC6847/MC6847Y data sheet, Table 3 (page 19) and Figure 21 (page 21): Semigraphics 4 is two by two blocks of 4 by 6
    /// dots, Semigraphics 6 is two by three blocks of 4 by 4 dots. The highest bit is the block at the top left, the next
    /// one the block to the right of it, and so on downwards.
    /// </remarks>
    internal static class Font
    {
        private const int CharacterCount = 64;
        private const int CellRows = 12;       // rows of a cell, page 18
        private const int FirstLetterRow = 3;  // "three rows down", page 18
        private const int LetterRows = 7;      // 5 by 7 dots, page 18
        private const int LetterShift = 1;     // bit 4 of a row goes to bit 5: "two columns to the right" of bit 7, page 18
        private const byte LeftBlock = 0xF0;   // four dots wide, Table 3, page 19
        private const byte RightBlock = 0x0F;

        /// <summary>
        /// The characters row by row: character number times 12, plus the row. Bit 7 is the leftmost dot, 1 = part of the letter.
        /// </summary>
        internal static readonly byte[] font_6847 = PlaceLetters();

        /// <summary>
        /// Semigraphics 4, by the bits L3 to L0 and the row. Bit 7 is the leftmost dot, 1 = lit.
        /// </summary>
        internal static readonly byte[,] semi_graph_4 = DrawBlocks(2);

        /// <summary>
        /// Semigraphics 6, by the bits L5 to L0 and the row. Bit 7 is the leftmost dot, 1 = lit.
        /// </summary>
        internal static readonly byte[,] semi_graph_6 = DrawBlocks(3);

        // Seven rows of five dots for each character, the leftmost dot in bit 4.
        private static ReadOnlySpan<byte> Letters => new byte[]
        {
            0b01110, 0b10001, 0b00001, 0b01101, 0b10011, 0b10001, 0b01110,   // 00h @
            0b00100, 0b01010, 0b10001, 0b10001, 0b11111, 0b10001, 0b10001,   // 01h A
            0b11110, 0b01001, 0b01001, 0b01110, 0b01001, 0b01001, 0b11110,   // 02h B
            0b01110, 0b10001, 0b10000, 0b10000, 0b10000, 0b10001, 0b01110,   // 03h C
            0b11110, 0b01001, 0b01001, 0b01001, 0b01001, 0b01001, 0b11110,   // 04h D
            0b11111, 0b10000, 0b10000, 0b11100, 0b10000, 0b10000, 0b11111,   // 05h E
            0b11111, 0b10000, 0b10000, 0b11100, 0b10000, 0b10000, 0b10000,   // 06h F
            0b01111, 0b10000, 0b10000, 0b10011, 0b10001, 0b10001, 0b01111,   // 07h G
            0b10001, 0b10001, 0b10001, 0b11111, 0b10001, 0b10001, 0b10001,   // 08h H
            0b01110, 0b00100, 0b00100, 0b00100, 0b00100, 0b00100, 0b01110,   // 09h I
            0b00001, 0b00001, 0b00001, 0b00001, 0b10001, 0b10001, 0b01110,   // 0Ah J
            0b10001, 0b10010, 0b10100, 0b11000, 0b10100, 0b10010, 0b10001,   // 0Bh K
            0b10000, 0b10000, 0b10000, 0b10000, 0b10000, 0b10000, 0b11111,   // 0Ch L
            0b10001, 0b11011, 0b10101, 0b10101, 0b10001, 0b10001, 0b10001,   // 0Dh M
            0b10001, 0b10001, 0b11001, 0b10101, 0b10011, 0b10001, 0b10001,   // 0Eh N
            0b01110, 0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b01110,   // 0Fh O
            0b11110, 0b10001, 0b10001, 0b11110, 0b10000, 0b10000, 0b10000,   // 10h P
            0b01110, 0b10001, 0b10001, 0b10001, 0b10101, 0b10010, 0b01101,   // 11h Q
            0b11110, 0b10001, 0b10001, 0b11110, 0b10100, 0b10010, 0b10001,   // 12h R
            0b01110, 0b10001, 0b10000, 0b01110, 0b00001, 0b10001, 0b01110,   // 13h S
            0b11111, 0b00100, 0b00100, 0b00100, 0b00100, 0b00100, 0b00100,   // 14h T
            0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b01110,   // 15h U
            0b10001, 0b10001, 0b10001, 0b01010, 0b01010, 0b00100, 0b00100,   // 16h V
            0b10001, 0b10001, 0b10001, 0b10001, 0b10101, 0b11011, 0b10001,   // 17h W
            0b10001, 0b10001, 0b01010, 0b00100, 0b01010, 0b10001, 0b10001,   // 18h X
            0b10001, 0b10001, 0b01010, 0b00100, 0b00100, 0b00100, 0b00100,   // 19h Y
            0b11111, 0b00001, 0b00010, 0b00100, 0b01000, 0b10000, 0b11111,   // 1Ah Z
            0b01110, 0b01000, 0b01000, 0b01000, 0b01000, 0b01000, 0b01110,   // 1Bh [
            0b00000, 0b10000, 0b01000, 0b00100, 0b00010, 0b00001, 0b00000,   // 1Ch backslash
            0b01110, 0b00010, 0b00010, 0b00010, 0b00010, 0b00010, 0b01110,   // 1Dh ]
            0b00100, 0b01110, 0b10101, 0b00100, 0b00100, 0b00100, 0b00100,   // 1Eh up arrow
            0b00000, 0b00100, 0b01000, 0b11111, 0b01000, 0b00100, 0b00000,   // 1Fh left arrow
            0b00000, 0b00000, 0b00000, 0b00000, 0b00000, 0b00000, 0b00000,   // 20h space
            0b00100, 0b00100, 0b00100, 0b00100, 0b00100, 0b00000, 0b00100,   // 21h !
            0b01010, 0b01010, 0b01010, 0b00000, 0b00000, 0b00000, 0b00000,   // 22h "
            0b01010, 0b01010, 0b11111, 0b00000, 0b11111, 0b01010, 0b01010,   // 23h #
            0b00100, 0b01111, 0b10000, 0b01110, 0b00001, 0b11110, 0b00100,   // 24h $
            0b11000, 0b11001, 0b00010, 0b00100, 0b01000, 0b10011, 0b00011,   // 25h %
            0b01000, 0b10100, 0b10100, 0b01000, 0b10101, 0b10010, 0b01101,   // 26h &
            0b01100, 0b01100, 0b01000, 0b10000, 0b00000, 0b00000, 0b00000,   // 27h '
            0b00010, 0b00100, 0b01000, 0b01000, 0b01000, 0b00100, 0b00010,   // 28h (
            0b01000, 0b00100, 0b00010, 0b00010, 0b00010, 0b00100, 0b01000,   // 29h )
            0b00000, 0b00100, 0b10101, 0b01110, 0b01110, 0b10101, 0b00100,   // 2Ah *
            0b00000, 0b00100, 0b00100, 0b11111, 0b00100, 0b00100, 0b00000,   // 2Bh +
            0b00000, 0b00000, 0b00000, 0b01100, 0b01100, 0b01000, 0b10000,   // 2Ch ,
            0b00000, 0b00000, 0b00000, 0b11111, 0b00000, 0b00000, 0b00000,   // 2Dh -
            0b00000, 0b00000, 0b00000, 0b00000, 0b00000, 0b01100, 0b01100,   // 2Eh .
            0b00000, 0b00001, 0b00010, 0b00100, 0b01000, 0b10000, 0b00000,   // 2Fh /
            0b01110, 0b10001, 0b10011, 0b10101, 0b11001, 0b10001, 0b01110,   // 30h 0
            0b00100, 0b01100, 0b00100, 0b00100, 0b00100, 0b00100, 0b01110,   // 31h 1
            0b01110, 0b10001, 0b00001, 0b01110, 0b10000, 0b10000, 0b11111,   // 32h 2
            0b01110, 0b10001, 0b00001, 0b00110, 0b00001, 0b10001, 0b01110,   // 33h 3
            0b00010, 0b00110, 0b01010, 0b10010, 0b11111, 0b00010, 0b00010,   // 34h 4
            0b11111, 0b10000, 0b11110, 0b00001, 0b00001, 0b10001, 0b01110,   // 35h 5
            0b00110, 0b01000, 0b10000, 0b11110, 0b10001, 0b10001, 0b01110,   // 36h 6
            0b11111, 0b00001, 0b00010, 0b00100, 0b01000, 0b10000, 0b10000,   // 37h 7
            0b01110, 0b10001, 0b10001, 0b01110, 0b10001, 0b10001, 0b01110,   // 38h 8
            0b01110, 0b10001, 0b10001, 0b01111, 0b00001, 0b00010, 0b01100,   // 39h 9
            0b00000, 0b00000, 0b01100, 0b01100, 0b00000, 0b01100, 0b01100,   // 3Ah :
            0b01100, 0b01100, 0b00000, 0b01100, 0b01100, 0b01000, 0b10000,   // 3Bh ;
            0b00010, 0b00100, 0b01000, 0b10000, 0b01000, 0b00100, 0b00010,   // 3Ch <
            0b00000, 0b00000, 0b11111, 0b00000, 0b11111, 0b00000, 0b00000,   // 3Dh =
            0b01000, 0b00100, 0b00010, 0b00001, 0b00010, 0b00100, 0b01000,   // 3Eh >
            0b01110, 0b10001, 0b00001, 0b00010, 0b00100, 0b00000, 0b00100,   // 3Fh ?
        };

        // Put the 5 by 7 dots at their place in the cell of 8 by 12.
        private static byte[] PlaceLetters()
        {
            byte[] cells = new byte[CharacterCount * CellRows];
            for (int character = 0; character < CharacterCount; character++)
            {
                for (int row = 0; row < LetterRows; row++)
                {
                    cells[(character * CellRows) + FirstLetterRow + row] =
                        (byte)(Letters[(character * LetterRows) + row] << LetterShift);
                }
            }

            return cells;
        }

        // Every pattern of a cell cut in two columns and the given number of rows of blocks.
        private static byte[,] DrawBlocks(int blockRows)
        {
            int patterns = 1 << (2 * blockRows);
            int rowsPerBlock = CellRows / blockRows;
            byte[,] cells = new byte[patterns, CellRows];
            for (int pattern = 0; pattern < patterns; pattern++)
            {
                for (int row = 0; row < CellRows; row++)
                {
                    int rightBit = 2 * (blockRows - 1 - (row / rowsPerBlock));
                    int left = (pattern & (2 << rightBit)) != 0 ? LeftBlock : 0;
                    int right = (pattern & (1 << rightBit)) != 0 ? RightBlock : 0;
                    cells[pattern, row] = (byte)(left | right);
                }
            }

            return cells;
        }
    }
}
