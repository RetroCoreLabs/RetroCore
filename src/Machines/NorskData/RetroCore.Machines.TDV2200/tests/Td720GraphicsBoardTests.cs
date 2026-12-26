//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// The TD720 graphics board on its own, running its real firmware. The test plays the main
    /// board's side of the link and drives the NMI pin.
    /// </summary>
    /// <remarks>
    /// The NMI period here is a test stimulus, not the hardware's (which is not known): 20000 Z80
    /// cycles, so the start-up count at 0DF3 lands in its first timing set (below 838h).
    /// </remarks>
    [TestFixture]
    public class Td720GraphicsBoardTests
    {
        private const double TestCpuHz = 4_000_000.0;
        private const int NmiPeriodCycles = 20_000;

        [Test]
        public void Boot_LoadsTheDisplayChip_AndAnnouncesItselfWith82h()
        {
            Harness h = new Harness();
            h.Run(3_000_000);
            TestContext.Out.WriteLine("board sent: " + h.SentHex());
            Assert.That(h.Sent.Count, Is.GreaterThan(0), "the board sends something to the main board");
            Assert.That(h.Sent[0], Is.EqualTo(0x82), "first byte, 0EB6: 82h");
            Assert.That(h.Board.DisplayChip.HorizontalDisplayed, Is.EqualTo(0x18), "R1 from the table at 0E55");
            Assert.That(h.Board.DisplayChip.VerticalDisplayed, Is.EqualTo(0x55), "R6");
            Assert.That(h.Board.DisplayChip.ScanlinesPerRow, Is.EqualTo(4), "R9 = 3");
            Assert.That(h.Board.Memory.UnmappedAccesses, Is.EqualTo(0), "nothing addressed in 4000-BFFF");
            Assert.That(h.Board.Ports.UnmappedAccesses, Is.EqualTo(0), "no port outside the five decoded");
        }

        [Test]
        public void IdentifyRequest_IsAnsweredWithTheFirmwareBanner()
        {
            Harness h = new Harness();
            h.Run(3_000_000);
            h.Sent.Clear();
            // As the main board passes host bytes on (U93 26FA, U32 97A9): 1Fh when graphics mode
            // starts, then each byte as 82h followed by the byte AND 7Fh.
            byte[] request = { 0x1B, 0x22, 0x31, 0x37, 0x68 };
            h.Feed(0x1F);
            for (int i = 0; i < request.Length; i++)
            {
                h.Feed(0x82);
                h.Feed(request[i]);
            }
            h.Run(3_000_000);
            TestContext.Out.WriteLine("board sent: " + h.SentHex());
            TestContext.Out.WriteLine("as text: " + h.SentText());
            Assert.That(h.SentText(), Does.Contain("TD720 FW067 V1.4 (C) Copyright Digital Engineering, Inc. 1984"));
        }

        /// <summary>
        /// ESC " 5 g runs the keyboard cross-hair (U61 1BF7), not the light pen's (1EB1): measured
        /// on the firmware. Two code reads (facts file, 2026-12-09) said so against an older note
        /// that called it the light pen; the pen is reached through ESC SUB after ESC " 1 q.
        /// </summary>
        [Test]
        public void Esc5g_RunsTheKeyboardCrossHair_NotThePen()
        {
            Harness h = new Harness();
            h.Run(3_000_000);
            Assert.That(h.ReachedKeyboardCrossHair || h.ReachedPenCrossHair, Is.False, "neither runs at start-up");
            h.Feed(0x1F);
            h.FeedGraphics(new byte[] { 0x1B, 0x22, 0x35, 0x67 });
            h.Run(3_000_000);
            TestContext.Out.WriteLine("keyboard cross-hair " + h.ReachedKeyboardCrossHair + ", pen " + h.ReachedPenCrossHair);
            Assert.That(h.ReachedKeyboardCrossHair, Is.True, "1BF7 runs");
            Assert.That(h.ReachedPenCrossHair, Is.False, "1EB1 does not");
        }

        [Test]
        public void HorizontalVector_SetsDotsOnOneDotLine()
        {
            Harness h = new Harness();
            h.Run(3_000_000);
            // GS (vector mode), then Tektronix addresses (high Y, low Y, high X, low X): a dark move
            // to (0, 400), then a drawn line to (1000, 400).
            byte[] vector = { 0x1D, 0x2C, 0x70, 0x20, 0x40, 0x2C, 0x70, 0x3F, 0x48 };
            h.Feed(0x1F);
            for (int i = 0; i < vector.Length; i++)
            {
                h.Feed(0x82);
                h.Feed(vector[i]);
            }
            h.Run(6_000_000);
            ReadOnlySpan<byte> picture = h.Board.Memory.Picture;
            int lit = 0;
            int firstLine = -1;
            bool oneLine = true;
            for (int bank = 0; bank < Td720Memory.BankCount; bank++)
            {
                for (int offset = 0; offset < Td720Memory.BankSize; offset++)
                {
                    byte b = picture[(bank * Td720Memory.BankSize) + offset];
                    if (b == 0)
                    {
                        continue;
                    }
                    int line = ((offset / 96) * 4) + bank;
                    if (firstLine < 0)
                    {
                        firstLine = line;
                    }
                    else if (line != firstLine)
                    {
                        oneLine = false;
                    }
                    for (int bit = 0; bit < 8; bit++)
                    {
                        lit += (b >> bit) & 1;
                    }
                }
            }
            TestContext.Out.WriteLine("lit dots " + lit + ", dot line " + firstLine);
            // Worked out by hand from the two scales, 1024 Tektronix units to 720 dots across and 780
            // to 336 lines up, with the dot line counted from the top (09E1: 335 minus Y):
            // X 0..1000 covers dots 0..703, and Y 400 is dot line 335 - 172 = 163.
            Assert.That(oneLine, Is.True, "a horizontal vector stays on one dot line");
            Assert.That(lit, Is.EqualTo(704), "dots 0 to 703");
            Assert.That(firstLine, Is.EqualTo(163), "Y 400 from the bottom");
        }

        // The same bytes as RetroTerm's Tdv2200NotisBgChartTests: NOTIS-BG's prelude, US ESC "5;1h
        // ESC "7;1h ESC /0d ESC "1d ESC /1;4a ESC /1;4;4;4b ESC FF CAN.
        private static readonly byte[] BgPrelude =
        {
            0x1B, 0x22, 0x35, 0x3B, 0x31, 0x68, 0x1B, 0x22, 0x37, 0x3B, 0x31, 0x68,
            0x1B, 0x2F, 0x30, 0x64, 0x1B, 0x22, 0x31, 0x64, 0x1B, 0x2F, 0x31, 0x3B, 0x34, 0x61,
            0x1B, 0x2F, 0x31, 0x3B, 0x34, 0x3B, 0x34, 0x3B, 0x34, 0x62, 0x1B, 0x0C, 0x18,
        };

        /// <summary>
        /// RetroTerm WithScalingOffTheTopRightDotIsTheTopRightOfThePicture, on the real firmware:
        /// after the prelude (ESC "5;1h, scaling off) addresses are dots, so (0,335)-(719,335) is
        /// the whole top dot line. Same expectation as RetroTerm (dots 0-719 on the top line).
        /// </summary>
        [Test]
        public void WithScalingOff_ALineAtDot335_IsTheWholeTopLine()
        {
            Harness h = Booted();
            h.FeedGraphics(BgPrelude);
            h.Feed(0x1F);
            h.FeedGraphics(Line(0, 335, 719, 335));
            h.Run(6_000_000);
            Lit lit = Count(h);
            TestContext.Out.WriteLine("lit " + lit.Dots + ", lines " + lit.FirstLine + ".." + lit.LastLine + ", x " + lit.MinX + ".." + lit.MaxX);
            Assert.That(lit.FirstLine, Is.EqualTo(0), "top dot line");
            Assert.That(lit.LastLine, Is.EqualTo(0), "one line");
            // Dot X is picture-memory column X + 33: the plot routine adds F2BB (09EE), which is 33 in
            // the first timing set, the one this harness's NMI rate gives (table 0E4C). The 9-dot
            // graphics cursor is drawn inverted at the end point, so dot 719 (column 752) is
            // flipped off and columns 753-760 on. The line itself is dots 0-719.
            Assert.That(Runs(h.Board.Memory.Picture, 0), Is.EqualTo("33..751 753..760 "));
        }

        /// <summary>
        /// RetroTerm ScalingOnAgainTakesTektronixUnits: after ESC "5;0h the same line is in
        /// Tektronix units, scaled as the vector test measured (x times 720/1024, y times 336/780):
        /// x 719 to dot 505, y 335 to 144 up, dot line 335 - 144 = 191. US goes first, as BG sends
        /// it; RetroTerm's version leaves it out, and on the firmware ESC "5;0h is then not taken.
        /// </summary>
        [Test]
        public void ScalingOnAgain_TakesTektronixUnits()
        {
            Harness h = Booted();
            h.FeedGraphics(BgPrelude);
            // As BG sends it after a chart: US first (wire log 2026-12-05, 1F 1B 22 35 3B 30 68 18).
            h.Feed(0x1F);
            h.FeedGraphics(new byte[] { 0x1B, 0x22, 0x35, 0x3B, 0x30, 0x68 });
            h.Feed(0x1F);
            h.FeedGraphics(Line(0, 335, 719, 335));
            h.Run(6_000_000);
            Lit lit = Count(h);
            TestContext.Out.WriteLine("lit " + lit.Dots + ", lines " + lit.FirstLine + ".." + lit.LastLine + ", x " + lit.MinX + ".." + lit.MaxX);
            Assert.That(lit.FirstLine, Is.EqualTo(191));
            Assert.That(lit.LastLine, Is.EqualTo(191));
            // Dots 0-505 are columns 33-538; the cursor flips 538 off and lights 539-546.
            Assert.That(Runs(h.Board.Memory.Picture, 191), Is.EqualTo("33..537 539..546 "));
        }

        /// <summary>
        /// RetroTerm WithScalingOffTheStatusReplyGivesDots: a point at dot (12, 10), then ESC ENQ;
        /// the reply carries 12 and 10 (board 0741/0752 with scaling off).
        /// </summary>
        [Test]
        public void WithScalingOff_TheStatusReplyGivesDots()
        {
            Harness h = Booted();
            h.FeedGraphics(BgPrelude);
            h.Feed(0x1F);
            h.FeedGraphics(Line(12, 10, 12, 10));
            h.Run(3_000_000);
            h.Sent.Clear();
            h.FeedGraphics(new byte[] { 0x1B, 0x05 });
            h.Run(3_000_000);
            TestContext.Out.WriteLine("board sent: " + h.SentHex());
            // The reply comes as plain bytes, as the identify reply does; 87h are the board's
            // ready codes and are left out.
            List<byte> reply = new List<byte>();
            for (int i = 0; i < h.Sent.Count; i++)
            {
                if (h.Sent[i] < 0x80)
                {
                    reply.Add(h.Sent[i]);
                }
            }
            Assert.That(reply.Count, Is.GreaterThanOrEqualTo(5), "status + 4 address bytes");
            int x = ((reply[1] & 0x1F) << 5) | (reply[2] & 0x1F);
            int y = ((reply[3] & 0x1F) << 5) | (reply[4] & 0x1F);
            Assert.That(x, Is.EqualTo(12));
            Assert.That(y, Is.EqualTo(10));
        }

        /// <summary>
        /// RetroTerm ASolidVectorFillsItsWholeLength / EscapeADrawsADottedLine: ESC a (dotted) draws
        /// fewer dots than a solid line of the same length, and still draws some.
        /// </summary>
        [Test]
        public void EscA_DrawsADottedLine_WithLessInkThanSolid()
        {
            int solid = LineInk(null);
            int dotted = LineInk((byte)'a');
            TestContext.Out.WriteLine("solid " + solid + ", dotted " + dotted);
            Assert.That(solid, Is.EqualTo(704));
            Assert.That(dotted, Is.GreaterThan(0));
            Assert.That(dotted, Is.LessThan(solid));
        }

        private static int LineInk(byte? lineType)
        {
            Harness h = Booted();
            h.Feed(0x1F);
            if (lineType.HasValue)
            {
                h.FeedGraphics(new byte[] { 0x1B, lineType.Value });
            }
            h.FeedGraphics(new byte[] { 0x1D, 0x2C, 0x70, 0x20, 0x40, 0x2C, 0x70, 0x3F, 0x48 });
            h.Run(6_000_000);
            return Count(h).Dots;
        }

        private static Harness Booted()
        {
            Harness h = new Harness();
            h.Run(3_000_000);
            h.Feed(0x1F);
            return h;
        }

        // GS, a move to (x0, y0), a line to (x1, y1), US - RetroTerm's Line(). The caller sends
        // the US before it first: NOTIS-BG starts its chart with 1F 1D (wire log, 2026-12-05),
        // and after the prelude's CAN the board takes no vector without it.
        private static byte[] Line(int x0, int y0, int x1, int y1)
        {
            return new byte[]
            {
                0x1D,
                (byte)(0x20 | (y0 >> 5)), (byte)(0x60 | (y0 & 31)), (byte)(0x20 | (x0 >> 5)), (byte)(0x40 | (x0 & 31)),
                (byte)(0x20 | (y1 >> 5)), (byte)(0x60 | (y1 & 31)), (byte)(0x20 | (x1 >> 5)), (byte)(0x40 | (x1 & 31)),
                0x1F,
            };
        }

        private static Lit Count(Harness h)
        {
            ReadOnlySpan<byte> picture = h.Board.Memory.Picture;
            Lit lit = new Lit { FirstLine = -1, LastLine = -1, MinX = int.MaxValue, MaxX = -1 };
            for (int bank = 0; bank < Td720Memory.BankCount; bank++)
            {
                for (int offset = 0; offset < Td720Memory.BankSize; offset++)
                {
                    byte b = picture[(bank * Td720Memory.BankSize) + offset];
                    if (b == 0)
                    {
                        continue;
                    }
                    int line = ((offset / 96) * 4) + bank;
                    if (lit.FirstLine < 0 || line < lit.FirstLine)
                    {
                        lit.FirstLine = line;
                    }
                    if (line > lit.LastLine)
                    {
                        lit.LastLine = line;
                    }
                    for (int bit = 0; bit < 8; bit++)
                    {
                        if (((b >> (7 - bit)) & 1) != 0)
                        {
                            int x = ((offset % 96) * 8) + bit;
                            lit.Dots++;
                            lit.MinX = Math.Min(lit.MinX, x);
                            lit.MaxX = Math.Max(lit.MaxX, x);
                        }
                    }
                }
            }
            TestContext.Out.WriteLine("runs on line " + lit.FirstLine + ": " + Runs(picture, lit.FirstLine));
            return lit;
        }

        private static string Runs(ReadOnlySpan<byte> picture, int line)
        {
            if (line < 0)
            {
                return string.Empty;
            }
            StringBuilder s = new StringBuilder();
            int start = -1;
            for (int x = 0; x <= 768; x++)
            {
                bool on = x < 768 && (picture[((line & 3) * Td720Memory.BankSize) + ((line >> 2) * 96) + (x / 8)] & (0x80 >> (x % 8))) != 0;
                if (on && start < 0)
                {
                    start = x;
                }
                else if (!on && start >= 0)
                {
                    s.Append(start).Append("..").Append(x - 1).Append(' ');
                    start = -1;
                }
            }
            return s.ToString();
        }

        private struct Lit
        {
            public int Dots;
            public int FirstLine;
            public int LastLine;
            public int MinX;
            public int MaxX;
        }

        private sealed class Harness
        {
            public readonly Td720Link Link = new Td720Link();
            public readonly Td720GraphicsBoard Board;
            public readonly List<byte> Sent = new List<byte>();
            private readonly Queue<byte> _toBoard = new Queue<byte>();
            private long _sinceNmi;

            // Set when the Z80 is about to run the instruction at that address (see Run).
            public bool ReachedKeyboardCrossHair;
            public bool ReachedPenCrossHair;

            public Harness()
            {
                Board = new Td720GraphicsBoard(Tdv2200TestRoms.U61, Tdv2200TestRoms.U53, Link, TestCpuHz);
            }

            public void Feed(byte value) => _toBoard.Enqueue(value);

            // Each host byte as the main board passes it on in graphics mode: 82h, then the byte.
            public void FeedGraphics(byte[] bytes)
            {
                for (int i = 0; i < bytes.Length; i++)
                {
                    _toBoard.Enqueue(0x82);
                    _toBoard.Enqueue((byte)(bytes[i] & 0x7F));
                }
            }

            public void Run(long cycles)
            {
                long done = 0;
                while (done < cycles)
                {
                    ushort pc = (ushort)Board.Cpu.Registers.State.PC;
                    if (pc == 0x1BF7)
                    {
                        ReachedKeyboardCrossHair = true;
                    }
                    else if (pc == 0x1EB1)
                    {
                        ReachedPenCrossHair = true;
                    }
                    int c = Board.Step();
                    done += c;
                    _sinceNmi += c;
                    if (_sinceNmi >= NmiPeriodCycles)
                    {
                        _sinceNmi -= NmiPeriodCycles;
                        Board.PulseNmi();
                    }
                    if (Link.ToMainFull)
                    {
                        Sent.Add(Link.MainRead());
                    }
                    if (!Link.ToBoardFull && _toBoard.Count > 0)
                    {
                        Link.MainWrite(_toBoard.Dequeue());
                    }
                }
            }

            public string SentHex()
            {
                StringBuilder s = new StringBuilder();
                for (int i = 0; i < Sent.Count; i++)
                {
                    s.Append(Sent[i].ToString("X2")).Append(' ');
                }
                return s.ToString();
            }

            public string SentText()
            {
                StringBuilder s = new StringBuilder();
                for (int i = 0; i < Sent.Count; i++)
                {
                    byte b = Sent[i];
                    if (b >= 0x20 && b < 0x7F)
                    {
                        s.Append((char)b);
                    }
                }
                return s.ToString();
            }
        }
    }
}
