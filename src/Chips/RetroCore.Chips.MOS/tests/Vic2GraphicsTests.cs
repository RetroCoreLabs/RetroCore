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
    /// The eight graphics modes, dot by dot: colours, foreground and background, idle state and XSCROLL. From
    /// [B] 3.7.3.1 to 3.7.3.9 and 3.8.2 (see <see cref="Vic2Bench"/>).
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Vic2GraphicsTests
    {
        private const int WindowLeft = 24;
        private const int WindowRight = 344;
        private const int WindowTop = 51;
        private const int WindowEnd = 251;
        private const int SpriteLines = 21;

        /// <summary>
        /// Tells whether a dot is foreground.
        /// </summary>
        /// <param name="line">
        /// The raster line.
        /// </param>
        /// <param name="x">
        /// X on the scale of the sprites.
        /// </param>
        /// <returns>
        /// True for foreground.
        /// </returns>
        private delegate bool ForegroundAt(int line, int x);

        /// <summary>
        /// All dots of the window in every mode, with every XSCROLL and YSCROLL, random characters, colours and
        /// bitmap bytes, and all 16 values in each background register. The lines above the first row and below the last
        /// are idle ([B] 3.7.3.1 to 3.7.3.9; the shift register is loaded XSCROLL dots later, 3.7.3).
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        /// <param name="mode">
        /// ECM, BMM, MCM as bits 2, 1, 0.
        /// </param>
        [Test]
        public void EveryDot_InEveryMode_WithEveryScroll([Values] bool longLine, [Range(0, 7)] int mode)
        {
            Vic2Bench bench = new Vic2Bench(longLine);
            new Vic2Numbers(40 + mode).Fill(bench.Memory);
            Vic2Documented documented = new Vic2Documented(longLine) { Ecm = (mode & 4) != 0, Bmm = (mode & 2) != 0 };
            bench.Write(Vic2Bench.Pointers, documented.Pointers);
            bench.Write(Vic2Bench.BorderColour, 14);
            Span<byte> background = stackalloc byte[4];
            string wrong = string.Empty;
            for (int scroll = 0; scroll < 64 && wrong.Length < 500; scroll++)
            {
                int scrollX = scroll & 7;
                documented.ScrollY = scroll >> 3;
                for (int i = 0; i < 4; i++)
                {
                    background[i] = (byte)((scroll + (5 * i)) & 15);
                    bench.Write(Vic2Bench.Background + i, background[i]);
                }
                bench.Write(Vic2Bench.ControlX, 0x08 | ((mode & 1) << 4) | scrollX);
                bench.Write(Vic2Bench.ControlY, 0x18 | ((mode & 6) << 4) | documented.ScrollY);
                Vic2Picture picture = bench.Draw();
                for (int line = WindowTop; line < WindowEnd; line++)
                {
                    // The dots before the first column are "0" dots. In the modes in which a "0" dot takes its
                    // colour from the pointer no document says which pointer that is.
                    int from = mode == 2 || mode == 4 ? WindowLeft + scrollX : WindowLeft;
                    for (int x = from; x < WindowRight; x++)
                    {
                        int expected = Expected(bench, documented, mode, scrollX, line, x, background, out _);
                        if (picture.At(x, line) != expected && wrong.Length < 500)
                        {
                            wrong += "scroll " + scroll + " line " + line + " X " + x + ": " + picture.At(x, line)
                                + ", expected " + expected + "; ";
                        }
                    }
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// Foreground and background of the dots in every mode, tried with sprites of a single dot that stand
        /// at other places in every line: a collision shows a foreground dot, also in the three modes that show black
        /// ([B] 3.8.2, 3.7.3.2, 3.7.3.5 to 3.7.3.8).
        /// </summary>
        /// <param name="mode">
        /// ECM, BMM, MCM as bits 2, 1, 0.
        /// </param>
        [Test]
        public void ForegroundDots_InEveryMode([Range(0, 7)] int mode)
        {
            Vic2Bench bench = new Vic2Bench();
            new Vic2Numbers(50 + mode).Fill(bench.Memory);
            Vic2Documented documented = new Vic2Documented(false) { Ecm = (mode & 4) != 0, Bmm = (mode & 2) != 0 };
            bench.Write(Vic2Bench.Pointers, documented.Pointers);
            string wrong = string.Empty;
            for (int scrollX = 0; scrollX < 8; scrollX++)
            {
                bench.Write(Vic2Bench.ControlX, 0x08 | ((mode & 1) << 4) | scrollX);
                bench.Write(Vic2Bench.ControlY, 0x1B | ((mode & 6) << 4));
                bench.Settle();
                int scroll = scrollX;
                wrong += ForegroundDiffers(bench, scrollX, (line, x) =>
                {
                    Expected(bench, documented, mode, scroll, line, x, new byte[4], out bool foreground);
                    return foreground;
                });
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// Idle state over the whole window, with another byte at $3FFF and at $39FF in every line: the pointer
        /// counts as twelve zeros, and with ECM the byte comes from $39FF ([B] 3.7.3.9). The picture is on, but DEN
        /// was 0 in line $30, so there is no bad line ([B] 3.5).
        /// </summary>
        /// <param name="mode">
        /// ECM, BMM, MCM as bits 2, 1, 0.
        /// </param>
        [Test]
        public void IdleState_ShowsEveryByte_InEveryMode([Range(0, 7)] int mode)
        {
            Vic2Bench bench = new Vic2Bench();
            bool ecm = (mode & 4) != 0;
            int control = 0x0B | ((mode & 6) << 4);
            Span<byte> background = stackalloc byte[4];
            for (int i = 0; i < 4; i++)
            {
                background[i] = (byte)(5 + i);
                bench.Write(Vic2Bench.Background + i, 5 + i);
            }
            bench.Write(Vic2Bench.ControlX, 0x08 | ((mode & 1) << 4));
            string wrong = string.Empty;
            for (int pass = 0; pass < 2; pass++)
            {
                bench.Write(Vic2Bench.ControlY, control);
                bench.Settle();
                bench.RunTo(0x32, 5);
                bench.Write(Vic2Bench.ControlY, control | 0x10);
                for (int line = WindowTop; line < WindowEnd; line++)
                {
                    bench.RunTo(line, 8);
                    int data = ((pass * 100) + line) & 0xFF;
                    bench.Memory[0x3FFF] = (ushort)(ecm ? 0xF00 | ~data & 0xFF : data | 0xF00);
                    bench.Memory[0x39FF] = (ushort)(ecm ? data | 0xF00 : 0xF00 | ~data & 0xFF);
                }
                Vic2Picture picture = bench.Finish();
                for (int line = WindowTop; line < WindowEnd; line++)
                {
                    int data = ((pass * 100) + line) & 0xFF;
                    for (int x = WindowLeft; x < WindowRight; x++)
                    {
                        int expected = Vic2Documented.GraphicsDot(mode, 0, data, x & 7, background, out _);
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
        /// Idle state gives foreground dots like any other data ([B] 3.7.3.9: the modes work as usual; 3.8.2).
        /// </summary>
        /// <param name="mode">
        /// ECM, BMM, MCM as bits 2, 1, 0.
        /// </param>
        [Test]
        public void IdleState_ForegroundDots_InEveryMode([Range(0, 7)] int mode)
        {
            Vic2Bench bench = new Vic2Bench();
            int control = 0x0B | ((mode & 6) << 4);
            string wrong = string.Empty;
            bench.Write(Vic2Bench.ControlX, 0x08 | ((mode & 1) << 4));
            for (int pass = 0; pass < 4; pass++)
            {
                int data = 0x1B << pass;
                bench.Memory[0x3FFF] = (ushort)data;
                bench.Memory[0x39FF] = (ushort)data;
                bench.Write(Vic2Bench.ControlY, control);
                bench.Settle();
                bench.RunTo(0x32, 5);
                bench.Write(Vic2Bench.ControlY, control | 0x10);
                wrong += ForegroundDiffers(bench, pass, (line, x) =>
                {
                    Vic2Documented.GraphicsDot(mode, 0, data & 0xFF, x & 7, new byte[4], out bool foreground);
                    return foreground;
                });
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// XSCROLL changed inside a line, all 56 changes: larger, and that many background dots stand between two
        /// columns; smaller, and one column is that much shorter ([B] 3.7.3).
        /// </summary>
        [Test]
        public void ScrollChangedInTheLine_WidensOrCutsOneColumn()
        {
            const int Line = 100;
            const int LastBefore = 10;
            const int FirstAfter = 20;
            Vic2Bench bench = new Vic2Bench();
            PlainColumns(bench);
            string wrong = string.Empty;
            for (int before = 0; before < 8; before++)
            {
                for (int after = 0; after < 8; after++)
                {
                    bench.Write(Vic2Bench.ControlX, 0x08 | before);
                    bench.Settle();
                    bench.RunTo(Line, 31);
                    bench.Write(Vic2Bench.ControlX, 0x08 | after);
                    Vic2Picture picture = bench.Finish();
                    string at = "XSCROLL " + before + " to " + after + ": ";
                    int background = 0;
                    int start = WindowLeft + before;
                    int shorter = 0;
                    for (int column = 0; column < 39; column++)
                    {
                        int x = start;
                        while (picture.At(x, Line) == 0)
                        {
                            x++;
                            background++;
                        }
                        int width = 0;
                        while (picture.At(x + width, Line) == 1 + (column % 15) && width < 9)
                        {
                            width++;
                        }
                        shorter += 8 - width;
                        start = x + width;
                        if ((column <= LastBefore && x != WindowLeft + before + (8 * column))
                            || (column >= FirstAfter && x != WindowLeft + after + (8 * column)))
                        {
                            wrong += at + "column " + column + " at " + x + "; ";
                        }
                    }
                    wrong += background == Math.Max(0, after - before) ? string.Empty : at + background + " background dots; ";
                    wrong += shorter == Math.Max(0, before - after) ? string.Empty : at + shorter + " dots cut; ";
                    wrong += wrong.Length > 1000 ? "..." : string.Empty;
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// A change of the character base in a line is seen from the next graphics read on, a change of the video matrix
        /// only in the next bad line ([B] 3.14.3); here as dots, with both changed in the third line of a row.
        /// </summary>
        [Test]
        public void MemoryPointersChangedInTheLine_AreSeenAsDots()
        {
            const int Line = 101;       // the third line of the row that begins in line 99
            const int Clock = 30;
            Vic2Bench bench = new Vic2Bench();
            PlainColumns(bench);
            for (int i = 0; i < 1000; i++)
            {
                bench.Memory[0x0C00 + i] = 0x0E01;       // the other matrix: colour 14
            }
            for (int i = 0; i < 8; i++)
            {
                bench.Memory[0x3008 + i] = 0;            // the other characters: empty
            }
            bench.Settle();
            bench.RunTo(Line, Clock);
            bench.Write(Vic2Bench.Pointers, 0x3C);
            bench.RunTo(Line + 1, 2);
            bench.Write(Vic2Bench.Pointers, 0x38);
            Vic2Picture picture = bench.Finish();
            string wrong = string.Empty;
            for (int column = 0; column < 40; column++)
            {
                int x = WindowLeft + (8 * column);
                int colour = 1 + (column % 15);
                bool old = column + 16 <= Clock;
                wrong += picture.Differs(Line, x, x + 8, old ? colour : 0);
                wrong += picture.Differs(Line + 1, x, x + 8, colour);
                wrong += picture.Differs(Line + 6, x, x + 8, 14);
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// Text of solid blocks: column c in colour 1 + c mod 15 on black.
        /// </summary>
        /// <param name="bench">
        /// The chip.
        /// </param>
        internal static void PlainColumns(Vic2Bench bench)
        {
            for (int row = 0; row < 25; row++)
            {
                for (int column = 0; column < 40; column++)
                {
                    bench.Memory[0x400 + (40 * row) + column] = (ushort)(((1 + (column % 15)) << 8) | 1);
                }
            }
            for (int i = 0; i < 8; i++)
            {
                bench.Memory[0x2008 + i] = 0xFF;
            }
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Write(Vic2Bench.ControlY, 0x1B);
            bench.Write(Vic2Bench.BorderColour, 0);
        }

        private static int Expected(
            Vic2Bench bench,
            Vic2Documented documented,
            int mode,
            int scrollX,
            int line,
            int x,
            ReadOnlySpan<byte> background,
            out bool foreground)
        {
            int dot = x - WindowLeft - scrollX;
            if (dot < 0)
            {
                foreground = false;
                return mode >= 5 ? 0 : background[0];
            }
            int pointer = 0;
            int address = documented.Ecm ? 0x39FF : 0x3FFF;
            if (documented.IsDisplay(line))
            {
                int vc = documented.RowStart(line) + (dot >> 3);
                pointer = bench.Memory[documented.Matrix + vc];
                address = documented.GraphicsAddress(pointer, vc, documented.RowLine(line));
            }
            return Vic2Documented.GraphicsDot(mode, pointer, bench.Memory[address], dot & 7, background, out foreground);
        }

        // Puts eight sprites of one dot at new places in each line of the window and compares $D01F. The writes are one
        // in a clock, before the window; the register is read behind it.
        private static string ForegroundDiffers(Vic2Bench bench, int seed, ForegroundAt expected)
        {
            const int DataPointer = 0x0E;
            Vic2Numbers numbers = new Vic2Numbers(60 + seed);
            Span<int> places = stackalloc int[8];
            int matrix = (bench.Peek(Vic2Bench.Pointers) & 0xF0) << 6;
            for (int row = 0; row < SpriteLines; row++)
            {
                bench.Memory[(DataPointer << 6) + (3 * row)] = 0x80;
                bench.Memory[(DataPointer << 6) + (3 * row) + 1] = 0;
                bench.Memory[(DataPointer << 6) + (3 * row) + 2] = 0;
            }
            for (int sprite = 0; sprite < 8; sprite++)
            {
                bench.Memory[matrix + 0x3F8 + sprite] = DataPointer;
            }
            bench.Write(Vic2Bench.SpriteOn, 0xFF);
            string wrong = string.Empty;
            StartSprites(bench, WindowTop);
            for (int line = WindowTop + 1; line < WindowEnd; line++)
            {
                bench.RunTo(line - 1, 60);
                bench.Read(Vic2Bench.SpriteHitGraphics);
                bench.RunTo(line, 1);

                // Bit 8 first off and last on, or a sprite could start at a place between the old and the new.
                int high = 0;
                bench.Write(Vic2Bench.SpriteXHigh, 0);
                bench.Tick();
                for (int sprite = 0; sprite < 8; sprite++)
                {
                    places[sprite] = WindowLeft + numbers.Next(WindowRight - WindowLeft);
                    high |= (places[sprite] >> 8) << sprite;
                    bench.Write(2 * sprite, places[sprite] & 0xFF);
                    bench.Tick();
                }
                bench.Write(Vic2Bench.SpriteXHigh, high);
                if ((line - WindowTop) % SpriteLines == 0)
                {
                    StartSprites(bench, line);
                }
                bench.RunTo(line, 59);
                int found = bench.Peek(Vic2Bench.SpriteHitGraphics);
                for (int sprite = 0; sprite < 8; sprite++)
                {
                    bool foreground = expected(line, places[sprite]);
                    if ((((found >> sprite) & 1) != 0) != foreground && wrong.Length < 500)
                    {
                        wrong += "line " + line + " X " + places[sprite] + (foreground ? " foreground" : " background") + " expected; ";
                    }
                }
            }
            return wrong;
        }

        // Gives all sprites this line as Y: they are shown in the 21 lines after it.
        private static void StartSprites(Vic2Bench bench, int line)
        {
            bench.RunTo(line, 20);
            for (int sprite = 0; sprite < 8; sprite++)
            {
                bench.Write((2 * sprite) + 1, line);
                bench.Tick();
            }
        }
    }
}
