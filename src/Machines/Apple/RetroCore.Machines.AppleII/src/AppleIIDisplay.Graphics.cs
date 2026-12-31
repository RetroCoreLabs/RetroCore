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

        // Draws one line from its cells. Neighbours of one kind are drawn together, because the colour of a
        // dot depends on the dots next to it.
        //
        // Colour needs the colour burst: without it the monitor shows the dots white. The burst is left out in
        // text mode, but not for the four rows of text under graphics, so those have coloured edges
        // ("Understanding the Apple II", page 8-5; "Understanding the Apple IIe", chapter 8).
        private void DrawLine(Span<uint> line)
        {
            bool plain = _monochrome || !_hasBurst;
            int from = 0;
            while (from < TextCols)
            {
                byte kind = _cellKind[from];
                int to = from + 1;
                while (to < TextCols && _cellKind[to] == kind) to++;

                Span<uint> part = line.Slice(from * WideCellWidth, (to - from) * WideCellWidth);
                switch (kind)
                {
                    case WideDots: DrawWideDots(from, to, part, plain); break;
                    case NarrowDots: DrawNarrowDots(from, to, part, plain); break;
                    default: DrawBlocks(from, to, part, plain); break;
                }
                from = to;
            }
        }

        private void DrawBlocks(int fromCol, int toCol, Span<uint> line, bool plain)
        {
            for (int col = fromCol; col < toCol; col++)
            {
                Span<uint> cell = line.Slice((col - fromCol) * WideCellWidth, WideCellWidth);
                if (plain) DrawBlockDots(cell, _cellBits[col], col * WideCellWidth);
                else cell.Fill(Colors[_cellBits[col]]);
            }
        }

        // One line of a block on a monochrome monitor. The four bits go out over and over at 14 MHz, the
        // lowest first ("Low-Resolution Display", chapter 7; the order gives the colours of Table 2-6). A
        // cell is three and a half rounds long, and the character ROM turns the pattern half a round in
        // every second column, so the pattern goes on unbroken from cell to cell.
        private void DrawBlockDots(Span<uint> cell, int color, int firstDot)
        {
            for (int i = 0; i < cell.Length; i++)
            {
                cell[i] = (color & (1 << ((firstDot + i) & 3))) != 0 ? _litDot : ColorBlack;
            }
        }

        // Dots that are two of the 560 positions wide: high resolution, and 40-column text. Bit 0 of a byte
        // is its left dot. Bit 7 of a high-resolution byte is not a dot: it delays the dots of its byte by
        // half a dot, one position.
        //
        // The colour follows the rules of the manual (page 24): a dot that is on is white with a
        // neighbour that is on, and else has the colour of its column. The manual also says that dots
        // of one colour merge to a larger area and that alternating dots are what makes the colour, so
        // the dot between two lone ones has their colour too; every other dot that is off is black.
        // A monochrome monitor shows every dot that is on, and nothing else.
        private void DrawWideDots(int fromCol, int toCol, Span<uint> line, bool plain)
        {
            Span<bool> dots = stackalloc bool[HighResDots + (2 * DotMargin)];
            dots.Clear();
            int firstDot = fromCol * DotsPerByte;
            for (int i = firstDot; i < toCol * DotsPerByte; i++)
            {
                dots[DotMargin + i] = (_cellBits[i / DotsPerByte] & (1 << (i % DotsPerByte))) != 0;
            }

            uint before = ColorBlack;
            for (int col = fromCol; col < toCol; col++)
            {
                int delay = _cellDelayed[col] ? 1 : 0;
                int first = col * DotsPerByte;

                // The delayed byte comes one position late: the last dot stays on for that long. A byte
                // that is not delayed takes the last position of a delayed one before it.
                if (delay != 0) line[(first - firstDot) * 2] = before;

                for (int i = first; i < first + DotsPerByte; i++)
                {
                    int d = DotMargin + i;
                    uint color = ColorBlack;
                    if (plain)
                    {
                        if (dots[d]) color = _litDot;
                    }
                    else if (dots[d])
                    {
                        color = dots[d - 1] || dots[d + 1] ? ColorWhite : HighResColors[(delay * 2) + (i & 1)];
                    }
                    else if (dots[d - 1] && dots[d + 1] && !dots[d - 2] && !dots[d + 2])
                    {
                        color = HighResColors[(delay * 2) + ((i + 1) & 1)];
                    }

                    int x = ((i - firstDot) * 2) + delay;
                    line[x] = color;
                    if (x + 1 < line.Length) line[x + 1] = color;
                    before = color;
                }
            }
        }

        // Dots of one position: double high resolution, seven from auxiliary memory and then seven from main
        // memory, and 80-column text. The colour comes from the four dots of a window that moves over the
        // line; here the window reaches from one dot left of a position to two dots right of it.
        // A monochrome monitor shows the 560 dots themselves.
        private void DrawNarrowDots(int fromCol, int toCol, Span<uint> line, bool plain)
        {
            int first = fromCol * WideCellWidth;
            int end = toCol * WideCellWidth;
            if (plain)
            {
                for (int x = first; x < end; x++) line[x - first] = IsNarrowDotOn(x) ? _litDot : ColorBlack;
                return;
            }

            int color = 0;
            for (int next = first; next < end + 2; next++)
            {
                // The dot that comes into the window has the same weight as the one that leaves it.
                int weight = DoubleHighResWeight[next & 3];
                color &= ~weight;
                if (next < end && IsNarrowDotOn(next)) color |= weight;
                if (next >= first + 2) line[next - first - 2] = Colors[color];
            }
        }

        private bool IsNarrowDotOn(int x) => (_cellBits[x / WideCellWidth] & (1 << (x % WideCellWidth))) != 0;
    }
}
