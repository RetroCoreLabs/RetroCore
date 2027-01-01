//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.Video.VICII;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// NOT DOCUMENTED: these tests hold how the chip behaves here today. No document gives the values, or only a note about
    /// a photo or a test program does. A measurement on a real chip counts more than any test in this fixture.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Vic2UndocumentedTodayTests
    {
        private const int CellZeroClock = 14;       // the eight dots of clock n begin at X 8 x (n - 14)

        /// <summary>
        /// Registers after a reset, line 0. No document gives them.
        /// </summary>
        [Test]
        public void RegistersAfterReset()
        {
            MOS6569 chip = new MOS6569();
            chip.Reset();
            Assert.That(chip.PeekByte(0xD011), Is.EqualTo(0x1B), "bit 7 shows the line");
            Assert.That(chip.PeekByte(0xD012), Is.Zero);
            Assert.That(chip.PeekByte(0xD016), Is.EqualTo(0xC8));
            for (uint register = 0; register < 0x2F; register++)
            {
                if (register != 0x11 && register != 0x16 && register != 0x19)
                {
                    int unused = register >= 0x20 || register == 0x1A ? 0xF0 : register == 0x18 ? 1 : 0;
                    Assert.That(chip.PeekByte(0xD000 + register), Is.EqualTo(unused), "register " + register);
                }
            }
        }

        /// <summary>
        /// The sixteen screen colours: the values published by Philip Timmermann, taken from our own source and not compared
        /// with his page.
        /// </summary>
        [Test]
        public void ScreenColours()
        {
            uint[] colours =
            {
                0x000000, 0xFFFFFF, 0x813338, 0x75CEC8, 0x8E3C97, 0x56AC4D, 0x2E2C9B, 0xEDF171,
                0x8E5029, 0x553800, 0xC46C71, 0x4A4A4A, 0x7B7B7B, 0xA9FF9F, 0x706DEB, 0xB2B2B2,
            };
            for (int i = 0; i < 16; i++)
            {
                Assert.That(Vic2Palette.Colors[i] & 0x00FFFFFF, Is.EqualTo(colours[i]), "colour " + i);
            }
        }

        /// <summary>
        /// DEN set only for the last clock of line $30 still gives bad lines. No document names that clock.
        /// </summary>
        [Test]
        public void Den_InTheLastClockOfLine30_StillCounts()
        {
            Vic2Bench bench = new Vic2Bench();
            bench.Settle();
            bench.RunTo(0x30, 62);
            bench.Write(Vic2Bench.ControlY, 0x1B);
            bench.Tick();
            bench.Write(Vic2Bench.ControlY, 0x0B);
            bench.RunTo(0x33, 40);
            Assert.That(bench.Chip.BaActive, Is.True);
        }

        /// <summary>
        /// The interrupt output follows a write to the flags or to the mask at once. No document gives a delay.
        /// </summary>
        [Test]
        public void InterruptOutput_FollowsTheWriteAtOnce()
        {
            Vic2Bench bench = new Vic2Bench();
            bench.Write(Vic2Bench.Raster, 120);
            bench.Write(Vic2Bench.Mask, 1);
            bench.RunTo(121, 1);
            Assert.That(bench.Chip.FlagIrq, Is.True);
            bench.Write(Vic2Bench.Mask, 0);
            Assert.That(bench.Chip.FlagIrq, Is.False);
            bench.Write(Vic2Bench.Mask, 1);
            Assert.That(bench.Chip.FlagIrq, Is.True);
            bench.Write(Vic2Bench.Flags, 1);
            Assert.That(bench.Chip.FlagIrq, Is.False);
        }

        /// <summary>
        /// The read in the clock in which an idle line becomes a bad line, with ECM on: $38FF as without it. Only a thought about
        /// the address lines supports it.
        /// </summary>
        [Test]
        public void ReadInTheClockOfTheChange_WithEcm_GoesTo38FF()
        {
            Vic2Bench bench = new Vic2Bench();
            string wrong = string.Empty;
            for (int clock = 16; clock <= 54; clock++)
            {
                bench.Write(Vic2Bench.ControlY, 0x5B);
                bench.Settle();
                bench.RunTo(0x30, clock - 1);
                bench.Write(Vic2Bench.ControlY, 0x58);
                bench.Tick();
                wrong += bench.FirstRead(0x30, clock) == 0x38FF ? string.Empty : clock + "; ";
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// In a bitmap mode the dots behind column 39 take the colour of a "0" dot of that column. The text of the "border"
        /// programs only says that they are not black.
        /// </summary>
        [Test]
        public void OpenRightBorder_InBitmapMode_ShowsTheLastColumnsZeroColour()
        {
            Vic2Bench bench = new Vic2Bench();
            Array.Fill(bench.Memory, (ushort)0x25, 0x400, 0x400);
            bench.Memory[0x400 + 39 + (8 * 40)] = 0x27;     // row 8, lines 115 to 122
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Write(Vic2Bench.ControlY, 0x3B);
            bench.Settle();
            bench.RunTo(118, 56);
            bench.Write(Vic2Bench.ControlX, 0);
            bench.RunTo(119, 3);
            bench.Write(Vic2Bench.ControlX, 0x08);
            Vic2Picture picture = bench.Finish();
            Assert.That(picture.Differs(118, 336, picture.Right, 7), Is.Empty);
        }

        /// <summary>
        /// A new XSCROLL counts from the next column on, and written behind the columns from the next line on. No document names
        /// the clock.
        /// </summary>
        [Test]
        public void Scroll_CountsFromTheNextColumn()
        {
            string wrong = string.Empty;
            Vic2Bench bench = new Vic2Bench();
            Vic2GraphicsTests.PlainColumns(bench);
            for (int change = 1; change < 8; change++)
            {
                int before = change & 3;
                int after = (before + change) & 7;
                bench.Write(Vic2Bench.ControlX, 0x08 | before);
                bench.Settle();
                for (int clock = 16; clock <= 62; clock++)
                {
                    int line = 60 + (3 * (clock - 16));
                    bench.RunTo(line, clock);
                    bench.Write(Vic2Bench.ControlX, 0x08 | after);
                    bench.RunTo(line + 1, 60);
                    bench.Write(Vic2Bench.ControlX, 0x08 | before);
                }
                Vic2Picture picture = bench.Finish();
                for (int clock = 16; clock <= 62; clock++)
                {
                    int line = 60 + (3 * (clock - 16));
                    for (int column = 0; column < 39; column++)
                    {
                        int colour = 1 + (column % 15);
                        int x = 24 + (8 * column) + (column >= clock - 16 ? after : before);
                        bool right = picture.At(x, line) == colour && picture.At(x - 1, line) != colour;
                        right &= picture.At(24 + (8 * column) + after, line + 1) == colour;
                        wrong += right || wrong.Length > 500 ? string.Empty
                            : before + " to " + after + " clock " + clock + " column " + column + "; ";
                    }
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The dot, counted in the eight dots of the clock of the write, at which a mode bit changes the colour. Notes about
        /// pictures of real chips made with the programs videomode and modesplit; the pictures were not measured for this test.
        /// </summary>
        /// <param name="later">
        /// The later chip.
        /// </param>
        /// <param name="before">
        /// ECM, BMM, MCM before, as bits 2, 1, 0.
        /// </param>
        /// <param name="after">
        /// The same after.
        /// </param>
        /// <param name="dot">
        /// The first dot in the new mode; 8 and 9 are in the next clock.
        /// </param>
        [TestCase(false, 0, 1, 4)]
        [TestCase(false, 2, 3, 4)]
        [TestCase(false, 4, 5, 4)]
        [TestCase(false, 1, 0, 4)]
        [TestCase(false, 3, 2, 4)]
        [TestCase(false, 5, 4, 5)]
        [TestCase(false, 1, 5, 4)]
        [TestCase(false, 2, 6, 4)]
        [TestCase(false, 3, 7, 4)]
        [TestCase(false, 0, 2, 4)]
        [TestCase(false, 1, 3, 4)]
        [TestCase(false, 4, 6, 4)]
        [TestCase(false, 2, 0, 6)]
        [TestCase(false, 3, 1, 5)]
        [TestCase(false, 6, 4, 5)]
        [TestCase(false, 5, 1, 6)]
        [TestCase(false, 6, 2, 6)]
        [TestCase(false, 7, 3, 6)]
        [TestCase(true, 0, 1, 4)]
        [TestCase(true, 2, 3, 4)]
        [TestCase(true, 4, 5, 4)]
        [TestCase(true, 1, 0, 4)]
        [TestCase(true, 3, 2, 4)]
        [TestCase(true, 5, 4, 4)]
        [TestCase(true, 1, 5, 8)]
        [TestCase(true, 2, 6, 8)]
        [TestCase(true, 3, 7, 8)]
        [TestCase(true, 0, 2, 8)]
        [TestCase(true, 1, 3, 8)]
        [TestCase(true, 4, 6, 8)]
        [TestCase(true, 2, 0, 9)]
        [TestCase(true, 3, 1, 9)]
        [TestCase(true, 6, 4, 9)]
        [TestCase(true, 5, 1, 9)]
        [TestCase(true, 6, 2, 9)]
        [TestCase(true, 7, 3, 9)]
        public void ModeBit_IsSeenAtItsDot(bool later, int before, int after, int dot)
        {
            const int Pointer = 0xD25;
            Vic2Bench bench = new Vic2Bench(false, later);
            Array.Fill(bench.Memory, (ushort)0xFF);
            Array.Fill(bench.Memory, (ushort)Pointer, 0x400, 0x400);
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Write(Vic2Bench.ControlY, 0x1B | ((before & 6) << 4));
            bench.Write(Vic2Bench.ControlX, 0x08 | ((before & 1) << 4));
            bench.Settle();
            bool byMulticolour = ((before ^ after) & 1) != 0;
            int register = byMulticolour ? Vic2Bench.ControlX : Vic2Bench.ControlY;
            int old = bench.Peek(register);
            int changed = byMulticolour ? old ^ 0x10 : old ^ (((before ^ after) & 6) << 4);
            for (int clock = 20; clock <= 50; clock++)
            {
                bench.RunTo(60 + (2 * clock), clock);
                bench.Write(register, changed);
                bench.RunTo(61 + (2 * clock), 3);
                bench.Write(register, old);
            }
            Vic2Picture picture = bench.Finish();
            int oldColour = Vic2Documented.GraphicsDot(before, Pointer, 0xFF, 0, new byte[4], out _);
            int newColour = Vic2Documented.GraphicsDot(after, Pointer, 0xFF, 0, new byte[4], out _);
            Assert.That(newColour, Is.Not.EqualTo(oldColour));
            string wrong = string.Empty;
            for (int clock = 20; clock <= 50; clock++)
            {
                int line = 60 + (2 * clock);
                int first = (8 * (clock - CellZeroClock)) + dot;
                int settled = first;
                if (byMulticolour && (after & 1) != 0)
                {
                    // The pairs begin at dot 7 only; until then the dots have another colour than before, but not yet
                    // that of a pair.
                    settled = 8 * (clock + 1 - CellZeroClock);
                    for (int x = first; x < settled; x++)
                    {
                        wrong += picture.At(x, line) != oldColour ? string.Empty : "line " + line + " X " + x + ": still the old colour; ";
                    }
                }
                wrong += picture.Differs(line, 24, first, oldColour);
                wrong += picture.Differs(line, settled, 344, newColour);
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// Priority and multicolour of a sprite changed while it is shown: the dot of the change. The priority from no document,
        /// the multicolour from notes about the program spritesplit. In the first chip multicolour goes on at dot 7, which counts
        /// as the second half of a wide dot and so keeps the colour of the dot before it; the change is seen at dot 8.
        /// </summary>
        /// <param name="later">
        /// The later chip.
        /// </param>
        /// <param name="register">
        /// $D01B or $D01C.
        /// </param>
        /// <param name="on">
        /// The bit goes on and not off.
        /// </param>
        /// <param name="dot">
        /// The first dot after the change.
        /// </param>
        [TestCase(false, Vic2Bench.SpriteBehind, true, 6)]
        [TestCase(false, Vic2Bench.SpriteBehind, false, 6)]
        [TestCase(true, Vic2Bench.SpriteBehind, true, 6)]
        [TestCase(true, Vic2Bench.SpriteBehind, false, 6)]
        [TestCase(false, Vic2Bench.SpriteMulticolour, true, 8)]
        [TestCase(false, Vic2Bench.SpriteMulticolour, false, 7)]
        [TestCase(true, Vic2Bench.SpriteMulticolour, true, 6)]
        public void SpriteBit_IsSeenAtItsDot(bool later, int register, bool on, int dot)
        {
            const int Left = 160;
            const int Top = 60;
            Vic2Bench bench = new Vic2Bench(false, later);
            Array.Fill(bench.Memory, (ushort)0x3FF);
            bench.Memory[0x7F8] = 0x20;
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Write(Vic2Bench.ControlY, 0x1B);
            bench.Write(Vic2Bench.SpriteColour, 5);
            bench.Write(Vic2Bench.SpriteColour11, 6);
            bench.PlaceSprite(0, Left, Top);
            bench.Write(Vic2Bench.SpriteOn, 1);
            bench.Write(register, on ? 0 : 1);
            bench.Settle();
            for (int clock = 34; clock < 37; clock++)
            {
                bench.RunTo(Top + 1 + (2 * (clock - 34)), clock);
                bench.Write(register, on ? 1 : 0);
                bench.RunTo(Top + 2 + (2 * (clock - 34)), 3);
                bench.Write(register, on ? 0 : 1);
            }
            Vic2Picture picture = bench.Finish();
            int set = register == Vic2Bench.SpriteBehind ? 3 : 6;
            string wrong = string.Empty;
            for (int clock = 34; clock < 37; clock++)
            {
                int first = (8 * (clock - CellZeroClock)) + dot;
                int line = Top + 1 + (2 * (clock - 34));
                wrong += picture.Differs(line, Left, first, on ? 5 : set);
                wrong += picture.Differs(line, first, Left + 24, on ? set : 5);
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// X expansion changed while a sprite is shown counts from dot 6 of the clock, and a wide dot under way is finished; seen
        /// in the width of a solid sprite. No document gives the dot.
        /// </summary>
        /// <param name="on">
        /// The bit goes on and not off.
        /// </param>
        [Test]
        public void SpriteExpansion_ChangesTheWidthOfTheRest([Values] bool on)
        {
            const int Left = 160;
            const int Top = 60;
            Vic2Bench bench = new Vic2Bench();
            Array.Fill(bench.Memory, (ushort)0xFF, 0x800, 0x40);
            bench.Memory[0x7F8] = 0x20;
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Write(Vic2Bench.ControlY, 0x1B);
            bench.Write(Vic2Bench.SpriteColour, 5);
            bench.PlaceSprite(0, Left, Top);
            bench.Write(Vic2Bench.SpriteOn, 1);
            bench.Write(Vic2Bench.SpriteExpandX, on ? 0 : 1);
            bench.Settle();
            int clocks = on ? 2 : 5;
            for (int i = 0; i < clocks; i++)
            {
                bench.RunTo(Top + 1 + (2 * i), 34 + i);
                bench.Write(Vic2Bench.SpriteExpandX, on ? 1 : 0);
                bench.RunTo(Top + 2 + (2 * i), 3);
                bench.Write(Vic2Bench.SpriteExpandX, on ? 0 : 1);
            }
            Vic2Picture picture = bench.Finish();
            string wrong = string.Empty;
            for (int i = 0; i < clocks; i++)
            {
                int shown = (8 * i) + 6;
                int width = on ? shown + (2 * (24 - shown)) : shown + 24 - (shown / 2);
                int line = Top + 1 + (2 * i);
                string at = picture.Differs(line, Left, Left + width, 5) + picture.Differs(line, Left + width, 344, 0);
                wrong += at.Length > 0 ? "clock " + (34 + i) + " width " + width + ": " + at : string.Empty;
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// A new X position of a sprite counts from the dots of the next clock on. Notes about sprite test programs only.
        /// </summary>
        [Test]
        public void SpritePosition_CountsFromTheNextClock()
        {
            const int Top = 60;
            Vic2Bench bench = new Vic2Bench();
            Array.Fill(bench.Memory, (ushort)0x80, 0x800, 0x40);
            bench.Memory[0x7F8] = 0x20;
            bench.Write(Vic2Bench.Pointers, 0x18);
            bench.Write(Vic2Bench.ControlY, 0x1B);
            bench.Write(Vic2Bench.SpriteColour, 5);
            bench.Write(Vic2Bench.SpriteOn, 1);
            string wrong = string.Empty;
            for (int x = 200; x < 208; x++)
            {
                bench.PlaceSprite(0, x, Top);
                bench.Settle();
                for (int clock = 34; clock < 44; clock++)
                {
                    int line = Top + 1 + (2 * (clock - 34));
                    bench.RunTo(line, clock);
                    bench.Write(0, 240);
                    bench.RunTo(line + 1, 3);
                    bench.Write(0, x);
                }
                Vic2Picture picture = bench.Finish();
                for (int clock = 34; clock < 44; clock++)
                {
                    int line = Top + 1 + (2 * (clock - 34));
                    bool moved = 8 * (clock + 1 - CellZeroClock) <= x;
                    bool right = (picture.At(x, line) == 5) == !moved && (picture.At(240, line) == 5) == moved;
                    wrong += right ? string.Empty : "X " + x + " clock " + clock + "; ";
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The later chip gives a light pen X of one less, in every clock. From a note about the program lightpen on a 6569 and
        /// an 8565.
        /// </summary>
        [Test]
        public void LaterChip_LightPen_IsOneLess()
        {
            Vic2Bench bench = new Vic2Bench(false, true);
            string wrong = string.Empty;
            for (int clock = 14; clock <= 63; clock++)
            {
                int found = Vic2LightPenTests.Latch(bench, 100, clock);
                wrong += found == Vic2LightPenTests.ExpectedX(false, clock) - 1 ? string.Empty : "clock " + clock + ": " + found + "; ";
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// A light pen edge in the last line, after its first clock, is ignored. No document.
        /// </summary>
        [Test]
        public void LightPenEdge_InTheLastLine_IsIgnored()
        {
            Vic2Bench bench = new Vic2Bench();
            int before = Vic2LightPenTests.Latch(bench, 100, 30);
            string wrong = string.Empty;
            for (int clock = 2; clock <= 60; clock++)
            {
                bench.Chip.SetLightPen(false);
                bench.NextFrame();
                bench.RunTo(311, clock);
                bench.Chip.SetLightPen(true);
                bench.Tick();
                bench.Chip.SetLightPen(false);
                wrong += bench.Read(Vic2Bench.PenX) == before && bench.Read(Vic2Bench.PenY) == 100 ? string.Empty : clock + "; ";
            }
            Assert.That(wrong, Is.Empty);
        }
    }
}
