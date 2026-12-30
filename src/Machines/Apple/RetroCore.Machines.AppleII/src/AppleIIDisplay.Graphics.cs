//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.AppleII
{
    // The graphics modes: low resolution, high resolution and double high resolution.
    // Source, unless another one is named: Apple IIe Technical Reference Manual, chapter 2
    // ("Graphics Modes", Tables 2-6, 2-7 and 2-8) and chapter 7 ("The Video Display").
    public sealed partial class AppleIIDisplay
    {
        // Low resolution: two blocks of four lines in the place of one character.
        private const int BlockHeight = 4;

        // Dots of a high-resolution line, and the dots one byte holds.
        private const int HighResDots = 280;
        private const int DotsPerByte = 7;

        // Room for the dots left and right of a line, which are always off.
        private const int DotMargin = 2;

        private const byte HighBit = 0x80;

        // The sixteen colours, in the order of the nibble (Table 2-6: black, magenta, dark blue, purple,
        // dark green, gray 1, medium blue, light blue, brown, orange, gray 2, pink, light green,
        // yellow, aquamarine, white). The manual gives names only; the values are the "Master Color
        // Values" of Apple IIgs Technical Note 63.
        private static readonly uint[] Colors =
        {
            ColorBlack, 0xFFDD0033, 0xFF000099, 0xFFDD22DD, 0xFF007722, 0xFF555555, 0xFF2222FF, 0xFF66AAFF,
            0xFF885500, 0xFFFF6600, 0xFFAAAAAA, 0xFFFF9988, 0xFF11DD00, 0xFFFFFF00, 0xFF44FF99, ColorWhite,
        };

        // A lone high-resolution dot (Table 2-7), by bit 7 of its byte (2) and its column being odd (1).
        private static readonly uint[] HighResColors =
        {
            Colors[3], Colors[12],      // bit 7 off: purple, green
            Colors[6], Colors[9],       // bit 7 on: blue, orange
        };

        // Which bit of the colour number a dot sets, by its column modulo 4 (Table 2-8: the pattern
        // 1000 is dark blue = 2, 0100 dark green = 4, 0010 brown = 8, 0001 magenta = 1).
        private static ReadOnlySpan<byte> DoubleHighResWeight => [2, 4, 8, 1];

        // Low resolution shows the text page: the low half of a byte is the upper block.
        private void RenderLowRes(int page, int rows)
        {
            byte[] ram = _memory.MainRam;
            for (int row = 0; row < rows; row++)
            {
                int address = page + TextRowOffset(row);
                Span<uint> lines = _displayBuffer.AsSpan(row * CharCellHeight * ScreenWidth, CharCellHeight * ScreenWidth);
                for (int col = 0; col < TextCols; col++)
                {
                    byte blocks = ram[address + col];
                    uint upper = Colors[blocks & 0x0F];
                    uint lower = Colors[blocks >> 4];
                    int x = col * WideCellWidth;
                    for (int y = 0; y < CharCellHeight; y++)
                    {
                        lines.Slice((y * ScreenWidth) + x, WideCellWidth).Fill(y < BlockHeight ? upper : lower);
                    }
                }
            }
        }

        private void RenderHighRes(int page, int lines)
        {
            Span<bool> dots = stackalloc bool[HighResDots + (2 * DotMargin)];
            for (int y = 0; y < lines; y++)
            {
                RenderHighResLine(_memory.MainRam.AsSpan(page + HighResLineOffset(y), TextCols), dots,
                    _displayBuffer.AsSpan(y * ScreenWidth, ScreenWidth));
            }
        }

        // One line of 280 dots, each two of the 560 positions wide. Bit 0 of a byte is its left dot.
        // Bit 7 is not a dot: it delays the dots of its byte by half a dot, one position.
        //
        // The colour follows the rules of the manual (page 24): a dot that is on is white with a
        // neighbour that is on, and else has the colour of its column. The manual also says that dots
        // of one colour merge to a larger area and that alternating dots are what makes the colour, so
        // the dot between two lone ones has their colour too; every other dot that is off is black.
        private static void RenderHighResLine(ReadOnlySpan<byte> bytes, Span<bool> dots, Span<uint> line)
        {
            dots.Clear();
            for (int i = 0; i < HighResDots; i++)
            {
                dots[DotMargin + i] = (bytes[i / DotsPerByte] & (1 << (i % DotsPerByte))) != 0;
            }

            uint before = ColorBlack;
            for (int col = 0; col < bytes.Length; col++)
            {
                int delay = (bytes[col] & HighBit) != 0 ? 1 : 0;
                int first = col * DotsPerByte;

                // The delayed byte comes one position late: the last dot stays on for that long. A byte
                // that is not delayed takes the last position of a delayed one before it.
                if (delay != 0) line[first * 2] = before;

                for (int i = first; i < first + DotsPerByte; i++)
                {
                    int d = DotMargin + i;
                    uint color = ColorBlack;
                    if (dots[d])
                    {
                        color = dots[d - 1] || dots[d + 1] ? ColorWhite : HighResColors[(delay * 2) + (i & 1)];
                    }
                    else if (dots[d - 1] && dots[d + 1] && !dots[d - 2] && !dots[d + 2])
                    {
                        color = HighResColors[(delay * 2) + ((i + 1) & 1)];
                    }

                    int x = (i * 2) + delay;
                    line[x] = color;
                    if (x + 1 < line.Length) line[x + 1] = color;
                    before = color;
                }
            }
        }

        // Double high resolution: 560 dots, seven from auxiliary memory and then seven from main
        // memory; bit 7 is not used. The colour comes from the four dots of a window that moves over
        // the line; here the window reaches from one dot left of a position to two dots right of it.
        private void RenderDoubleHighRes(int page, int lines)
        {
            for (int y = 0; y < lines; y++)
            {
                int address = page + HighResLineOffset(y);
                ReadOnlySpan<byte> aux = _memory.AuxRam.AsSpan(address, TextCols);
                ReadOnlySpan<byte> main = _memory.MainRam.AsSpan(address, TextCols);
                Span<uint> line = _displayBuffer.AsSpan(y * ScreenWidth, ScreenWidth);

                int color = 0;
                for (int next = 0; next < ScreenWidth + 2; next++)
                {
                    // The dot that comes into the window has the same weight as the one that leaves it.
                    int weight = DoubleHighResWeight[next & 3];
                    color &= ~weight;
                    if (next < ScreenWidth)
                    {
                        int cell = next / DotsPerByte;
                        byte bits = (cell & 1) == 0 ? aux[cell >> 1] : main[cell >> 1];
                        if ((bits & (1 << (next % DotsPerByte))) != 0) color |= weight;
                    }
                    if (next >= 2) line[next - 2] = Colors[color];
                }
            }
        }

        // The groups of eight lines lie like the text rows; the line in its group is on address bits
        // 10 to 12 (chapter 7, "Display Address Mapping").
        private static int HighResLineOffset(int y) => ((y & 7) << 10) + TextRowOffset(y >> 3);
    }
}
