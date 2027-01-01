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
    /// The two border flip-flops and the programs that open or close the border: [B] 3.9 and 3.14.1 (see
    /// <see cref="Vic2Bench"/>), and the texts of the "border" group of the public C64 test program collection.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Vic2BorderTests
    {
        private const int Border = 2;
        private const int Inside = 5;
        private const int Wide = 0x08;          // CSEL in $D016
        private const int Rows25 = 0x1B;        // DEN, RSEL, YSCROLL 3 in $D011
        private const int Rows24 = 0x13;

        private static Vic2Bench NewBench(bool longLine = false)
        {
            Vic2Bench bench = new Vic2Bench(longLine);
            bench.Write(Vic2Bench.BorderColour, Border);
            bench.Write(Vic2Bench.Background, Inside);
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Write(Vic2Bench.ControlY, Rows25);
            bench.Write(Vic2Bench.ControlX, Wide);
            return bench;
        }

        /// <summary>
        /// Every dot of the picture with the four settings of RSEL and CSEL: the window is X 24 to 343 or 31 to 334,
        /// lines 51 to 250 or 55 to 246 ([B] 3.9). In all 16 border colours.
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        /// <param name="wide">
        /// CSEL.
        /// </param>
        /// <param name="high">
        /// RSEL.
        /// </param>
        [Test]
        public void EveryDot_IsBorderOrWindow([Values] bool longLine, [Values] bool wide, [Values] bool high)
        {
            Vic2Bench bench = NewBench(longLine);
            bench.Write(Vic2Bench.ControlY, high ? Rows25 : Rows24);
            bench.Write(Vic2Bench.ControlX, wide ? Wide : 0);
            int left = wide ? 24 : 31;
            int right = wide ? 344 : 335;
            int top = high ? 51 : 55;
            int bottom = high ? 251 : 247;
            string wrong = string.Empty;
            for (int colour = 0; colour < 16; colour++)
            {
                int inside = 15 - colour;
                bench.Write(Vic2Bench.BorderColour, colour);
                bench.Write(Vic2Bench.Background, inside);
                Vic2Picture picture = bench.Draw();
                for (int line = bench.FirstPictureLine; line < bench.EndPictureLine; line++)
                {
                    bool open = line >= top && line < bottom;
                    wrong += picture.Differs(line, picture.Left, left, colour);
                    wrong += picture.Differs(line, left, right, open ? inside : colour);
                    wrong += picture.Differs(line, right, picture.Right, colour);
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// Without DEN in the top line the border covers the whole picture ([B] 3.9 rules 3 and 5, 3.10).
        /// </summary>
        /// <param name="longLine">
        /// 65 clocks and not 63.
        /// </param>
        [Test]
        public void PictureOff_IsAllBorder([Values] bool longLine)
        {
            Vic2Bench bench = NewBench(longLine);
            bench.Write(Vic2Bench.ControlY, Rows25 & ~0x10);
            Vic2Picture picture = bench.Draw();
            string wrong = string.Empty;
            for (int line = bench.FirstPictureLine; line < bench.EndPictureLine; line++)
            {
                wrong += picture.Differs(line, picture.Left, picture.Right, Border);
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// CSEL goes from 1 to 0 in each clock of a line. Only the write in clock 56 meets neither right comparison:
        /// the border stays open to the right comparison of the next line ([B] 3.14.1, 3.9; text of the "border"
        /// programs). Written up to clock 15 the window begins at 31, up to clock 54 it ends at 335.
        /// </summary>
        /// <remarks>
        /// [B] 3.14.1 opens the border with a write in clock 56, the clock of the comparison itself, so a write
        /// counts for the comparisons of its own clock. The values for clocks 16 and 55 follow from that.
        /// </remarks>
        [Test]
        public void WindowMadeNarrow_InAnyClock()
        {
            Vic2Bench bench = NewBench();
            Vic2Picture picture = SwitchInEveryClock(bench, Wide, 0);
            string wrong = string.Empty;
            for (int clock = 1; clock <= 63; clock++)
            {
                int line = LineOfClock(clock);
                int left = clock <= 16 ? 31 : 24;
                int right = clock <= 55 ? 335 : clock == 56 ? picture.Right : 344;
                string at = SpanDiffers(picture, line, left, right);
                wrong += at.Length > 0 ? "clock " + clock + ": " + at : string.Empty;
                at = SpanDiffers(picture, line + 1, clock == 56 ? picture.Left : 24, 344);
                wrong += at.Length > 0 ? "after clock " + clock + ": " + at : string.Empty;
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// CSEL goes from 0 to 1 in each clock of a line. Only the write in clock 17 meets neither left comparison: the
        /// whole line stays border ([B] 3.14.1). For clocks 16 and 55 see the test above.
        /// </summary>
        [Test]
        public void WindowMadeWide_InAnyClock()
        {
            Vic2Bench bench = NewBench();
            Vic2Picture picture = SwitchInEveryClock(bench, 0, Wide);
            string wrong = string.Empty;
            for (int clock = 1; clock <= 63; clock++)
            {
                int line = LineOfClock(clock);
                int left = clock <= 16 ? 24 : clock == 17 ? picture.Right : 31;
                int right = clock == 17 ? picture.Right : clock <= 55 ? 344 : 335;
                string at = SpanDiffers(picture, line, left, right);
                wrong += at.Length > 0 ? "clock " + clock + ": " + at : string.Empty;
                at = SpanDiffers(picture, line + 1, 31, 335);
                wrong += at.Length > 0 ? "after clock " + clock + ": " + at : string.Empty;
            }
            Assert.That(wrong, Is.Empty);
        }

        private static int LineOfClock(int clock)
        {
            return 60 + (2 * clock);
        }

        // Writes the second value in clock c of a line of its own, and the first again at the start of the line after.
        private static Vic2Picture SwitchInEveryClock(Vic2Bench bench, int first, int second)
        {
            bench.Write(Vic2Bench.ControlX, first);
            bench.Settle();
            for (int clock = 1; clock <= 63; clock++)
            {
                bench.RunTo(LineOfClock(clock), clock);
                bench.Write(Vic2Bench.ControlX, second);
                bench.RunTo(LineOfClock(clock) + 1, 3);
                bench.Write(Vic2Bench.ControlX, first);
            }
            return bench.Finish();
        }

        private static string SpanDiffers(Vic2Picture picture, int line, int left, int right)
        {
            return picture.Differs(line, picture.Left, left, Border) + picture.Differs(line, left, right, Inside)
                + picture.Differs(line, right, picture.Right, Border);
        }

        /// <summary>
        /// With the right border open the dots behind column 39 are "0" dots: background, after the last XSCROLL
        /// dots of the column ([B] 3.7.3: after the last bit zeros follow).
        /// </summary>
        [Test]
        public void OpenRightBorder_ShowsBackgroundBehindTheLastColumn()
        {
            Vic2Bench bench = NewBench();
            Array.Fill(bench.Memory, (ushort)0x7FF);
            string wrong = string.Empty;
            for (int scroll = 0; scroll < 8; scroll++)
            {
                bench.Write(Vic2Bench.ControlX, Wide | scroll);
                bench.Settle();
                bench.RunTo(120, 56);
                bench.Write(Vic2Bench.ControlX, scroll);
                bench.RunTo(121, 3);
                bench.Write(Vic2Bench.ControlX, Wide | scroll);
                Vic2Picture picture = bench.Finish();
                wrong += picture.Differs(120, 336, 344 + scroll, 7);
                wrong += picture.Differs(120, 344 + scroll, picture.Right, Inside);
                wrong += picture.Differs(121, picture.Left, 24 + scroll, Inside);
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// RSEL goes from 1 to 0 in any clock of lines 248 to 250: neither bottom line is met and the border stays open
        /// below, and above in the next frame ([B] 3.14.1).
        /// </summary>
        [Test]
        public void RowsMadeFewer_InLines248To250_OpensTheBottom()
        {
            Vic2Bench bench = NewBench();
            bench.Settle();
            string wrong = string.Empty;
            for (int i = 0; i < 3 * 63 && wrong.Length < 1000; i++)
            {
                int line = 248 + (i / 63);
                int clock = 1 + (i % 63);
                bench.RunTo(line, clock);
                bench.Write(Vic2Bench.ControlY, Rows24);
                bench.RunTo(260, 1);
                bench.Write(Vic2Bench.ControlY, Rows25);
                Vic2Picture picture = bench.Finish();
                string at = string.Empty;
                for (int row = 251; row < bench.EndPictureLine; row++)
                {
                    at += SpanDiffers(picture, row, 24, 344);
                }
                for (int row = bench.FirstPictureLine; i > 0 && row < 51; row++)
                {
                    at += SpanDiffers(picture, row, 24, 344);
                }
                wrong += at.Length > 0 ? "line " + line + " clock " + clock + ": " + at : string.Empty;
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// RSEL goes from 0 to 1 in any clock of lines 52 to 54: neither top line is met and the border stays closed for the
        /// whole frame ([B] 3.14.1).
        /// </summary>
        [Test]
        public void RowsMadeMore_InLines52To54_KeepsTheBorderClosed()
        {
            Vic2Bench bench = NewBench();
            bench.Write(Vic2Bench.ControlY, Rows24);
            bench.Settle();
            string wrong = string.Empty;
            for (int i = 0; i < 3 * 63 && wrong.Length < 1000; i++)
            {
                int line = 52 + (i / 63);
                int clock = 1 + (i % 63);
                bench.RunTo(line, clock);
                bench.Write(Vic2Bench.ControlY, Rows25);
                bench.RunTo(260, 1);
                bench.Write(Vic2Bench.ControlY, Rows24);
                Vic2Picture picture = bench.Finish();
                string at = string.Empty;
                for (int row = bench.FirstPictureLine; row < bench.EndPictureLine; row++)
                {
                    at += picture.Differs(row, picture.Left, picture.Right, Border);
                }
                wrong += at.Length > 0 ? "line " + line + " clock " + clock + ": " + at : string.Empty;
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// 24 rows for four clocks only, begun in each clock around line 247 of a picture with 25 rows. The text of the
        /// test program vborder2 (group "border") gives the result on real chips: from 20 places in a row the
        /// border closes in line 247 itself, from the next 46 in line 248, from all others at line 251.
        /// </summary>
        [Test]
        public void FourClocksOf24Rows_AroundLine247_CloseTheBorderWhereTheRealChipDoes()
        {
            Vic2Bench bench = NewBench();
            bench.Settle();
            string runs = string.Empty;
            int last = 0;
            int count = 0;
            const int Places = 130;
            for (int place = 0; place < Places; place++)
            {
                int position = 30 + place;
                bench.RunTo(246 + ((position - 1) / 63), 1 + ((position - 1) % 63));
                bench.Write(Vic2Bench.ControlY, Rows24);
                bench.Ticks(4);
                bench.Write(Vic2Bench.ControlY, Rows25);
                Vic2Picture picture = bench.Finish();
                int closed = 240;
                while (closed < 260 && picture.At(100, closed) == Inside)
                {
                    closed++;
                }
                if (closed != last && count > 0)
                {
                    runs += last + (last == 251 ? string.Empty : " x " + count) + ", ";
                    count = 0;
                }
                last = closed;
                count++;
            }
            Assert.That(runs + last, Is.EqualTo("251, 247 x 20, 248 x 46, 251"));
        }

        /// <summary>
        /// DEN goes on in the top line: before the left comparison the line opens at once, after it the next line does, and
        /// from the line after the top line on the border stays closed ([B] 3.9 rules 3, 5, 6).
        /// </summary>
        /// <param name="rows25">
        /// 25 rows and not 24.
        /// </param>
        [Test]
        public void PictureOn_InTheTopLine_OpensThisLineOrTheNext([Values] bool rows25)
        {
            Vic2Bench bench = NewBench();
            int on = rows25 ? Rows25 : Rows24;
            int top = rows25 ? 51 : 55;
            string wrong = string.Empty;
            for (int position = 1; position <= 126; position++)
            {
                int line = top + ((position - 1) / 63);
                int clock = 1 + ((position - 1) % 63);
                if (line == top && (clock is >= 15 and <= 17 || clock >= 62))
                {
                    continue;       // the clocks of the comparisons themselves
                }
                if (line > top && clock < 3)
                {
                    continue;
                }
                bench.Write(Vic2Bench.ControlY, on & ~0x10);
                bench.NextFrame();
                bench.RunTo(line, clock);
                bench.Write(Vic2Bench.ControlY, on);
                Vic2Picture picture = bench.Finish();
                int opens = line > top ? 300 : clock < 15 ? top : top + 1;
                string at = string.Empty;
                for (int row = top - 1; row < top + 4; row++)
                {
                    at += picture.Differs(row, 24, 344, row >= opens ? Inside : Border);
                }
                wrong += at.Length > 0 ? "line " + line + " clock " + clock + ": " + at : string.Empty;
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The right border opened in each line from 251 on shows nothing, for the main flip-flop is no longer
        /// cleared at the left ([B] 3.9 rules 4, 6; text of the program "border-n"). Begun in line 250 the main flip-flop
        /// is still clear and nothing sets it: the lines below then show background, but no graphics.
        /// </summary>
        /// <param name="from">
        /// The first line with the write in clock 56.
        /// </param>
        [TestCase(251)]
        [TestCase(250)]
        public void SideBorderOpened_BelowThePicture(int from)
        {
            Vic2Bench bench = NewBench();
            bench.Memory[0x3FFF] = 0xFF;        // idle lines would be black
            bench.Settle();
            for (int line = from; line < 280; line++)
            {
                bench.RunTo(line, 56);
                bench.Write(Vic2Bench.ControlX, 0);
                bench.RunTo(line + 1, 3);
                bench.Write(Vic2Bench.ControlX, Wide);
            }
            Vic2Picture picture = bench.Finish();
            string wrong = string.Empty;
            for (int line = 252; line < 279; line++)
            {
                wrong += picture.Differs(line, picture.Left, picture.Right, from == 251 ? Border : Inside);
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// While the vertical flip-flop is set the graphics give no foreground, so sprites hit each other but not the
        /// graphics ([B] 3.9). The flip-flop is kept set over a picture full of foreground by RSEL in line 53.
        /// </summary>
        /// <param name="closed">
        /// Whether the border is kept closed.
        /// </param>
        [Test]
        public void ClosedBorder_HasSpriteCollisions_ButNoneWithGraphics([Values] bool closed)
        {
            Vic2Bench bench = NewBench();
            Array.Fill(bench.Memory, (ushort)0x1FF);
            bench.PlaceSprite(3, 150, 140);
            bench.PlaceSprite(6, 150, 140);
            bench.Write(Vic2Bench.SpriteOn, 0x48);
            bench.Write(Vic2Bench.ControlY, closed ? Rows24 : Rows25);
            bench.Settle();
            bench.RunTo(53, 10);
            bench.Write(Vic2Bench.ControlY, Rows25);
            bench.RunTo(130, 1);
            bench.Read(Vic2Bench.SpriteHitGraphics);
            bench.Read(Vic2Bench.SpriteHitSprite);
            bench.RunTo(170, 1);
            Assert.That(bench.Read(Vic2Bench.SpriteHitSprite), Is.EqualTo(0x48));
            Assert.That(bench.Read(Vic2Bench.SpriteHitGraphics), Is.EqualTo(closed ? 0 : 0x48));
        }

        /// <summary>
        /// Under the side border of a narrow window the graphics are still there and sprites hit them ([B] 3.8.2:
        /// collisions also happen where the border covers the dots). X 24 to 30 and 335 to 343.
        /// </summary>
        [Test]
        public void SideBorder_DoesNotHideCollisions()
        {
            Vic2Bench bench = NewBench();
            Array.Fill(bench.Memory, (ushort)0x1FF);
            bench.Memory[0x7F8] = 0x20;
            for (int i = 0; i < 64; i++)
            {
                bench.Memory[0x800 + i] = (ushort)(i % 3 == 0 ? 0x80 : 0);
            }
            bench.Write(Vic2Bench.ControlX, 0);
            bench.Write(Vic2Bench.SpriteOn, 1);
            bench.Settle();
            string wrong = string.Empty;
            for (int x = 10; x < 356; x += x == 40 ? 285 : 1)
            {
                bench.PlaceSprite(0, x, 140);
                bench.NextFrame();
                bench.Read(Vic2Bench.SpriteHitGraphics);
                bench.RunTo(170, 1);
                bool hit = (bench.Read(Vic2Bench.SpriteHitGraphics) & 1) != 0;
                wrong += hit == (x >= 24 && x < 344) ? string.Empty : "X " + x + "; ";
            }
            Assert.That(wrong, Is.Empty);
        }
    }
}
