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
    /// What the 6569 does in which clock cycle. The source is Christian Bauer's "The MOS 6567/6569
    /// video controller (VIC-II) and its application in the Commodore 64" ("vic-ii.txt"), whose
    /// section is named in each test. Cycles count from 1 to 63 as they do there; a register access
    /// after <see cref="MoveTo"/> is one the CPU does in the second half of that cycle.
    /// </summary>
    [TestFixture]
    public class Vic2CycleTests
    {
        private readonly List<ushort> _fetches = new List<ushort>();
        private MOS6569 _vic = null!;
        private byte _matrix;           // screen code in every cell
        private byte _pattern;          // graphics byte of every character and bitmap cell
        private byte _spriteData;

        private const uint Base = 0xD000;
        private const int CyclesPerLine = 63;
        private const int Lines = 312;

        // The picture buffer starts 32 dots left of the 40-column window, in raster line 15.
        private const int WindowLeft = 32;
        private const int FirstLine = 15;

        private int Line => _vic.PeekByte(Base + (uint)Vic2Register.RASTER)
            | ((_vic.PeekByte(Base + (uint)Vic2Register.SCROLY_ctrl_1) & 0x80) << 1);

        /// <summary>
        /// A chip showing a text screen at $0400 with characters at $2000.
        /// </summary>
        [SetUp]
        public void NewChip()
        {
            _matrix = 0;
            _pattern = 0;
            _spriteData = 0xFF;
            _vic = new MOS6569(Base);
            _vic.Reset();
            _vic.SetMemoryFetcher(Fetch);
            Write(Vic2Register.SCROLY_ctrl_1, 0x1B);
            Write(Vic2Register.SCROLX_ctrl_2, 0x08);
            Write(Vic2Register.VMCSB_mem_ptrs, 0x18);
        }

        /// <summary>
        /// The raster interrupt comes in cycle 1 of its line, in line 0 in cycle 2 (3.12).
        /// </summary>
        [Test]
        public void RasterInterrupt_ComesInTheFirstCycle_OfLineZeroInTheSecond()
        {
            Write(Vic2Register.RASTER, 100);
            MoveTo(99, 63);
            Write(Vic2Register.VICIRQ_int_latch, 0x0F);
            Assert.That(Read(Vic2Register.VICIRQ_int_latch) & 1, Is.EqualTo(0));
            Cycles(1);
            Assert.That(Read(Vic2Register.VICIRQ_int_latch) & 1, Is.EqualTo(1), "line 100, cycle 1");

            Write(Vic2Register.RASTER, 0);
            MoveTo(311, 63);
            Write(Vic2Register.VICIRQ_int_latch, 0x0F);
            Cycles(1);
            Assert.That(Read(Vic2Register.VICIRQ_int_latch) & 1, Is.EqualTo(0), "line 0, cycle 1");
            Cycles(1);
            Assert.That(Read(Vic2Register.VICIRQ_int_latch) & 1, Is.EqualTo(1), "line 0, cycle 2");
        }

        /// <summary>
        /// Writing the present line to $D012 in mid-line raises the interrupt (3.12).
        /// </summary>
        [Test]
        public void RasterInterrupt_LineWrittenInMidLine_ComesAtOnce()
        {
            Write(Vic2Register.RASTER, 200);
            MoveTo(100, 20);
            Write(Vic2Register.VICIRQ_int_latch, 0x0F);
            Write(Vic2Register.RASTER, 100);
            Cycles(1);
            Assert.That(Read(Vic2Register.VICIRQ_int_latch) & 1, Is.EqualTo(1));
        }

        /// <summary>
        /// Opening the mask over a waiting interrupt pulls the line with the write itself (3.12).
        /// </summary>
        [Test]
        public void InterruptMask_OpenedOverAWaitingInterrupt_PullsTheLineAtOnce()
        {
            Write(Vic2Register.IRQMSK_int_mask, 0);
            Write(Vic2Register.RASTER, 100);
            MoveTo(101, 1);
            Assert.That(_vic.FlagIrq, Is.False);
            Write(Vic2Register.IRQMSK_int_mask, 1);
            Assert.That(_vic.FlagIrq, Is.True);
        }

        /// <summary>
        /// BA is low from cycle 12 to 54 of a Bad Line (3.6.3).
        /// </summary>
        [Test]
        public void BadLine_HoldsBaFromCycle12To54()
        {
            MoveTo(0x33 + 7, 63);
            Assert.That(CyclesWithBa(), Is.EqualTo(CycleRange(12, 54)));
        }

        /// <summary>
        /// BA is low from three cycles before the pointer access of a sprite to the cycle after it,
        /// two of its three data accesses being in second halves (3.6.3).
        /// </summary>
        /// <param name="sprite">
        /// Sprite number.
        /// </param>
        /// <param name="firstCycle">
        /// First cycle with BA low.
        /// </param>
        [TestCase(0, 55)]
        [TestCase(1, 57)]
        [TestCase(2, 59)]
        [TestCase(3, 61)]
        [TestCase(4, 63)]
        [TestCase(5, 2)]
        [TestCase(6, 4)]
        [TestCase(7, 6)]
        public void Sprite_HoldsBaForFiveCycles(int sprite, int firstCycle)
        {
            Write(Vic2Register.SCROLY_ctrl_1, 0x0B);    // DEN off: no Bad Lines
            Write(Vic2Register.SPENA_me, 1 << sprite);
            Write(Vic2Register.SP0Y + (2 * sprite), 100);
            // The line before the counted one may hold the first of the five cycles.
            MoveTo(105, 63);
            List<int> expected = new List<int>();
            for (int cycle = 1; cycle <= CyclesPerLine; cycle++)
            {
                int since = (cycle - firstCycle + CyclesPerLine) % CyclesPerLine;
                if (since < 5)
                {
                    expected.Add(cycle);
                }
            }
            Assert.That(CyclesWithBa(), Is.EqualTo(expected));
        }

        /// <summary>
        /// A Bad Line made in mid-line: the VIC-II gets the bus three cycles after BA goes low, so the
        /// matrix accesses before that are lost (3.14.6).
        /// </summary>
        [Test]
        public void BadLine_MadeInMidLine_LosesTheFirstThreeMatrixReads()
        {
            MoveTo(0x35, 20);
            _fetches.Clear();
            Write(Vic2Register.SCROLY_ctrl_1, 0x1D);
            Cycles(43);
            int matrixReads = 0;
            for (int i = 0; i < _fetches.Count; i++)
            {
                matrixReads += _fetches[i] >= 0x0400 && _fetches[i] < 0x07E8 ? 1 : 0;
            }
            // BA is low from cycle 21, the matrix is read in cycles 24 to 54.
            Assert.That(matrixReads, Is.EqualTo(31));
        }

        /// <summary>
        /// Five refresh accesses in cycles 11 to 15, counting down through $3Fxx (3.13); the byte read
        /// stays on the bus for a CPU read that nothing answers.
        /// </summary>
        [Test]
        public void Refresh_ReadsFiveRowsCountingDown()
        {
            Write(Vic2Register.SCROLY_ctrl_1, 0x0B);
            MoveTo(10, 10);
            // The counter starts at $FF in line 0: 10 lines of 5 before this one.
            for (int i = 0; i < 5; i++)
            {
                Cycles(1);
                _fetches.Clear();
                _vic.FirstHalfByte();
                Assert.That(_fetches[0], Is.EqualTo(0x3FFF - 50 - i), "refresh " + (i + 1));
            }
        }

        /// <summary>
        /// ECM pulls address lines 9 and 10 low in idle graphics accesses only; an unused sprite
        /// access still reads $3FFF. Read off a real 6569 by the phi1timing program.
        /// </summary>
        [Test]
        public void Idle_WithEcm_ReadsAt39FFInTheWindowOnly()
        {
            Write(Vic2Register.SCROLY_ctrl_1, 0x4B);
            MoveTo(20, 20);
            _fetches.Clear();
            Cycles(1);
            Assert.That(_fetches, Is.EqualTo(new ushort[] { 0x39FF }));
            Cycles(37);                      // cycle 58: pointer of sprite 0
            _fetches.Clear();
            Cycles(1);                       // cycle 59: its middle byte, not wanted
            Assert.That(_fetches, Is.EqualTo(new ushort[] { 0x3FFF }));
        }

        /// <summary>
        /// The light pen latches the beam once per frame and sets its interrupt (3.11).
        /// </summary>
        [Test]
        public void LightPen_LatchesOncePerFrame()
        {
            MoveTo(100, 30);
            Write(Vic2Register.VICIRQ_int_latch, 0x0F);
            _vic.SetLightPen(true);
            Cycles(1);
            byte x = Read(Vic2Register.LPENX);
            Assert.That(Read(Vic2Register.LPENY), Is.EqualTo(100));
            Assert.That(Read(Vic2Register.VICIRQ_int_latch) & 8, Is.EqualTo(8));

            _vic.SetLightPen(false);
            Cycles(CyclesPerLine * 5);
            _vic.SetLightPen(true);
            Cycles(1);
            Assert.That(Read(Vic2Register.LPENY), Is.EqualTo(100), "second pulse of the frame");
            Assert.That(Read(Vic2Register.LPENX), Is.EqualTo(x));
        }

        /// <summary>
        /// A pen input that stays low is latched again as the next frame begins, at a fixed X. The
        /// values are those the lightpen program of the C64 test collection read from real chips.
        /// </summary>
        /// <param name="ntsc">
        /// True for a 6567R8, false for a 6569.
        /// </param>
        /// <param name="expected">
        /// X latched.
        /// </param>
        [TestCase(false, 0xD1)]
        [TestCase(true, 0xD5)]
        public void LightPen_HeldLowIntoTheNextFrame_LatchesAFixedX(bool ntsc, int expected)
        {
            Vic2Base chip = ntsc ? new MOS6567(Base) : _vic;
            chip.Reset();
            chip.SetLightPen(true);
            for (int i = 0; i < 40000; i++)     // two frames and a bit
            {
                chip.Tick();
            }
            Assert.That(chip.Read(Base + (uint)Vic2Register.LPENX), Is.EqualTo((byte)expected));
            Assert.That(chip.Read(Base + (uint)Vic2Register.LPENY), Is.EqualTo(0));
        }

        /// <summary>
        /// Taking Y expansion off in cycle 15 mixes MC and MCBASE (addendum to 3.8, "sprite crunch"):
        /// MCBASE = ($2A AND (MCBASE AND MC)) OR ($15 AND (MCBASE OR MC)).
        /// </summary>
        /// <param name="cycle">
        /// Cycle of the write.
        /// </param>
        /// <param name="expected">
        /// Offset of the first byte read afterwards.
        /// </param>
        [TestCase(15, 7)]
        [TestCase(20, 3)]
        public void Sprite_ExpansionTakenOffInCycle15_MixesTheCounters(int cycle, int expected)
        {
            Write(Vic2Register.SCROLY_ctrl_1, 0x0B);
            Write(Vic2Register.SPENA_me, 1);
            Write(Vic2Register.SP0Y, 100);
            Write(Vic2Register.XPAND_mye, 1);
            // Lines 100 and 101 read bytes 0-2, line 102 reads 3-5: MCBASE is 3 and MC is 6.
            MoveTo(103, cycle);
            Write(Vic2Register.XPAND_mye, 0);
            _fetches.Clear();
            Cycles(CyclesPerLine - cycle);
            int first = -1;
            for (int i = 0; i < _fetches.Count && first < 0; i++)
            {
                first = _fetches[i] >= 0x0C00 && _fetches[i] < 0x0C40 ? _fetches[i] - 0x0C00 : -1;
            }
            Assert.That(first, Is.EqualTo(expected));
        }

        /// <summary>
        /// The window is 320 by 200, or 304 by 192 starting 7 dots and 4 lines later (3.9).
        /// </summary>
        /// <param name="wide">
        /// CSEL and RSEL both set.
        /// </param>
        /// <param name="left">
        /// First column.
        /// </param>
        /// <param name="right">
        /// Last column.
        /// </param>
        /// <param name="top">
        /// First line.
        /// </param>
        /// <param name="bottom">
        /// Last line.
        /// </param>
        [TestCase(true, 0, 319, 51, 250)]
        [TestCase(false, 7, 310, 55, 246)]
        public void Border_OpensAndClosesAtItsDots(bool wide, int left, int right, int top, int bottom)
        {
            Write(Vic2Register.SCROLY_ctrl_1, wide ? 0x1B : 0x13);
            Write(Vic2Register.SCROLX_ctrl_2, wide ? 0x08 : 0x00);
            Write(Vic2Register.EXTCOL_ec, 2);
            Write(Vic2Register.BGCOL0, 5);
            uint[] picture = Picture();
            uint border = Vic2Palette.Colors[2];
            uint inside = Vic2Palette.Colors[5];
            Assert.That(At(picture, left - 1, 100), Is.EqualTo(border), "left - 1, 100");
            Assert.That(At(picture, left, 100), Is.EqualTo(inside), "left, 100");
            Assert.That(At(picture, right, 100), Is.EqualTo(inside), "right, 100");
            Assert.That(At(picture, right + 1, 100), Is.EqualTo(border), "right + 1, 100");
            Assert.That(At(picture, 100, top - 1), Is.EqualTo(border), "100, top - 1");
            Assert.That(At(picture, 100, top), Is.EqualTo(inside), "100, top");
            Assert.That(At(picture, 100, bottom), Is.EqualTo(inside), "100, bottom");
            Assert.That(At(picture, 100, bottom + 1), Is.EqualTo(border), "100, bottom + 1");
        }

        /// <summary>
        /// In ECM text mode bits 6 and 7 of the screen code choose the background (3.7.3.5).
        /// </summary>
        /// <param name="code">
        /// Screen code.
        /// </param>
        /// <param name="colour">
        /// Expected colour; background register n holds colour n + 4.
        /// </param>
        [TestCase(0x00, 4)]
        [TestCase(0x40, 5)]
        [TestCase(0x80, 6)]
        [TestCase(0xC0, 7)]
        public void EcmText_TakesTheBackgroundFromTheScreenCode(int code, int colour)
        {
            _matrix = (byte)code;
            Write(Vic2Register.SCROLY_ctrl_1, 0x5B);
            for (int i = 0; i < 4; i++)
            {
                Write(Vic2Register.BGCOL0 + i, 4 + i);
            }
            Assert.That(At(Picture(), 100, 100), Is.EqualTo(Vic2Palette.Colors[colour]));
        }

        /// <summary>
        /// The dot at which BMM goes off: 6 in the plain modes, 5 when MCM or ECM is on. Read off
        /// the pictures of the videomode, modesplit and vicii_timing programs of the C64 test
        /// collection, made on a real 6569.
        /// </summary>
        /// <param name="mode1">
        /// ECM, or 0.
        /// </param>
        /// <param name="mode2">
        /// MCM, or 0.
        /// </param>
        /// <param name="pattern">
        /// Graphics byte: every dot changes colour with BMM.
        /// </param>
        /// <param name="bitmapColour">
        /// The colour while BMM is on.
        /// </param>
        /// <param name="expected">
        /// The first dot in the new mode.
        /// </param>
        [TestCase(0x00, 0x00, 0x00, 5, 6)]
        [TestCase(0x00, 0x10, 0xAA, 5, 5)]
        [TestCase(0x40, 0x00, 0x00, 0, 5)]
        public void BitmapModeOff_IsSeenAtItsDot(int mode1, int mode2, int pattern, int bitmapColour, int expected)
        {
            const int CellOfWrite = 13;   // cycle 30; the first of the 40 cells is drawn in cycle 17
            _matrix = 0x25;
            _pattern = (byte)pattern;
            Write(Vic2Register.BGCOL0, 6);
            Write(Vic2Register.SCROLX_ctrl_2, 0x08 | mode2);
            Write(Vic2Register.SCROLY_ctrl_1, 0x3B | mode1);
            MoveTo(101, 30);
            Write(Vic2Register.SCROLY_ctrl_1, 0x1B | mode1);

            Cycles(CyclesPerLine);   // the rest of the line
            uint[] picture = _vic.GetDisplayBuffer()!;
            int dot = 0;
            while (dot < 320 && At(picture, dot, 101) == (Vic2Palette.Colors[bitmapColour] | 0xFF000000))
            {
                dot++;
            }
            Assert.That(dot, Is.EqualTo((CellOfWrite * 8) + expected));
        }

        /// <summary>
        /// ECM that goes off holds address lines 9 and 10 low for one more access, in bitmaps and
        /// for characters from the character ROM, not for characters in RAM. From the same pictures.
        /// </summary>
        /// <param name="bitmap">
        /// BMM on.
        /// </param>
        /// <param name="rom">
        /// The characters are in the character ROM.
        /// </param>
        /// <param name="late">
        /// One more access with the lines low is expected.
        /// </param>
        [TestCase(true, false, true)]
        [TestCase(false, true, true)]
        [TestCase(false, false, false)]
        public void EcmOff_HoldsTheAddressLinesForOneMoreAccess(bool bitmap, bool rom, bool late)
        {
            const int EcmLines = 0x0600;
            int others = bitmap ? 0x3B : 0x1B;
            _matrix = 0xFF;
            _vic.SetBusCallbacks(address => rom, () => (byte)0xFF);
            Write(Vic2Register.SCROLY_ctrl_1, others | 0x40);
            MoveTo(95, 40);   // row 5, cells 200 to 239: bits 9 and 10 of the bitmap address are set
            Write(Vic2Register.SCROLY_ctrl_1, others);

            _fetches.Clear();
            Cycles(2);
            Assert.That(_fetches.Count, Is.EqualTo(2), "one graphics access in each cycle");
            Assert.That(_fetches[0] & EcmLines, Is.EqualTo(late ? 0 : EcmLines), "first access");
            Assert.That(_fetches[1] & EcmLines, Is.EqualTo(EcmLines), "second access");
        }

        /// <summary>
        /// The screen codes and the first and third byte of a sprite line are read in the second half of
        /// the cycle ("vic-ii.txt" 3.6.3), so they go to the callback for that half; the rest does not.
        /// </summary>
        [Test]
        public void SecondHalfReads_GoToTheirOwnCallback()
        {
            List<ushort> secondHalf = new List<ushort>();
            _vic.SetMemoryFetcher(Fetch, address =>
            {
                secondHalf.Add(address);
                return 0;
            });
            Write(Vic2Register.SP0X, 100);
            Write(Vic2Register.SP0Y, 98);
            Write(Vic2Register.SPENA_me, 1);

            MoveTo(99, 10);         // a Bad Line, and the sprite is on
            _fetches.Clear();
            secondHalf.Clear();
            Cycles(CyclesPerLine);

            int matrixInFirst = 0;
            int spriteInFirst = 0;
            for (int i = 0; i < _fetches.Count; i++)
            {
                matrixInFirst += _fetches[i] >= 0x0400 && _fetches[i] < 0x07E8 ? 1 : 0;
                spriteInFirst += _fetches[i] >= 0x0C00 && _fetches[i] < 0x0C40 ? 1 : 0;
            }
            int matrix = 0;
            int sprite = 0;
            for (int i = 0; i < secondHalf.Count; i++)
            {
                matrix += secondHalf[i] >= 0x0400 && secondHalf[i] < 0x07E8 ? 1 : 0;
                sprite += secondHalf[i] >= 0x0C00 && secondHalf[i] < 0x0C40 ? 1 : 0;
            }
            Assert.That(matrixInFirst, Is.Zero);
            Assert.That(matrix, Is.EqualTo(40));
            Assert.That(spriteInFirst, Is.EqualTo(1));
            Assert.That(sprite, Is.EqualTo(2));
        }

        /// <summary>
        /// An idle line that is made a Bad Line reads $38FF once, then the graphics. The
        /// vsp-tester program of the C64 test collection found that address on four 6569 chips.
        /// </summary>
        [Test]
        public void Idle_LineMadeABadLine_ReadsAt38FFOnce()
        {
            MoveTo(49, 30);
            Write(Vic2Register.SCROLY_ctrl_1, 0x19);
            _fetches.Clear();
            Cycles(2);
            Assert.That(_fetches[0], Is.EqualTo(0x38FF), "the cycle in which the line becomes one");
            Assert.That(_fetches[_fetches.Count - 1] & 0xF000, Is.EqualTo(0x2000), "a character");
        }

        /// <summary>
        /// The same in an 8565: $3807, as the vsp-tester program found on most of them.
        /// </summary>
        [Test]
        public void LaterChip_IdleLineMadeABadLine_ReadsAt3807Once()
        {
            _vic.IsLaterChip = true;
            MoveTo(49, 30);
            Write(Vic2Register.SCROLY_ctrl_1, 0x19);
            _fetches.Clear();
            Cycles(1);
            Assert.That(_fetches[0], Is.EqualTo(0x3807));
        }

        /// <summary>
        /// In an 8565 a mode bit that goes off is seen at dot 1 of the next cycle and one that goes on at its
        /// dot 0, as measured on captures of a real 8565R2 in the videomode and modesplit programs.
        /// </summary>
        /// <param name="before">
        /// $D011 before the write.
        /// </param>
        /// <param name="after">
        /// $D011 after it.
        /// </param>
        /// <param name="colour">
        /// The colour before the write.
        /// </param>
        /// <param name="expected">
        /// The first dot in the new mode, from the cycle of the write.
        /// </param>
        [TestCase(0x3B, 0x1B, 5, 9)]
        [TestCase(0x7B, 0x3B, 0, 9)]
        [TestCase(0x1B, 0x3B, 6, 8)]
        [TestCase(0x3B, 0x7B, 5, 8)]
        public void LaterChip_ModeBit_IsSeenInTheNextCycle(int before, int after, int colour, int expected)
        {
            const int CellOfWrite = 13;
            _vic.IsLaterChip = true;
            _matrix = 0x25;
            Write(Vic2Register.BGCOL0, 6);
            Write(Vic2Register.SCROLY_ctrl_1, before);
            MoveTo(101, 30);
            Write(Vic2Register.SCROLY_ctrl_1, after);
            Cycles(CyclesPerLine);
            uint[] picture = _vic.GetDisplayBuffer()!;
            int dot = 0;
            while (dot < 320 && At(picture, dot, 101) == (Vic2Palette.Colors[colour] | 0xFF000000))
            {
                dot++;
            }
            Assert.That(dot, Is.EqualTo((CellOfWrite * 8) + expected));
        }

        /// <summary>
        /// Both mode bits reach the address of the graphics access one access late in an 8565, going on as well
        /// as going off (its pictures of the modesplit and videomode programs).
        /// </summary>
        /// <param name="before">
        /// $D011 before the write.
        /// </param>
        /// <param name="after">
        /// $D011 after it.
        /// </param>
        [TestCase(0x1B, 0x3B)]
        [TestCase(0x3B, 0x1B)]
        [TestCase(0x1B, 0x5B)]
        [TestCase(0x5B, 0x1B)]
        public void LaterChip_ModeBit_ReachesTheAddressOneAccessLate(int before, int after)
        {
            _vic.IsLaterChip = true;
            _matrix = 0xFF;                             // characters at $27F8, $21F8 with ECM
            Write(Vic2Register.SCROLY_ctrl_1, before);
            MoveTo(95, 40);
            _fetches.Clear();
            Cycles(1);
            Write(Vic2Register.SCROLY_ctrl_1, after);
            Cycles(2);
            Assert.That(_fetches.Count, Is.EqualTo(3));
            // The bitmap address goes on by 8 for each cell, the character stays the same.
            int step = (before & 0x20) != 0 ? 8 : 0;
            Assert.That(_fetches[1], Is.EqualTo(_fetches[0] + step), "still the old mode");
            Assert.That(_fetches[2], Is.Not.EqualTo(_fetches[1] + step), "the new one");
        }

        /// <summary>
        /// In an 8565 the dot of a colour write is light grey, also when the colour stays the same (the greydot
        /// program). A 6569 shows nothing.
        /// </summary>
        /// <param name="later">
        /// True for the 8565.
        /// </param>
        /// <param name="expected">
        /// The colour of that dot.
        /// </param>
        [TestCase(true, 15)]
        [TestCase(false, 6)]
        public void ColourWrite_ShowsAGreyDotInTheLaterChip(bool later, int expected)
        {
            _vic.IsLaterChip = later;
            Write(Vic2Register.BGCOL0, 6);
            MoveTo(101, 30);
            Write(Vic2Register.BGCOL0, 6);
            Cycles(CyclesPerLine);
            uint[] picture = _vic.GetDisplayBuffer()!;
            Assert.That(At(picture, (13 * 8) - 1, 101), Is.EqualTo(Vic2Palette.Colors[6] | 0xFF000000), "the dot before");
            Assert.That(At(picture, 13 * 8, 101), Is.EqualTo(Vic2Palette.Colors[expected] | 0xFF000000));
            Assert.That(At(picture, (13 * 8) + 1, 101), Is.EqualTo(Vic2Palette.Colors[6] | 0xFF000000), "the dot after");
        }

        /// <summary>
        /// An 8565 latches a light pen pulse one step of X earlier than a 6569, and a pen held low into the next
        /// frame at the same $D1, as the lightpen program read from both.
        /// </summary>
        [Test]
        public void LaterChip_LightPen_LatchesOneStepEarlier()
        {
            int first = PenX();
            NewChip();
            _vic.IsLaterChip = true;
            Assert.That(PenX(), Is.EqualTo(first - 1));

            Cycles(CyclesPerLine * Lines);
            Assert.That(Read(Vic2Register.LPENX), Is.EqualTo(0xD1), "still low as the next frame began");
        }

        /// <summary>
        /// ECM with BMM shows black, but the graphics under it still count as foreground (3.7.3.7).
        /// </summary>
        [Test]
        public void InvalidMode_IsBlack_ButStillCollides()
        {
            _pattern = 0xFF;
            Write(Vic2Register.SCROLY_ctrl_1, 0x7B);
            Write(Vic2Register.SP0X, 24 + 100);
            Write(Vic2Register.SP0Y, 150);
            Write(Vic2Register.SPENA_me, 1);
            Read(Vic2Register.SPFGCL_mcd);
            uint[] picture = Picture();
            Assert.That(At(picture, 20, 100), Is.EqualTo(Vic2Palette.Colors[0]));
            Assert.That(Read(Vic2Register.SPFGCL_mcd), Is.EqualTo(1));
        }

        /// <summary>
        /// The sprite with the lowest number wins among the sprites first, and only then is it put
        /// before or behind the graphics (3.8.2): a sprite 0 behind the graphics hides sprite 1 from
        /// them too.
        /// </summary>
        [Test]
        public void Sprite0BehindGraphics_HidesSprite1InFrontOfThem()
        {
            _pattern = 0xFF;
            for (int sprite = 0; sprite < 2; sprite++)
            {
                Write(Vic2Register.SP0X + (2 * sprite), 24 + 100);
                Write(Vic2Register.SP0Y + (2 * sprite), 150);
                Write(Vic2Register.SP0COL + sprite, 7 + sprite);
            }
            Write(Vic2Register.SPBGPR_mdp, 1);
            Write(Vic2Register.SPENA_me, 3);
            // Colour 1 is the foreground.
            Assert.That(At(Picture(), 105, 155), Is.EqualTo(Vic2Palette.Colors[1]));
        }

        /// <summary>
        /// Among sprites the one with the lowest number is in front (3.8.2). Where two have a dot both set their
        /// bits in $D01E, and only the first collision after a read of that register interrupts (3.11).
        /// </summary>
        [Test]
        public void SpritesOnTopOfEachOther_ShowTheLowest_AndInterruptOnce()
        {
            for (int sprite = 2; sprite < 4; sprite++)
            {
                Write(Vic2Register.SP0X + (2 * sprite), 24 + 100);
                Write(Vic2Register.SP0Y + (2 * sprite), 150);
                Write(Vic2Register.SP0COL + sprite, 5 + sprite);
            }
            Write(Vic2Register.SPENA_me, 0x0C);
            Assert.That(At(Picture(), 105, 155), Is.EqualTo(Vic2Palette.Colors[7] | 0xFF000000));
            Assert.That(Read(Vic2Register.VICIRQ_int_latch) & Vic2Constants.INT_IMMC, Is.Not.Zero);

            Write(Vic2Register.VICIRQ_int_latch, 0x0F);
            Cycles(CyclesPerLine * Lines);
            Assert.That(Read(Vic2Register.VICIRQ_int_latch) & Vic2Constants.INT_IMMC, Is.Zero, "$D01E was not read");

            Assert.That(Read(Vic2Register.SPSPCL_mcm), Is.EqualTo(0x0C));
            Cycles(CyclesPerLine * Lines);
            Assert.That(Read(Vic2Register.VICIRQ_int_latch) & Vic2Constants.INT_IMMC, Is.Not.Zero);
        }

        /// <summary>
        /// After a read of a collision register the next 12 dots are not looked at. Not in
        /// "vic-ii.txt"; the collision programs of the C64 test collection ask for it.
        /// Two sprites overlap for 24 dots: a read after the first 8 leaves 16 dots, enough for a new
        /// collision, a read after 16 leaves 8, which are not seen.
        /// </summary>
        [Test]
        public void CollisionRegister_Read_MissesTheNextTwelveDots()
        {
            for (int sprite = 0; sprite < 2; sprite++)
            {
                Write(Vic2Register.SP0X + (2 * sprite), 0x80);
                Write(Vic2Register.SP0Y + (2 * sprite), 150);
            }
            Write(Vic2Register.SPENA_me, 3);
            int readsFollowedByAnother = 0;
            int reads = 0;
            for (int cycle = 15; cycle < 50; cycle++)
            {
                MoveTo(155, 1);
                Read(Vic2Register.SPSPCL_mcm);
                Cycles(cycle - 1);
                if (Read(Vic2Register.SPSPCL_mcm) == 0)
                {
                    continue;
                }
                reads++;
                Cycles(CyclesPerLine - cycle);
                readsFollowedByAnother += Read(Vic2Register.SPSPCL_mcm) != 0 ? 1 : 0;
                if (reads == 3)
                {
                    break;
                }
            }
            Assert.That(reads, Is.EqualTo(3));
            Assert.That(readsFollowedByAnother, Is.EqualTo(1));
        }
        /// <summary>
        /// While the CPU has both halves of the cycle (a C128 at 2 MHz) a Bad Line takes the colours from
        /// the low four bits of the CPU's byte, and the screen code reads $FF. In the cycle in which the CPU writes
        /// a register of the chip the code is that byte. Read off the photos of a real C128D that come with the
        /// 2mhztest program of the public C128 test collection.
        /// </summary>
        [Test]
        public void CpuHasWholeBus_BadLine_TakesItsCellsFromTheCpu()
        {
            const int CharacterBase = 0x2000;
            _vic.SetBusCallbacks(address => false, () => (byte)0xA2);
            MoveTo(99, 10);                 // a Bad Line
            _vic.CpuHasWholeBus = true;
            Cycles(10);                     // cycle 20: its cell is read after this
            Write(Vic2Register.CLKRATE, 0x05);
            Cycles(40);
            _vic.CpuHasWholeBus = false;
            MoveOnTo(100, 14);
            _fetches.Clear();
            Cycles(41);

            int own = 0;
            int codes = 0;
            for (int i = 0; i < _fetches.Count; i++)
            {
                own += _fetches[i] == CharacterBase + (0x05 * 8) + 1 ? 1 : 0;
                codes += _fetches[i] == CharacterBase + (0xFF * 8) + 1 ? 1 : 0;
            }
            Assert.That(own, Is.EqualTo(1), "cells with the byte written to the register");
            Assert.That(codes, Is.EqualTo(39), "cells with $FF");
        }

        /// <summary>
        /// When the CPU gives the second half back in the middle of a Bad Line, the chip has the bus from
        /// the fourth cycle on, as after any other start of a request ("vic-ii.txt" 3.14.6).
        /// </summary>
        [Test]
        public void CpuHasWholeBus_Ends_ChipTakesTheBusThreeCyclesLater()
        {
            _vic.SetBusCallbacks(address => false, () => (byte)0x00);
            MoveTo(99, 10);
            _vic.CpuHasWholeBus = true;
            Cycles(10);
            _vic.CpuHasWholeBus = false;
            _fetches.Clear();
            Cycles(4);
            Assert.That(MatrixReads(), Is.EqualTo(1), "four cycles");
        }

        /// <summary>
        /// Each cycle with the test bit on moves the raster one line on; the place in the line runs on as always.
        /// Passing the end of the frame costs one cycle more, as it does without the bit.
        /// </summary>
        /// <param name="line">
        /// Line in which the bit goes on.
        /// </param>
        /// <param name="cycles">
        /// Cycles it stays on, none of them the first of a line but in the last case.
        /// </param>
        /// <param name="expected">
        /// The line after that.
        /// </param>
        [TestCase(100, 4, 104)]
        [TestCase(300, 20, 7)]
        [TestCase(300, 318, 305)]
        public void TestBit_CutsOneLineInEachCycle(int line, int cycles, int expected)
        {
            const int Start = 30;
            MoveTo(line, Start);
            _vic.TestBit = true;
            Cycles(cycles);
            _vic.TestBit = false;
            Assert.That(Line, Is.EqualTo(expected));

            Cycles(CyclesPerLine - ((Start + cycles) % CyclesPerLine));
            Assert.That(Line, Is.EqualTo(expected), "last cycle of the line");
            Cycles(1);
            Assert.That(Line, Is.EqualTo(expected + 1), "first cycle of the next");
        }

        /// <summary>
        /// A program that cuts a whole frame of lines around the vertical sync, in each frame, still gives a picture
        /// that stands where it always stands: a television without a pulse goes on at its own rate.
        /// </summary>
        [Test]
        public void TestBit_OverTheVerticalSync_PictureStands()
        {
            const int CutCycles = 318;      // from line 300 past the sync in line 303, once around to line 305
            Cycles(CyclesPerLine * Lines);
            for (int frame = 0; frame < 5; frame++)
            {
                MoveOnTo(300, 48);
                _vic.TestBit = true;
                Cycles(CutCycles);
                _vic.TestBit = false;
                MoveOnTo(20, 1);
                Write(Vic2Register.EXTCOL_ec, 2);      // set after the first cut, so an old picture is not taken for a new one
                Write(Vic2Register.BGCOL0, 5);
            }
            MoveOnTo(290, 1);

            uint[]? picture = _vic.GetDisplayBuffer();
            Assert.That(picture, Is.Not.Null);
            Assert.That(At(picture!, 100, 50), Is.EqualTo(Vic2Palette.Colors[2]), "last line of the border");
            Assert.That(At(picture!, 100, 51), Is.EqualTo(Vic2Palette.Colors[5]), "first line of the window");
        }

        private static List<int> CycleRange(int first, int last)
        {
            List<int> range = new List<int>();
            for (int cycle = first; cycle <= last; cycle++)
            {
                range.Add(cycle);
            }
            return range;
        }

        private static uint At(uint[] picture, int column, int line)
        {
            return picture[((line - FirstLine) * Vic2Timing.Pal().VisibleWidth) + WindowLeft + column];
        }

        // Sprite pointers $0C00/64 and up, so the data of sprite n is at $0C00 + 64 n.
        private ushort Fetch(ushort address)
        {
            _fetches.Add(address);
            if (address >= 0x07F8 && address <= 0x07FF)
            {
                return (ushort)(0x30 + (address & 7));
            }
            if (address >= 0x0C00 && address < 0x0E00)
            {
                return _spriteData;
            }
            if (address >= 0x0400 && address < 0x0800)
            {
                return (ushort)(0x0100 | _matrix);     // colour 1
            }
            return address >= 0x2000 && address < 0x3F00 ? _pattern : (byte)0;
        }

        private void Write(Vic2Register register, int value)
        {
            _vic.Write(Base + (uint)register, (byte)value);
        }

        private byte Read(Vic2Register register)
        {
            return _vic.Read(Base + (uint)register);
        }

        private void Cycles(int count)
        {
            for (int i = 0; i < count; i++)
            {
                _vic.Tick();
            }
        }

        // Runs to a cycle of a line of the next frame, so everything set up before is in effect.
        // The line number changes in cycle 1 (3.6.3; line 0 does so in cycle 2 and is not used here).
        private void MoveTo(int line, int cycle)
        {
            Cycles(CyclesPerLine * Lines);
            int before = Line;
            for (int i = 0; i <= CyclesPerLine * Lines; i++)
            {
                _vic.Tick();
                int now = Line;
                if (now != before && now == line)
                {
                    Cycles(cycle - 1);
                    return;
                }
                before = now;
            }
            Assert.Fail("line " + line + " was not reached");
        }

        // The cycles of the next line in which BA is low.
        private List<int> CyclesWithBa()
        {
            List<int> found = new List<int>();
            for (int cycle = 1; cycle <= CyclesPerLine; cycle++)
            {
                _vic.Tick();
                if (_vic.BaActive)
                {
                    found.Add(cycle);
                }
            }
            return found;
        }

        // The picture of the second frame: in the first one after a reset the vertical border has
        // not been closed by line 251 yet.
        private uint[] Picture()
        {
            Cycles(CyclesPerLine * Lines);
            MoveTo(20, 1);
            uint[]? picture = _vic.GetDisplayBuffer();
            Assert.That(picture, Is.Not.Null);
            return picture!;
        }

        private int PenX()
        {
            MoveTo(100, 30);
            _vic.SetLightPen(true);
            Cycles(1);
            return Read(Vic2Register.LPENX);
        }

        // Runs on to a cycle of a line further down in the same frame.
        private void MoveOnTo(int line, int cycle)
        {
            while (Line != line)
            {
                _vic.Tick();
            }
            Cycles(cycle - 1);
        }

        private int MatrixReads()
        {
            int count = 0;
            for (int i = 0; i < _fetches.Count; i++)
            {
                count += _fetches[i] >= 0x0400 && _fetches[i] < 0x0800 ? 1 : 0;
            }
            return count;
        }
    }
}
