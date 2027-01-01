//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.MOS.Video.VICII;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The small parts of the VIC-II, each on its own. The paragraphs are those of [B], named at <see cref="Vic2Line"/>.
    /// </summary>
    [TestFixture]
    public sealed class Vic2PartsTests
    {
        /// <summary>
        /// The output follows flags and mask, and tells only when it changes ([B] 3.12).
        /// </summary>
        [Test]
        public void Interrupts_OutputFollowsFlagsAndMask()
        {
            Vic2Interrupts interrupts = new Vic2Interrupts();
            List<bool> told = new List<bool>();
            interrupts.OutputChanged += told.Add;

            interrupts.Raise(Vic2InterruptBits.RST);
            Assert.That(interrupts.Output, Is.False);
            Assert.That(interrupts.Flags, Is.EqualTo(0x01));

            interrupts.SetMask(0x05);
            Assert.That(interrupts.Output, Is.True);
            Assert.That(interrupts.Flags, Is.EqualTo(0x81));

            interrupts.Raise(Vic2InterruptBits.MMC);
            interrupts.Acknowledge(0x01);
            Assert.That(interrupts.Output, Is.True, "the other source is still there");
            interrupts.Acknowledge(0x04);
            Assert.That(interrupts.Output, Is.False);
            Assert.That(told, Is.EqualTo(new[] { true, false }));
        }

        /// <summary>
        /// The number of the last line stays until the frame starts ([B] 3.12).
        /// </summary>
        [Test]
        public void Raster_AfterTheLastLine_WaitsForTheFrame()
        {
            Vic2RasterCounter raster = new Vic2RasterCounter(3, new Vic2Interrupts());
            raster.Reset(100);
            raster.Next();
            raster.Next();
            Assert.That(raster.Line, Is.EqualTo(2));
            Assert.That(raster.FrameEnds, Is.False);
            raster.Next();
            Assert.That(raster.Line, Is.EqualTo(2));
            Assert.That(raster.FrameEnds, Is.True);
            raster.StartFrame();
            Assert.That(raster.Line, Is.Zero);
            Assert.That(raster.FrameEnds, Is.False);
        }

        /// <summary>
        /// The comparison gives one interrupt in a line, whatever is written ([B] 3.12).
        /// </summary>
        [Test]
        public void Raster_LineMetTwice_InterruptsOnce()
        {
            Vic2Interrupts interrupts = new Vic2Interrupts();
            Vic2RasterCounter raster = new Vic2RasterCounter(312, interrupts);
            raster.Reset(1);
            raster.Next();
            raster.Compare();
            Assert.That(interrupts.Flags, Is.EqualTo(1));
            interrupts.Acknowledge(1);
            raster.SetLow(7);
            raster.Compare();
            raster.SetLow(1);
            raster.Compare();
            Assert.That(interrupts.Flags, Is.Zero);
            raster.Next();
            raster.Compare();
            raster.SetLow(2);
            raster.Compare();
            Assert.That(interrupts.Flags, Is.EqualTo(1), "a write counts at the next comparison");
        }

        /// <summary>
        /// The number of the present line, written in its last clock, is too late: the next comparison is made with the next
        /// line ([T] rasterirq).
        /// </summary>
        [Test]
        public void Raster_WrittenInTheLastClock_MissesTheLine()
        {
            Vic2Interrupts interrupts = new Vic2Interrupts();
            Vic2RasterCounter raster = new Vic2RasterCounter(312, interrupts);
            raster.Reset(5);
            raster.Next();
            raster.Compare();
            raster.SetLow(1);
            raster.Next();
            raster.Compare();
            Assert.That(interrupts.Flags, Is.Zero);
        }

        /// <summary>
        /// The ninth bit of the interrupt line counts too.
        /// </summary>
        [Test]
        public void Raster_NinthBit_IsCompared()
        {
            Vic2Interrupts interrupts = new Vic2Interrupts();
            Vic2RasterCounter raster = new Vic2RasterCounter(312, interrupts);
            raster.Reset(0);
            raster.SetHigh(true);
            for (int line = 1; line < 256; line++)
            {
                raster.Next();
                raster.Compare();
            }
            Assert.That(interrupts.Flags, Is.Zero);
            raster.Next();
            raster.Compare();
            Assert.That(interrupts.Flags, Is.EqualTo(1));
        }

        /// <summary>
        /// The three parts of the bad line condition ([B] 3.5).
        /// </summary>
        [Test]
        public void BadLine_NeedsLineScrollAndDisplayEnable()
        {
            Vic2BadLineDetector detector = new Vic2BadLineDetector();
            detector.Reset();
            detector.SetControl(3, displayEnabled: false);
            detector.SetLine(0x30);
            detector.SetControl(3, displayEnabled: true);
            detector.SetControl(3, displayEnabled: false);
            Assert.That(detector.AllowedInThisFrame, Is.True, "DEN was on for a moment");
            for (int line = 0x31; line < 312; line++)
            {
                detector.SetLine(line);
                Assert.That(detector.Condition, Is.EqualTo(line <= 0xF7 && (line & 7) == 3), "line " + line);
            }
            detector.SetLine(0x30);
            Assert.That(detector.AllowedInThisFrame, Is.False, "the next frame asks again");
        }

        /// <summary>
        /// A text row: VC goes from 0 to 40 in each line, and after RC 7 VCBASE takes it and the chip is idle ([B] 3.7.2).
        /// </summary>
        [Test]
        public void Rows_EightLines_MakeATextRow()
        {
            Vic2RowCounters rows = new Vic2RowCounters();
            rows.Reset();
            rows.StartFrame();
            rows.EnterDisplay();
            for (int line = 0; line < 8; line++)
            {
                rows.Load(line == 0);
                Assert.That(rows.Vc, Is.Zero);
                Assert.That(rows.Rc, Is.EqualTo(line));
                for (int column = 0; column < 40; column++)
                {
                    Assert.That(rows.Vmli, Is.EqualTo(column));
                    rows.NextColumn();
                }
                Assert.That(rows.Vc, Is.EqualTo(40));
                rows.EndLine(line == 0);
            }
            Assert.That(rows.Display, Is.False);
            Assert.That(rows.VcBase, Is.EqualTo(40));
            Assert.That(rows.Rc, Is.EqualTo(7), "RC stays in idle state");
        }

        /// <summary>
        /// A bad line at the end of the last line of a row shows the row once more: RC runs over ([B] 3.7.2 rule 5, 3.14.5).
        /// </summary>
        [Test]
        public void Rows_BadLineAtTheEnd_StartsTheRowAgain()
        {
            Vic2RowCounters rows = new Vic2RowCounters();
            rows.Reset();
            rows.EnterDisplay();
            rows.Load(true);
            for (int line = 0; line < 7; line++)
            {
                rows.EndLine(false);
            }
            Assert.That(rows.Rc, Is.EqualTo(7));
            rows.EndLine(true);
            Assert.That(rows.Rc, Is.Zero);
            Assert.That(rows.Display, Is.True);
        }

        /// <summary>
        /// The bus is the chip's from the fourth clock with BA low, counted again after each clock with BA high ([B] 2.4.3).
        /// </summary>
        [Test]
        public void Bus_IsGrantedInTheFourthClock()
        {
            Vic2BusRequest bus = new Vic2BusRequest();
            for (int round = 0; round < 2; round++)
            {
                for (int clock = 1; clock < 50; clock++)
                {
                    bus.Set(true);
                    Assert.That(bus.BaLow, Is.True);
                    Assert.That(bus.Granted, Is.EqualTo(clock > 3), "clock " + clock);
                }
                bus.Set(false);
                Assert.That(bus.BaLow, Is.False);
                Assert.That(bus.Granted, Is.False);
            }
        }

        /// <summary>
        /// The addresses of the reads ([B] 3.7.3, 3.8.1, 3.13).
        /// </summary>
        [Test]
        public void Addresses_FollowTheMode()
        {
            Vic2MemoryAddresses addresses = new Vic2MemoryAddresses();
            addresses.Reset();
            addresses.SetPointers(0x1D);
            Assert.That(addresses.CharacterPointer(0x3E7), Is.EqualTo(0x07E7));
            Assert.That(addresses.SpritePointer(5), Is.EqualTo(0x07FD));
            Assert.That(addresses.NextRefresh(), Is.EqualTo(0x3FFF));
            Assert.That(addresses.NextRefresh(), Is.EqualTo(0x3FFE));
            Assert.That(addresses.Graphics(0xFFF, 0x123, 5), Is.EqualTo(0x3000 | 0x7F8 | 5), "text");
            Assert.That(addresses.IdleGraphics(), Is.EqualTo(0x3FFF));
            addresses.SetMode(Vic2GraphicsMode.Ecm);
            addresses.EndClock();
            Assert.That(addresses.Graphics(0xFFF, 0x123, 5), Is.EqualTo(0x3000 | 0x1F8 | 5), "ECM");
            Assert.That(addresses.IdleGraphics(), Is.EqualTo(0x39FF));
            addresses.SetMode(Vic2GraphicsMode.Bmm);
            addresses.EndClock();
            Assert.That(addresses.Graphics(0xFFF, 0x123, 5), Is.EqualTo(0x2000 | (0x123 << 3) | 5), "bitmap");
        }

        /// <summary>
        /// The masks of the dots of a byte, bit 7 to the left.
        /// </summary>
        /// <param name="bits">
        /// The byte.
        /// </param>
        [Test]
        public void Dots_ShowTheBitsFromTheLeft([Values(0x00, 0x1B, 0x80, 0xA7, 0xFF)] int bits)
        {
            for (int dot = 0; dot < Vic2Dots.InCell; dot++)
            {
                int pair = (bits >> (6 - (dot & 6))) & 3;
                ulong place = 0xFFUL << (dot * 8);
                Assert.That((Vic2Dots.Single((byte)bits) & place) != 0, Is.EqualTo((bits & (0x80 >> dot)) != 0));
                Assert.That((Vic2Dots.PairHigh((byte)bits) & place) != 0, Is.EqualTo((pair & 2) != 0));
                Assert.That((Vic2Dots.PairLow((byte)bits) & place) != 0, Is.EqualTo((pair & 1) != 0));
                Assert.That((Vic2Dots.Before(dot) & place) != 0, Is.False);
            }
        }

        /// <summary>
        /// The colours of the eight modes ([B] 3.7.3.1 to 3.7.3.8). The byte holds the pairs 00, 01, 10, 11; the pointer data have
        /// colour 12, which is multicolour, and the byte $A5.
        /// </summary>
        /// <param name="mode">
        /// ECM 4, BMM 2, MCM 1.
        /// </param>
        /// <param name="expected">
        /// The code of each dot: 0 to F for a colour, a to d for the background colours 0 to 3.
        /// </param>
        /// <param name="foreground">
        /// The foreground dots.
        /// </param>
        [TestCase(0, "aaaCCaCC", "...##.##")]
        [TestCase(1, "aabbcc44", "....####")]
        [TestCase(2, "555AA5AA", "...##.##")]
        [TestCase(3, "aaAA55CC", "....####")]
        [TestCase(4, "cccCCcCC", "...##.##")]
        [TestCase(5, "00000000", "....####")]
        [TestCase(6, "00000000", "...##.##")]
        [TestCase(7, "00000000", "....####")]
        public void Graphics_EachMode_HasItsColours(int mode, string expected, string foreground)
        {
            Vic2GraphicsSequencer graphics = new Vic2GraphicsSequencer();
            graphics.SetMode((Vic2GraphicsMode)mode);
            graphics.Reset();
            graphics.Read(0x1B, 0xCA5);
            graphics.NextCell(shutOff: false);
            ulong cell = graphics.NextCell(shutOff: false);
            Assert.That(CodesOf(cell), Is.EqualTo(expected));
            string front = string.Empty;
            for (int dot = 0; dot < Vic2Dots.InCell; dot++)
            {
                front += ((graphics.ForegroundDots >> (dot * 8)) & 0xFF) != 0 ? '#' : '.';
            }
            Assert.That(front, Is.EqualTo(foreground));
        }

        /// <summary>
        /// XSCROLL loads the column later; the dots before it belong to the column before ([B] 3.7.3).
        /// </summary>
        /// <param name="scroll">
        /// XSCROLL.
        /// </param>
        [Test]
        public void Graphics_Scroll_LoadsLater([Range(0, 7)] int scroll)
        {
            Vic2GraphicsSequencer graphics = new Vic2GraphicsSequencer();
            graphics.SetScroll(scroll);
            graphics.Reset();
            graphics.Read(0xFF, 0x100);
            graphics.NextCell(false);
            graphics.Read(0xFF, 0x200);
            string first = CodesOf(graphics.NextCell(false));
            string second = CodesOf(graphics.NextCell(false));
            Assert.That(first, Is.EqualTo(new string('a', scroll) + new string('1', 8 - scroll)));
            Assert.That(second, Is.EqualTo(new string('1', scroll) + new string('2', 8 - scroll)));
        }

        /// <summary>
        /// With the vertical border flip-flop set there are no dots and no foreground ([B] 3.9).
        /// </summary>
        [Test]
        public void Graphics_ShutOff_IsBackground()
        {
            Vic2GraphicsSequencer graphics = new Vic2GraphicsSequencer();
            graphics.Reset();
            graphics.Read(0xFF, 0x500);
            graphics.NextCell(true);
            Assert.That(CodesOf(graphics.NextCell(true)), Is.EqualTo("aaaaaaaa"));
            Assert.That(graphics.ForegroundDots, Is.Zero);
        }

        /// <summary>
        /// A wide pair that begins with the last dot of the last column is cut off there ([T] vicii_timing).
        /// </summary>
        [Test]
        public void Graphics_PairAtTheRightEdge_IsCutOff()
        {
            Vic2GraphicsSequencer graphics = new Vic2GraphicsSequencer();
            graphics.SetMode(Vic2GraphicsMode.Bmm);
            graphics.SetScroll(1);
            graphics.Reset();
            graphics.Read(0xFF, 0x21);
            graphics.NextCell(false);
            graphics.SetMode(Vic2GraphicsMode.Bmm | Vic2GraphicsMode.Mcm);
            graphics.NextCell(false);
            Assert.That(CodesOf(graphics.NextCell(false)), Is.EqualTo("1aaaaaaa"));
        }

        /// <summary>
        /// A plain sprite: 21 lines of three bytes, then MCBASE 63 ends its DMA ([B] 3.8.1). An expanded one takes 42 lines.
        /// </summary>
        /// <param name="expanded">
        /// Y expansion.
        /// </param>
        [Test]
        public void SpriteCounters_ReadAllBytes([Values] bool expanded)
        {
            Vic2SpriteCounters counters = new Vic2SpriteCounters();
            counters.Reset();
            counters.SetY(2, 50);
            counters.SetEnabled(1 << 2);
            counters.SetExpandY(expanded ? 1 << 2 : 0, disturbs: false);
            counters.SetPointer(2, 0x80);
            int lines = 0;
            for (int line = 50; line < 100; line++)
            {
                counters.Advance();
                counters.CheckDma(line);
                counters.TurnExpansion();
                counters.LoadMc(line);
                if (counters.Dma == 0)
                {
                    break;
                }
                int expected = 0x2000 + (3 * (expanded ? lines / 2 : lines));
                Assert.That(counters.NextAddress(2), Is.EqualTo(expected));
                Assert.That(counters.NextAddress(2), Is.EqualTo(expected + 1));
                Assert.That(counters.NextAddress(2), Is.EqualTo(expected + 2));
                lines++;
            }
            Assert.That(lines, Is.EqualTo(expanded ? 42 : 21));
            Assert.That(counters.McBase(2), Is.EqualTo(63));
        }

        /// <summary>
        /// The disturbed count ([B] 3.8.1 rule 7a), with the values of a list made on a real machine ([T] spritecrunch).
        /// </summary>
        /// <param name="lines">
        /// Lines the sprite was read before.
        /// </param>
        /// <param name="before">
        /// MCBASE then.
        /// </param>
        /// <param name="after">
        /// MCBASE after the disturbed count.
        /// </param>
        [TestCase(0, 0, 1)]
        [TestCase(1, 3, 7)]
        public void SpriteCounters_ExpansionClearedInTheClockBefore_MixesTheCounters(int lines, int before, int after)
        {
            Vic2SpriteCounters counters = new Vic2SpriteCounters();
            counters.Reset();
            counters.SetY(0, 50);
            counters.SetEnabled(1);
            counters.CheckDma(50);
            for (int i = 0; i < lines; i++)
            {
                ReadLine(counters, 50 + i);
                counters.Advance();
            }
            counters.SetExpandY(1, disturbs: false);
            counters.TurnExpansion();
            ReadLine(counters, 60);
            Assert.That(counters.McBase(0), Is.EqualTo(before));
            counters.SetExpandY(0, disturbs: true);
            counters.Advance();
            Assert.That(counters.McBase(0), Is.EqualTo(after));
        }

        /// <summary>
        /// A sprite starts at its X and shows its 24 bits, wide ones in 48 dots ([B] 3.8.1 rule 6).
        /// </summary>
        /// <param name="x">
        /// The X.
        /// </param>
        /// <param name="wide">
        /// X expansion.
        /// </param>
        [Test]
        public void SpriteSequencers_ShowTheBitsAtX([Values(24, 27, 31, 200)] int x, [Values] bool wide)
        {
            Vic2SpriteSequencers sprites = NewSprites();
            sprites.SetX(0, x);
            sprites.SetExpandX(wide ? 1 : 0);
            string dots = LineOf(sprites, 0xA0, 0x00, 0x01);
            string bits = "2.2.....|........|.......2".Replace("|", string.Empty);
            string expected = string.Empty;
            for (int i = 0; i < bits.Length; i++)
            {
                expected += wide ? new string(bits[i], 2) : bits[i].ToString();
            }
            Assert.That(dots.TrimStart('.').TrimEnd('.'), Is.EqualTo(expected));
            Assert.That(dots.IndexOf('2'), Is.EqualTo(x));
        }

        /// <summary>
        /// The pairs of a multicolour sprite: 01 is $D025, 10 its own colour, 11 $D026 ([B] 3.8.1).
        /// </summary>
        [Test]
        public void SpriteSequencers_Multicolour_ShowsPairs()
        {
            Vic2SpriteSequencers sprites = NewSprites();
            sprites.SetX(0, 100);
            sprites.SetMulticolour(1);
            string dots = LineOf(sprites, 0x1B, 0xE4, 0xC0);
            Assert.That(dots.Substring(100, 24), Is.EqualTo("..112233332211..33......"));
        }

        /// <summary>
        /// The last dot before the gap, in which the register is filled, stays through the gap. An 8565 shows it by its own bit
        /// alone, as a single dot, also in multicolour ([T] spritefetchbug).
        /// </summary>
        /// <param name="isLaterChip">
        /// True for the 8565.
        /// </param>
        /// <param name="colour">
        /// The colour register of that dot, for the pair 11.
        /// </param>
        [TestCase(false, (int)Vic2Register.SPMC1)]
        [TestCase(true, (int)Vic2Register.SP0COL)]
        public void SpriteSequencers_LastDotBeforeTheGap(bool isLaterChip, int colour)
        {
            const int Cell = 16;
            Vic2SpriteSequencers sprites = NewSprites();
            sprites.IsLaterChip = isLaterChip;
            sprites.SetX(0, (Cell - 13) * Vic2Dots.InCell);
            sprites.SetMulticolour(1);
            Fill(sprites, 0, 0xFF, 0xFF, 0xFF);
            sprites.CheckDisplay(1, 1);
            sprites.NextCell(0, -1, -1);
            Assert.That(sprites.NextCell(Cell, 0, -1), Is.True);
            for (int dot = 0; dot < Vic2Dots.InCell; dot++)
            {
                int code = (int)(sprites.Cells[0].Codes >> (dot * 8)) & 0xFF;
                Assert.That(code, Is.EqualTo(dot < 2 ? (int)Vic2Register.SPMC1 : colour), "dot " + dot);
            }
        }

        /// <summary>
        /// The lowest number is in front; if it stands behind the foreground, a lower one does not come through ([B] 3.8.2).
        /// </summary>
        [Test]
        public void SpriteSequencers_FrontSpriteDecides()
        {
            Vic2SpriteSequencers sprites = NewSprites();
            sprites.SetX(0, 24);
            sprites.SetX(1, 24);
            sprites.SetBehind(1);
            Fill(sprites, 0, 0xF0, 0, 0);
            Fill(sprites, 1, 0xFF, 0, 0);
            sprites.CheckDisplay(3, 3);
            sprites.NextCell(20, -1, -1);
            Assert.That(sprites.NextCell(16, -1, -1), Is.True);
            ulong foreground = Vic2Dots.Before(6) & ~Vic2Dots.Before(2);
            ulong cell = sprites.Over(Vic2Dots.Fill(5), foreground);
            uint first = (uint)Vic2Register.SP0COL;
            uint second = first + 1;
            uint[] expected = [first, first, 5, 5, second, second, second, second];
            for (int dot = 0; dot < Vic2Dots.InCell; dot++)
            {
                Assert.That((cell >> (dot * 8)) & 0xFF, Is.EqualTo(expected[dot]), "dot " + dot);
            }
        }

        /// <summary>
        /// Collisions: all sprites that share a dot, and each sprite on a foreground dot. Only the first of each kind interrupts
        /// until the register is read ([B] 3.8.2, 3.12).
        /// </summary>
        [Test]
        public void Collisions_AreKeptUntilRead()
        {
            Vic2Interrupts interrupts = new Vic2Interrupts();
            Vic2CollisionDetector collisions = new Vic2CollisionDetector(interrupts);
            Vic2SpriteCell[] cells = new Vic2SpriteCell[8];
            cells[1].Dots = 0xFFFF;
            cells[4].Dots = 0xFF00;
            cells[7].Dots = 0xFF_0000;
            collisions.NoteCell(cells, 0x92, 0xFF_0000);
            Assert.That(collisions.WithSprites, Is.EqualTo(0x12));
            Assert.That(collisions.WithForeground, Is.EqualTo(0x80));
            Assert.That(interrupts.Flags, Is.EqualTo(0x06));

            interrupts.Acknowledge(0x06);
            collisions.NoteCell(cells, 0x92, 0xFF_0000);
            Assert.That(interrupts.Flags, Is.Zero);
            Assert.That(collisions.TakeWithSprites(), Is.EqualTo(0x12));
            Assert.That(collisions.WithSprites, Is.Zero);
            Assert.That(collisions.WithForeground, Is.EqualTo(0x80));
        }

        /// <summary>
        /// The four border values: the main flip-flop goes with X, the vertical one with the line ([B] 3.9).
        /// </summary>
        /// <param name="rows25">
        /// RSEL.
        /// </param>
        [Test]
        public void Border_OpensBetweenTopAndBottom([Values] bool rows25)
        {
            Vic2BorderUnit border = new Vic2BorderUnit();
            border.Reset();
            border.SetRows(rows25, displayEnabled: true);
            border.SetColumns(columns40: true);
            for (int line = 1; line < 312; line++)
            {
                border.StartLine();
                border.SetLine(line);
                border.CompareLine();
                border.CompareLeft(columns40: true);
                bool open = line >= (rows25 ? 51 : 55) && line < (rows25 ? 251 : 247);
                Assert.That(border.Main, Is.EqualTo(!open), "line " + line);
                border.CompareRight(columns40: false);
                Assert.That(border.Main, Is.EqualTo(!open), "the other value does nothing");
                border.CompareRight(columns40: true);
                Assert.That(border.Main, Is.True);
            }
        }

        /// <summary>
        /// The light pen keeps the first edge of a frame ([B] 3.11), and takes an input that stays low again at the start of the
        /// next ([T] lightpen).
        /// </summary>
        [Test]
        public void LightPen_KeepsTheFirstEdge()
        {
            Vic2LightPen pen = new Vic2LightPen(new Vic2Interrupts());
            pen.Reset();
            pen.SetLevel(true, 100, 60, isListening: true);
            pen.SetLevel(false, 110, 61, isListening: true);
            pen.SetLevel(true, 120, 62, isListening: true);
            Assert.That(pen.X, Is.EqualTo(50));
            Assert.That(pen.Y, Is.EqualTo(60));
            pen.StartFrame(0x1A2);
            Assert.That(pen.X, Is.EqualTo(0xD1));
            Assert.That(pen.Y, Is.Zero);
        }

        // The codes of a cell as letters: colours as hexadecimal digits, the background registers as a to d.
        private static string CodesOf(ulong cell)
        {
            string text = string.Empty;
            for (int dot = 0; dot < Vic2Dots.InCell; dot++)
            {
                int code = (int)(cell >> (dot * 8)) & 0xFF;
                text += code < 16 ? code.ToString("X") : ((char)('a' + code - (int)Vic2Register.BGCOL0)).ToString();
            }
            return text;
        }

        private static void ReadLine(Vic2SpriteCounters counters, int line)
        {
            counters.LoadMc(line);
            counters.NextAddress(0);
            counters.NextAddress(0);
            counters.NextAddress(0);
        }

        private static Vic2SpriteSequencers NewSprites()
        {
            Vic2SpriteSequencers sprites = new Vic2SpriteSequencers(Vic2Line.Clocks63);
            sprites.Reset();
            return sprites;
        }

        private static void Fill(Vic2SpriteSequencers sprites, int sprite, int first, int second, int third)
        {
            sprites.SetData(sprite, 0, first);
            sprites.SetData(sprite, 1, second);
            sprites.SetData(sprite, 2, third);
            sprites.NextCell(0, -1, sprite);
        }

        // Runs sprite 0 through a line from X 0 on: "." for transparent dots, 1 to 3 for the bit pairs.
        private static string LineOf(Vic2SpriteSequencers sprites, int first, int second, int third)
        {
            Fill(sprites, 0, first, second, third);
            sprites.CheckDisplay(1, 1);
            sprites.NextCell(0, -1, -1);
            string line = string.Empty;
            for (int cell = 13; cell < 57; cell++)
            {
                ulong codes = sprites.NextCell(cell, -1, -1) ? sprites.Cells[0].Codes : 0;
                for (int dot = 0; dot < Vic2Dots.InCell; dot++)
                {
                    int code = (int)(codes >> (dot * 8)) & 0xFF;
                    line += code switch
                    {
                        0 => '.',
                        (int)Vic2Register.SPMC0 => '1',
                        (int)Vic2Register.SPMC1 => '3',
                        _ => '2',
                    };
                }
            }
            return line;
        }
    }
}
