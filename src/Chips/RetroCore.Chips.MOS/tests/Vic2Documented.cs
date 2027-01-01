//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// What the documents say about a frame in which no register changes: the reads and BA of every clock, and the
    /// colour of every dot. All tables are taken from [B] (see <see cref="Vic2Bench"/>) 3.4 to 3.13.
    /// </summary>
    internal sealed class Vic2Documented
    {
        private readonly int _clocks;
        private readonly bool _longLine;

        /// <summary>
        /// First line that can be a bad line ([B] 3.5).
        /// </summary>
        internal const int FirstBadLine = 0x30;

        // The clock in which each sprite's pointer is read ([B] 3.6.3, diagrams of the 6569 and the 6567R8).
        private static readonly int[] PointerClock63 = { 58, 60, 62, 1, 3, 5, 7, 9 };
        private static readonly int[] PointerClock65 = { 59, 61, 63, 65, 2, 4, 6, 8 };

        // The first of the five clocks with BA low for each sprite (the same diagrams).
        private static readonly int[] BaClock63 = { 55, 57, 59, 61, 63, 2, 4, 6 };
        private static readonly int[] BaClock65 = { 56, 58, 60, 62, 64, 1, 3, 5 };

        /// <summary>
        /// Makes the tables for one length of line.
        /// </summary>
        /// <param name="longLine">
        /// True for 65 clocks, false for 63.
        /// </param>
        internal Vic2Documented(bool longLine)
        {
            _longLine = longLine;
            _clocks = longLine ? 65 : 63;
        }

        /// <summary>
        /// The three low bits of $D011.
        /// </summary>
        internal int ScrollY { get; set; } = 3;

        /// <summary>
        /// Extended colour mode.
        /// </summary>
        internal bool Ecm { get; set; }

        /// <summary>
        /// Bitmap mode.
        /// </summary>
        internal bool Bmm { get; set; }

        /// <summary>
        /// Whether the picture is on, bit 4 of $D011.
        /// </summary>
        internal bool Den { get; set; } = true;

        /// <summary>
        /// $D018.
        /// </summary>
        internal int Pointers { get; set; } = 0x18;

        /// <summary>
        /// The sprites with their DMA on.
        /// </summary>
        internal int Sprites { get; set; }

        /// <summary>
        /// The line in which that DMA went on, the Y of the sprites.
        /// </summary>
        internal int SpriteTop { get; set; }

        /// <summary>
        /// Address of the video matrix ([B] 3.7.3: VM13-VM10).
        /// </summary>
        internal int Matrix => (Pointers & 0xF0) << 6;

        /// <summary>
        /// The clock of a sprite's pointer read.
        /// </summary>
        /// <param name="longLine">
        /// True for 65 clocks.
        /// </param>
        /// <param name="sprite">
        /// The sprite.
        /// </param>
        /// <returns>
        /// The clock.
        /// </returns>
        internal static int PointerClock(bool longLine, int sprite)
        {
            return longLine ? PointerClock65[sprite] : PointerClock63[sprite];
        }

        /// <summary>
        /// The colour of a dot of graphics, and whether it is foreground ([B] 3.7.3.1 to 3.7.3.8; for the
        /// foreground also 3.8.2).
        /// </summary>
        /// <param name="mode">
        /// ECM, BMM, MCM as the bits 2, 1, 0.
        /// </param>
        /// <param name="pointer">
        /// The 12 bits of the column's pointer.
        /// </param>
        /// <param name="data">
        /// The byte of the graphics read.
        /// </param>
        /// <param name="dot">
        /// The dot, 0 on the left.
        /// </param>
        /// <param name="background">
        /// The four background colours.
        /// </param>
        /// <param name="foreground">
        /// True if the dot counts for priority and collisions.
        /// </param>
        /// <returns>
        /// The colour number.
        /// </returns>
        internal static int GraphicsDot(int mode, int pointer, int data, int dot, ReadOnlySpan<byte> background, out bool foreground)
        {
            bool multicolour = (mode & 1) != 0;
            bool bitmap = (mode & 2) != 0;
            bool wide = multicolour && (bitmap || (pointer & 0x800) != 0);
            int colour = pointer >> 8;
            int bits;
            if (wide)
            {
                bits = (data >> (6 - (dot & 6))) & 3;
                foreground = bits >= 2;
            }
            else
            {
                bits = (data >> (7 - dot)) & 1;
                foreground = bits != 0;
            }
            switch (mode)
            {
                case 0:
                    return foreground ? colour : background[0];
                case 1:
                    return bits == 0 ? background[0] : foreground && (!wide || bits == 3) ? colour & 7 : background[bits];
                case 2:
                    return foreground ? (pointer >> 4) & 15 : pointer & 15;
                case 3:
                    return bits == 0 ? background[0] : bits == 1 ? (pointer >> 4) & 15 : bits == 2 ? pointer & 15 : colour;
                case 4:
                    return foreground ? colour : background[(pointer >> 6) & 3];
                default:
                    return 0;       // the invalid modes are black
            }
        }

        /// <summary>
        /// Whether a line is a bad line in a frame without changes ([B] 3.5).
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <returns>
        /// True for a bad line.
        /// </returns>
        internal bool IsBad(int line)
        {
            return Den && line >= FirstBadLine && line <= 0xF7 && (line & 7) == ScrollY;
        }

        /// <summary>
        /// Whether the 40 graphics reads of a line are made in display state: 25 rows of 8 lines from the first
        /// bad line on ([B] 3.7.1, 3.7.2 rule 5).
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <returns>
        /// True for display state.
        /// </returns>
        internal bool IsDisplay(int line)
        {
            int since = line - FirstBadLine - ScrollY;
            return Den && since >= 0 && since < 200;
        }

        /// <summary>
        /// The position in the video matrix of the first column of a line in display state.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <returns>
        /// VC at the start of the line.
        /// </returns>
        internal int RowStart(int line)
        {
            return ((line - FirstBadLine - ScrollY) >> 3) * 40;
        }

        /// <summary>
        /// The line inside the text row, RC.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <returns>
        /// 0 to 7.
        /// </returns>
        internal int RowLine(int line)
        {
            return (line - FirstBadLine - ScrollY) & 7;
        }

        /// <summary>
        /// The address of a graphics read in display state ([B] 3.7.3.1, 3.7.3.3, 3.7.3.5).
        /// </summary>
        /// <param name="code">
        /// The character code of the column.
        /// </param>
        /// <param name="vc">
        /// VC, 10 bits.
        /// </param>
        /// <param name="rc">
        /// RC, 3 bits.
        /// </param>
        /// <returns>
        /// The address.
        /// </returns>
        internal int GraphicsAddress(int code, int vc, int rc)
        {
            int address = Bmm
                ? ((Pointers & 0x08) << 10) | ((vc & 0x3FF) << 3) | rc
                : ((Pointers & 0x0E) << 10) | ((code & 0xFF) << 3) | rc;
            return Ecm ? address & 0x39FF : address;
        }

        /// <summary>
        /// The address read in the first half of a clock ([B] 3.6.3, 3.7.3, 3.8.1, 3.13).
        /// </summary>
        /// <param name="memory">
        /// The memory of the chip.
        /// </param>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <param name="clock">
        /// The clock.
        /// </param>
        /// <returns>
        /// The address.
        /// </returns>
        internal int First(ushort[] memory, int line, int clock)
        {
            if (clock >= 11 && clock <= 15)
            {
                return 0x3F00 | ((0xFF - (5 * line) - (clock - 11)) & 0xFF);
            }
            if (clock >= 16 && clock <= 55)
            {
                if (!IsDisplay(line))
                {
                    return Ecm ? 0x39FF : 0x3FFF;
                }
                int vc = RowStart(line) + clock - 16;
                return GraphicsAddress(memory[Matrix + vc], vc, RowLine(line));
            }
            for (int sprite = 0; sprite < 8; sprite++)
            {
                int pointer = PointerClock(_longLine, sprite);
                if (clock == pointer)
                {
                    return Matrix | 0x3F8 | sprite;
                }
                if (clock == (pointer == _clocks ? 1 : pointer + 1))
                {
                    int row = SpriteRow(sprite, line, clock);
                    return row < 0 ? 0x3FFF : SpriteAddress(memory, sprite, row, 1);
                }
            }
            return 0x3FFF;
        }

        /// <summary>
        /// The address read in the second half of a clock ([B] 3.6.3, 3.7.2 rule 3, 3.8.1 rule 5).
        /// </summary>
        /// <param name="memory">
        /// The memory of the chip.
        /// </param>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <param name="clock">
        /// The clock.
        /// </param>
        /// <returns>
        /// The address, or <see cref="Vic2Bench.NoRead"/> when the processor has the bus.
        /// </returns>
        internal int Second(ushort[] memory, int line, int clock)
        {
            if (clock >= 15 && clock <= 54)
            {
                return IsBad(line) ? Matrix + RowStart(line) + clock - 15 : Vic2Bench.NoRead;
            }
            for (int sprite = 0; sprite < 8; sprite++)
            {
                int pointer = PointerClock(_longLine, sprite);
                int number = clock == pointer ? 0 : clock == (pointer == _clocks ? 1 : pointer + 1) ? 2 : -1;
                if (number >= 0)
                {
                    int row = SpriteRow(sprite, line, clock);
                    return row < 0 ? Vic2Bench.NoRead : SpriteAddress(memory, sprite, row, number);
                }
            }
            return Vic2Bench.NoRead;
        }

        /// <summary>
        /// Whether BA is low in a clock ([B] 2.4.3, 3.6.3, 3.7.2 rule 3).
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <param name="clock">
        /// The clock.
        /// </param>
        /// <returns>
        /// True for low.
        /// </returns>
        internal bool BaLow(int line, int clock)
        {
            if (IsBad(line) && clock >= 12 && clock <= 54)
            {
                return true;
            }
            for (int sprite = 0; sprite < 8; sprite++)
            {
                int start = _longLine ? BaClock65[sprite] : BaClock63[sprite];
                int since = clock - start;
                // The two clocks of sprites 3-7 lie in the line after the check; their BA can begin before it.
                int spriteLine = line;
                if (since < 0)
                {
                    since += _clocks;
                    spriteLine = line - 1;
                }
                if (start < 55)
                {
                    spriteLine--;
                }
                int row = spriteLine - SpriteTop;
                if (since < 5 && ((Sprites >> sprite) & 1) != 0 && row >= 0 && row < 21)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// BA in the clocks of a line as text, in the form of <see cref="Vic2Bench.BaOfLine"/>.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <returns>
        /// One character for each clock.
        /// </returns>
        internal string BaOfLine(int line)
        {
            Span<char> text = stackalloc char[_clocks];
            for (int clock = 1; clock <= _clocks; clock++)
            {
                text[clock - 1] = BaLow(line, clock) ? '-' : 'H';
            }
            return new string(text);
        }

        /// <summary>
        /// Compares the reads of one line that has been run with the tables.
        /// </summary>
        /// <param name="bench">
        /// The chip after the line and the first clock of the next.
        /// </param>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <returns>
        /// An empty text, or the first clock that differs.
        /// </returns>
        internal string ReadsDiffer(Vic2Bench bench, int line)
        {
            for (int clock = 1; clock <= _clocks; clock++)
            {
                int first = First(bench.Memory, line, clock);
                int second = Second(bench.Memory, line, clock);
                if (bench.FirstRead(line, clock) != first || bench.SecondRead(line, clock) != second)
                {
                    return "line " + line + " clock " + clock + ": first half $" + bench.FirstRead(line, clock).ToString("X4")
                        + ", second $" + bench.SecondRead(line, clock).ToString("X4") + "; expected $" + first.ToString("X4")
                        + " and $" + second.ToString("X4") + " ($FFFF: no read); ";
                }
            }
            return bench.ReadFault;
        }

        // The row of a sprite's data that a clock belongs to, or -1 without DMA. The DMA goes on in clock 55 of the
        // line equal to Y ([B] 3.8.1 rule 2), so the clocks before that in the line still belong to the row before.
        private int SpriteRow(int sprite, int line, int clock)
        {
            int row = line - SpriteTop - (clock < 55 ? 1 : 0);
            return ((Sprites >> sprite) & 1) != 0 && row >= 0 && row < 21 ? row : -1;
        }

        private int SpriteAddress(ushort[] memory, int sprite, int row, int number)
        {
            return ((memory[Matrix | 0x3F8 | sprite] & 0xFF) << 6) | ((3 * row) + number);
        }
    }
}
