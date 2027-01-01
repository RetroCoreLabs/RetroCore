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
    /// The bad line condition, coming and going in every clock of a line, and what it does to the counters of
    /// rows and columns: [B] 3.5, 3.7.1, 3.7.2 and 3.14.3 to 3.14.6 (see <see cref="Vic2Bench"/>). The clock
    /// numbers of these rules are given for the chip with 63 clocks.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Vic2BadLineTests
    {
        private const int Matrix = 0x0400;
        private const int Characters = 0x2000;
        private const int LastPointerClock = 54;

        /// <summary>
        /// Lines $30 to $F7 can be bad lines and no others, tried by giving every line of the frame the YSCROLL
        /// that fits it ([B] 3.5).
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        [Test]
        public void OnlyLines30ToF7_CanBeBadLines([Values] bool longLine)
        {
            Vic2Bench bench = new Vic2Bench(longLine);
            bench.Write(Vic2Bench.ControlY, 0x18);
            bench.Settle();
            string wrong = string.Empty;
            for (int line = 1; line < bench.Lines; line++)
            {
                bench.RunTo(line, 5);
                bench.Write(Vic2Bench.ControlY, 0x18 | (line & 7));
                bench.RunTo(line, 60);
                bool expected = line >= 0x30 && line <= 0xF7;
                wrong += bench.BaLow(line, 12) == expected && bench.BaLow(line, 54) == expected ? string.Empty : line + "; ";
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// DEN set for a single clock of line $30 is enough for the bad lines of the whole frame; set in the lines
        /// around it only, there are none ([B] 3.5). The last clock of the line is in the fixture of present
        /// behaviour.
        /// </summary>
        /// <param name="line">
        /// The line of the single clock.
        /// </param>
        /// <param name="from">
        /// The first clock tried.
        /// </param>
        /// <param name="to">
        /// The last clock tried.
        /// </param>
        /// <param name="badLines">
        /// Whether bad lines are expected.
        /// </param>
        [TestCase(0x30, 2, 62, true)]
        [TestCase(0x2F, 2, 63, false)]
        [TestCase(0x31, 3, 63, false)]
        public void Den_InOneClock_DecidesTheFrame(int line, int from, int to, bool badLines)
        {
            Vic2Bench bench = new Vic2Bench();
            bench.Write(Vic2Bench.ControlY, 0x0B);
            bench.Settle();
            string wrong = string.Empty;
            for (int clock = from; clock <= to; clock++)
            {
                bench.NextFrame();
                bench.RunTo(line, clock - 1);
                bench.Write(Vic2Bench.ControlY, 0x1B);
                bench.Tick();
                bench.Write(Vic2Bench.ControlY, 0x0B);
                bench.RunTo(0xF8, 1);
                int found = 0;
                for (int i = 0x33; i <= 0xF7; i++)
                {
                    found += bench.BaLow(i, 30) ? 1 : 0;
                }
                wrong += found == (badLines ? 25 : 0) ? string.Empty : "clock " + clock + ": " + found + " bad lines; ";
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// An idle line becomes a bad line in clock 1 to 54, by YSCROLL or by DEN in line $30: BA, the clocks and
        /// addresses of the pointer reads, the three columns that read $FF, RC, and the place in the video matrix
        /// where the next row begins ([B] 3.7.2, 3.14.3, 3.14.5, 3.14.6).
        /// </summary>
        /// <param name="byDen">
        /// DEN and not YSCROLL.
        /// </param>
        [Test]
        public void ConditionComes_InAnyClockOfAnIdleLine([Values] bool byDen)
        {
            Assert.That(ConditionComes(new Vic2Bench(), byDen), Is.Empty);
        }

        /// <summary>
        /// The colour of a column read before the chip has the bus is the low four bits of the byte on the processor's
        /// bus, for all 16 values ([B] 3.14.6; text of the test program flibug).
        /// </summary>
        [Test]
        public void ColumnsReadWithoutTheBus_TakeTheirColourFromTheProcessorsByte()
        {
            Vic2Bench bench = new Vic2Bench();
            for (int row = 0; row < 8; row++)
            {
                bench.Memory[Characters + (0xFF * 8) + row] = 0xFF;
            }
            bench.Write(Vic2Bench.Background, 6);
            string wrong = string.Empty;
            for (int value = 0; value < 16; value++)
            {
                bench.ProcessorByte = (byte)(0xA0 | value);
                bench.Write(Vic2Bench.ControlX, 0x08);
                bench.Write(Vic2Bench.Pointers, 0x18);
                bench.Write(Vic2Bench.ControlY, 0x1F);      // the first row begins in line $37
                bench.Settle();
                bench.RunTo(0x35, 24);
                bench.Write(Vic2Bench.ControlY, 0x1D);      // now in line $35, from clock 25 on
                Vic2Picture picture = bench.Finish();
                wrong += picture.Differs(0x36, 24, 48, value);
                wrong += picture.Differs(0x36, 48, 64, 6);
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The one graphics read in the clock in which an idle line becomes a bad line goes to $38FF, in every clock;
        /// read off several 6569 and a 6567R8 by the test program vsp-tester (its text).
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        [Test]
        public void ReadInTheClockOfTheChange_GoesTo38FF([Values] bool longLine)
        {
            Assert.That(ReadsInTheClockOfTheChange(new Vic2Bench(longLine), 0x38FF), Is.Empty);
        }

        /// <summary>
        /// The same on most 8565: $3807 (the same text).
        /// </summary>
        [Test]
        public void LaterChip_ReadInTheClockOfTheChange_GoesTo3807()
        {
            Assert.That(ReadsInTheClockOfTheChange(new Vic2Bench(false, true), 0x3807), Is.Empty);
        }

        /// <summary>
        /// The condition goes before clock 14 of a line that was a bad line: no pointers are read, RC is not cleared
        /// and stays 7, and the next row begins after a single line ("line crunch", [B] 3.14.4).
        /// </summary>
        [Test]
        public void ConditionGoes_BeforeClock14_SkipsTheRow()
        {
            Assert.That(ConditionGoesEarly(new Vic2Bench()), Is.Empty);
        }

        /// <summary>
        /// The condition goes in clocks 16 to 54: once begun, the pointer reads and BA go on to clock 54
        /// ([B] 3.7.2 rule 3: "once started, one c-access is done in the second phase of every clock cycle in the
        /// range 15-54").
        /// </summary>
        [Test]
        public void ConditionGoes_AfterTheReadsHaveBegun_ReadsGoOnToClock54()
        {
            const int Line = 0x3B;
            Vic2Bench bench = new Vic2Bench();
            bench.Write(Vic2Bench.Pointers, 0x18);
            string wrong = string.Empty;
            for (int goes = 16; goes <= 54; goes++)
            {
                bench.Write(Vic2Bench.ControlY, 0x1B);
                bench.Settle();
                bench.RunTo(Line, goes - 1);
                bench.Write(Vic2Bench.ControlY, 0x1F);
                bench.RunTo(Line + 1, 1);
                int reads = 0;
                for (int clock = 15; clock <= 54; clock++)
                {
                    reads += bench.SecondRead(Line, clock) == Matrix + 40 + clock - 15 && bench.BaLow(Line, clock) ? 1 : 0;
                }
                wrong += reads == 40 ? string.Empty : "condition up to clock " + (goes - 1) + ": " + reads + " reads; ";
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The condition comes in clocks 54 to 58 of the last line of a row: the row is shown once more with the same
        /// pointers, RC running over from 7 to 0, and the row after it is the one after the next ([B] 3.7.2 rule 5,
        /// 3.14.5). From clock 54 on one pointer is read, without the bus.
        /// </summary>
        [Test]
        public void ConditionComes_AtTheEndOfARow_ShowsTheRowAgain()
        {
            const int LastLineOfRow = 0x3A;
            Vic2Bench bench = new Vic2Bench();
            new Vic2Numbers(32).Fill(bench.Memory);
            bench.Write(Vic2Bench.Pointers, 0x18);
            string wrong = string.Empty;
            for (int comes = 54; comes <= 58; comes++)
            {
                bench.Write(Vic2Bench.ControlY, 0x1B);
                bench.Settle();
                bench.RunTo(LastLineOfRow, comes - 1);
                bench.Write(Vic2Bench.ControlY, 0x1A);
                bench.RunTo(LastLineOfRow + 2, 20);
                bench.Write(Vic2Bench.ControlY, 0x1B);
                bench.RunTo(LastLineOfRow + 10, 1);
                string at = "condition from clock " + comes + ", ";
                for (int row = 0; row < 8; row++)
                {
                    for (int column = 0; column < 40; column++)
                    {
                        int code = comes == 54 && column == 39 ? 0xFF : bench.Memory[Matrix + column] & 0xFF;
                        int found = bench.FirstRead(LastLineOfRow + 1 + row, 16 + column);
                        wrong += found == Characters + (code * 8) + row ? string.Empty
                            : at + "line " + row + " column " + column + ": " + found.ToString("X4") + "; ";
                    }
                }
                int next = bench.SecondRead(LastLineOfRow + 9, 15);
                wrong += next == Matrix + 80 ? string.Empty : at + "next row begins at " + next.ToString("X4") + "; ";
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The condition comes in an idle line behind the graphics: display state at once ([B] 3.7.1). In clocks 56
        /// to 58 RC runs over to 0, so the next line begins a row; later RC stays 7, so the next line is the last of
        /// a row and VC has gone up by 40 after it ([B] 3.7.2 rules 4, 5).
        /// </summary>
        [Test]
        public void ConditionComes_BehindTheGraphicsOfAnIdleLine_ShowsTheNextLine()
        {
            const int Line = 0x30;
            Vic2Bench bench = new Vic2Bench();
            new Vic2Numbers(33).Fill(bench.Memory);
            bench.Write(Vic2Bench.Pointers, 0x18);
            string wrong = string.Empty;
            for (int comes = 56; comes <= 63; comes++)
            {
                bench.Write(Vic2Bench.ControlY, 0x1B);
                bench.Settle();
                bench.RunTo(Line, comes - 1);
                bench.Write(Vic2Bench.ControlY, 0x18);
                bench.RunTo(Line + 1, 60);
                bench.Write(Vic2Bench.ControlY, 0x1B);
                bench.RunTo(Line + 4, 1);
                string at = "condition from clock " + comes + ", ";
                int rowLine = comes <= 58 ? 0 : 7;
                for (int column = 0; column < 40; column++)
                {
                    int code = bench.Memory[Matrix + 960 + column] & 0xFF;      // from the last row of the frame before
                    int found = bench.FirstRead(Line + 1, 16 + column);
                    wrong += found == Characters + (code * 8) + rowLine ? string.Empty
                        : at + "column " + column + ": " + found.ToString("X4") + "; ";
                }
                int next = bench.SecondRead(Line + 3, 15);
                wrong += next == Matrix + (comes <= 58 ? 0 : 40) ? string.Empty : at + "next row begins at " + next.ToString("X4") + "; ";
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The condition made in clock 15 of every line ("FLI"): each line reads new pointers from its own video
        /// matrix, RC goes on counting, and the first three columns of every line read $FF ([B] 3.14.3).
        /// </summary>
        [Test]
        public void ConditionInEveryLine_ReadsNewPointersInEveryLine()
        {
            const int FirstLine = 0x33;
            Vic2Bench bench = new Vic2Bench();
            new Vic2Numbers(34).Fill(bench.Memory);
            bench.Write(Vic2Bench.Pointers, 0x08);
            bench.Write(Vic2Bench.ControlY, 0x1B);
            bench.Settle();
            bench.RunTo(FirstLine, 60);
            string wrong = string.Empty;
            for (int since = 1; since < 190; since++)
            {
                int line = FirstLine + since;
                int matrix = (since & 7) * 0x400;
                bench.RunTo(line, 13);
                bench.Write(Vic2Bench.Pointers, ((since & 7) << 4) | 0x08);
                bench.Tick();
                bench.Write(Vic2Bench.ControlY, 0x18 | (line & 7));
                bench.RunTo(line, 60);
                int row = (since >> 3) * 40;
                for (int column = 0; column < 40; column++)
                {
                    int read = bench.SecondRead(line, 15 + column);
                    bool right = read == matrix + row + column || (column < 3 && read == Vic2Bench.NoRead);
                    int code = column < 3 ? 0xFF : bench.Memory[matrix + row + column] & 0xFF;
                    right &= bench.FirstRead(line, 16 + column) == Characters + (code * 8) + (since & 7);
                    wrong += right || wrong.Length > 500 ? string.Empty : "line " + line + " column " + column + "; ";
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// VC has ten bits ([B] 3.7.2): three rows skipped at the top bring it past 1023 at the bottom, where it goes
        /// on at 0, also in the address of a bitmap ([B] 3.7.3.3).
        /// </summary>
        /// <param name="bitmap">
        /// BMM.
        /// </param>
        [Test]
        public void Vc_RunsOverFrom1023To0([Values] bool bitmap)
        {
            Vic2Bench bench = new Vic2Bench();
            int mode = bitmap ? 0x38 : 0x18;
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Write(Vic2Bench.ControlY, mode | 3);
            bench.Settle();
            for (int line = 0x33; line < 0x36; line++)
            {
                bench.RunTo(line, 5);
                bench.Write(Vic2Bench.ControlY, mode | ((line + 1) & 7));
            }
            bench.RunTo(0xF8, 1);
            string wrong = string.Empty;
            for (int row = 0; row < 25; row++)
            {
                for (int column = 0; column < 40; column++)
                {
                    int vc = (120 + (40 * row) + column) & 0x3FF;
                    int line = 0x36 + (8 * row);
                    bool right = bench.SecondRead(line, 15 + column) == Matrix + vc;
                    right &= !bitmap || row == 24 || bench.FirstRead(line + 1, 16 + column) == Characters + (vc * 8) + 1;
                    wrong += right || wrong.Length > 500 ? string.Empty : "row " + row + " column " + column + "; ";
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The counters go on in lines that show only border: with the vertical border closed over the whole picture
        /// the reads are the same ([B] 3.7.2, 3.9).
        /// </summary>
        [Test]
        public void ClosedBorder_DoesNotStopTheReads()
        {
            Vic2Bench bench = new Vic2Bench();
            new Vic2Numbers(35).Fill(bench.Memory);
            Vic2Documented documented = new Vic2Documented(false);
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Write(Vic2Bench.ControlY, 0x13);
            bench.Settle();
            bench.RunTo(53, 10);
            bench.Write(Vic2Bench.ControlY, 0x1B);      // from 24 rows to 25 after line 51: never opened
            bench.RunTo(0xFA, 1);
            string wrong = string.Empty;
            for (int line = 0x33; line < 0xF9; line++)
            {
                wrong += documented.ReadsDiffer(bench, line);
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The check of the test above, for a chip with any length of line.
        /// </summary>
        /// <param name="bench">
        /// The chip.
        /// </param>
        /// <param name="byDen">
        /// DEN and not YSCROLL.
        /// </param>
        /// <returns>
        /// An empty text, or what differs.
        /// </returns>
        internal static string ConditionComes(Vic2Bench bench, bool byDen)
        {
            const int Line = 0x30;
            new Vic2Numbers(30).Fill(bench.Memory);
            bench.Write(Vic2Bench.Pointers, 0x18);
            string wrong = string.Empty;
            for (int comes = 1; comes <= LastPointerClock && wrong.Length < 500; comes++)
            {
                bench.Write(Vic2Bench.ControlY, 0x1B);
                bench.Settle();
                bench.RunTo(0x2F, 20);
                bench.Write(Vic2Bench.ControlY, byDen ? 0x08 : 0x1B);
                if (comes == 1)
                {
                    bench.RunTo(Line - 1, bench.ClocksPerLine);
                }
                else
                {
                    bench.RunTo(Line, comes - 1);
                }
                bench.Write(Vic2Bench.ControlY, 0x18);
                bench.RunTo(Line + 9, 1);

                string at = "condition from clock " + comes + ", ";
                int firstLow = Math.Max(comes, 12);
                int firstRead = Math.Max(comes, 15);
                int hasBus = firstLow + 3;
                int rowLine = comes <= 14 ? 0 : 7;      // RC is cleared in clock 14 only
                for (int clock = 1; clock <= bench.ClocksPerLine; clock++)
                {
                    bool low = clock >= firstLow && clock <= LastPointerClock;
                    wrong += bench.BaLow(Line, clock) == low ? string.Empty : at + "BA in clock " + clock + "; ";
                }
                for (int clock = 15; clock <= LastPointerClock; clock++)
                {
                    int found = bench.SecondRead(Line, clock);
                    int address = Matrix + clock - firstRead;
                    bool right = clock < firstRead ? found == Vic2Bench.NoRead
                        : clock < hasBus ? found == Vic2Bench.NoRead || found == address
                        : found == address;
                    wrong += right ? string.Empty : at + "pointer read in clock " + clock + ": " + found.ToString("X4") + "; ";
                }
                for (int clock = 16; clock <= 55; clock++)
                {
                    if (clock == comes)
                    {
                        continue;       // that one read has its own test
                    }
                    int expected = 0x3FFF;
                    if (clock > comes)
                    {
                        int column = clock - 1 - firstRead;
                        int code = firstRead + column < hasBus ? 0xFF : bench.Memory[Matrix + column] & 0xFF;
                        expected = Characters + (code * 8) + rowLine;
                    }
                    int found = bench.FirstRead(Line, clock);
                    wrong += found == expected ? string.Empty : at + "graphics read in clock " + clock + ": " + found.ToString("X4") + "; ";
                }
                // VC has gone up by the columns shown; with RC 7 that is where the next row begins, otherwise 40.
                int next = comes <= 15 ? 40 : 55 - comes;
                int nextRow = bench.SecondRead(Line + 8, 15);
                wrong += nextRow == Matrix + next ? string.Empty : at + "next row begins at " + nextRow.ToString("X4") + "; ";
                wrong += LinesAfterDelayDiffer(bench, Line, comes, at);
            }
            return wrong;
        }

        /// <summary>
        /// The check of the test above, for a chip with any length of line.
        /// </summary>
        /// <param name="bench">
        /// The chip.
        /// </param>
        /// <returns>
        /// An empty text, or what differs.
        /// </returns>
        internal static string ConditionGoesEarly(Vic2Bench bench)
        {
            const int Line = 0x3B;
            new Vic2Numbers(31).Fill(bench.Memory);
            bench.Write(Vic2Bench.Pointers, 0x18);
            string wrong = string.Empty;
            for (int goes = 2; goes <= 14; goes++)
            {
                bench.Write(Vic2Bench.ControlY, 0x1B);
                bench.Settle();
                bench.RunTo(Line, goes - 1);
                bench.Write(Vic2Bench.ControlY, 0x1C);
                bench.RunTo(Line + 2, 1);
                string at = "condition up to clock " + (goes - 1) + ", ";
                for (int clock = 15; clock <= 54; clock++)
                {
                    int column = clock - 15;
                    wrong += bench.SecondRead(Line, clock) == Vic2Bench.NoRead ? string.Empty : at + "pointer read in " + clock + "; ";
                    int code = bench.Memory[Matrix + column] & 0xFF;     // still those of the first row
                    int found = bench.FirstRead(Line, clock + 1);
                    wrong += found == Characters + (code * 8) + 7 ? string.Empty : at + "column " + column + ": " + found.ToString("X4") + "; ";
                    found = bench.SecondRead(Line + 1, clock);
                    wrong += found == Matrix + 80 + column ? string.Empty : at + "next line, pointer " + column + ": " + found.ToString("X4") + "; ";
                    wrong += goes <= 12 && bench.BaLow(Line, clock) ? at + "BA low in " + clock + "; " : string.Empty;
                }
            }
            return wrong;
        }

        // The seven lines after a late start show the row from its first line on, with the pointers read. The last 16
        // columns are left out: there two columns of the store can mix, with a result that differs from chip to chip.
        private static string LinesAfterDelayDiffer(Vic2Bench bench, int line, int comes, string at)
        {
            string wrong = string.Empty;
            int firstRead = Math.Max(comes, 15);
            int hasBus = Math.Max(comes, 12) + 3;
            for (int after = 1; after <= 7 && comes <= 38; after++)
            {
                int rowLine = comes <= 14 ? after : after - 1;
                for (int column = 0; column <= LastPointerClock - firstRead; column++)
                {
                    int code = firstRead + column < hasBus ? 0xFF : bench.Memory[Matrix + column] & 0xFF;
                    int found = bench.FirstRead(line + after, 16 + column);
                    wrong += found == Characters + (code * 8) + rowLine ? string.Empty
                        : at + "line " + after + " after it, column " + column + ": " + found.ToString("X4") + "; ";
                }
            }
            return wrong;
        }

        private static string ReadsInTheClockOfTheChange(Vic2Bench bench, int expected)
        {
            string wrong = string.Empty;
            for (int comes = 16; comes <= 54; comes++)
            {
                bench.Write(Vic2Bench.ControlY, 0x1B);
                bench.Settle();
                bench.RunTo(0x30, comes - 1);
                bench.Write(Vic2Bench.ControlY, 0x18);
                bench.Tick();
                int found = bench.FirstRead(0x30, comes);
                wrong += found == expected ? string.Empty : "clock " + comes + ": " + found.ToString("X4") + "; ";
            }
            return wrong;
        }
    }
}
