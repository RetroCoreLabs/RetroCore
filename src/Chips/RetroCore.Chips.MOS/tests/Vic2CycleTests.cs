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
        private const uint Base = 0xD000;
        private const int CyclesPerLine = 63;
        private const int Lines = 312;

        // The picture buffer starts 32 dots left of the 40-column window, in raster line 15.
        private const int WindowLeft = 32;
        private const int FirstLine = 15;

        private readonly List<ushort> _fetches = new List<ushort>();
        private MOS6569 _vic = null!;
        private byte _matrix;           // screen code in every cell
        private byte _pattern;          // graphics byte of every character and bitmap cell
        private byte _spriteData;

        /// <summary>A chip showing a text screen at $0400 with characters at $2000.</summary>
        [SetUp]
        public void NewChip()
        {
            _matrix = 0;
            _pattern = 0;
            _spriteData = 0xFF;
            _vic = new MOS6569(Base);
            _vic.Reset();
            _vic.SetMemoryFetcher(Fetch);
            Write(VReg.SCROLY_ctrl_1, 0x1B);
            Write(VReg.SCROLX_ctrl_2, 0x08);
            Write(VReg.VMCSB_mem_ptrs, 0x18);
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

        private void Write(VReg register, int value)
        {
            _vic.Write(Base + (uint)register, (byte)value);
        }

        private byte Read(VReg register)
        {
            return _vic.Read(Base + (uint)register);
        }

        private int Line => _vic.PeekByte(Base + (uint)VReg.RASTER)
            | ((_vic.PeekByte(Base + (uint)VReg.SCROLY_ctrl_1) & 0x80) << 1);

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

        /// <summary>The raster interrupt comes in cycle 1 of its line, in line 0 in cycle 2 (3.12).</summary>
        [Test]
        public void RasterInterrupt_ComesInTheFirstCycle_OfLineZeroInTheSecond()
        {
            Write(VReg.RASTER, 100);
            MoveTo(99, 63);
            Write(VReg.VICIRQ_int_latch, 0x0F);
            Assert.That(Read(VReg.VICIRQ_int_latch) & 1, Is.EqualTo(0));
            Cycles(1);
            Assert.That(Read(VReg.VICIRQ_int_latch) & 1, Is.EqualTo(1), "line 100, cycle 1");

            Write(VReg.RASTER, 0);
            MoveTo(311, 63);
            Write(VReg.VICIRQ_int_latch, 0x0F);
            Cycles(1);
            Assert.That(Read(VReg.VICIRQ_int_latch) & 1, Is.EqualTo(0), "line 0, cycle 1");
            Cycles(1);
            Assert.That(Read(VReg.VICIRQ_int_latch) & 1, Is.EqualTo(1), "line 0, cycle 2");
        }

        /// <summary>Writing the present line to $D012 in mid-line raises the interrupt (3.12).</summary>
        [Test]
        public void RasterInterrupt_LineWrittenInMidLine_ComesAtOnce()
        {
            Write(VReg.RASTER, 200);
            MoveTo(100, 20);
            Write(VReg.VICIRQ_int_latch, 0x0F);
            Write(VReg.RASTER, 100);
            Cycles(1);
            Assert.That(Read(VReg.VICIRQ_int_latch) & 1, Is.EqualTo(1));
        }

        /// <summary>Opening the mask over a waiting interrupt pulls the line with the write itself (3.12).</summary>
        [Test]
        public void InterruptMask_OpenedOverAWaitingInterrupt_PullsTheLineAtOnce()
        {
            Write(VReg.IRQMSK_int_mask, 0);
            Write(VReg.RASTER, 100);
            MoveTo(101, 1);
            Assert.That(_vic.FlagIrq, Is.False);
            Write(VReg.IRQMSK_int_mask, 1);
            Assert.That(_vic.FlagIrq, Is.True);
        }

        /// <summary>BA is low from cycle 12 to 54 of a Bad Line (3.6.3).</summary>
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
        /// <param name="sprite">Sprite number.</param>
        /// <param name="firstCycle">First cycle with BA low.</param>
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
            Write(VReg.SCROLY_ctrl_1, 0x0B);    // DEN off: no Bad Lines
            Write(VReg.SPENA_me, 1 << sprite);
            Write(VReg.SP0Y + (2 * sprite), 100);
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

        private static List<int> CycleRange(int first, int last)
        {
            List<int> range = new List<int>();
            for (int cycle = first; cycle <= last; cycle++)
            {
                range.Add(cycle);
            }
            return range;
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
            Write(VReg.SCROLY_ctrl_1, 0x1D);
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
            Write(VReg.SCROLY_ctrl_1, 0x0B);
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
            Write(VReg.SCROLY_ctrl_1, 0x4B);
            MoveTo(20, 20);
            _fetches.Clear();
            Cycles(1);
            Assert.That(_fetches, Is.EqualTo(new ushort[] { 0x39FF }));
            Cycles(37);                      // cycle 58: pointer of sprite 0
            _fetches.Clear();
            Cycles(1);                       // cycle 59: its middle byte, not wanted
            Assert.That(_fetches, Is.EqualTo(new ushort[] { 0x3FFF }));
        }

        /// <summary>The light pen latches the beam once per frame and sets its interrupt (3.11).</summary>
        [Test]
        public void LightPen_LatchesOncePerFrame()
        {
            MoveTo(100, 30);
            Write(VReg.VICIRQ_int_latch, 0x0F);
            _vic.SetLightPen(true);
            Cycles(1);
            byte x = Read(VReg.LPENX);
            Assert.That(Read(VReg.LPENY), Is.EqualTo(100));
            Assert.That(Read(VReg.VICIRQ_int_latch) & 8, Is.EqualTo(8));

            _vic.SetLightPen(false);
            Cycles(CyclesPerLine * 5);
            _vic.SetLightPen(true);
            Cycles(1);
            Assert.That(Read(VReg.LPENY), Is.EqualTo(100), "second pulse of the frame");
            Assert.That(Read(VReg.LPENX), Is.EqualTo(x));
        }

        /// <summary>
        /// A pen input that stays low is latched again as the next frame begins, at a fixed X. The
        /// values are those the lightpen program of the C64 test collection read from real chips.
        /// </summary>
        /// <param name="ntsc">True for a 6567R8, false for a 6569.</param>
        /// <param name="expected">X latched.</param>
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
            Assert.That(chip.Read(Base + (uint)VReg.LPENX), Is.EqualTo((byte)expected));
            Assert.That(chip.Read(Base + (uint)VReg.LPENY), Is.EqualTo(0));
        }

        /// <summary>
        /// Taking Y expansion off in cycle 15 mixes MC and MCBASE (addendum to 3.8, "sprite crunch"):
        /// MCBASE = ($2A AND (MCBASE AND MC)) OR ($15 AND (MCBASE OR MC)).
        /// </summary>
        /// <param name="cycle">Cycle of the write.</param>
        /// <param name="expected">Offset of the first byte read afterwards.</param>
        [TestCase(15, 7)]
        [TestCase(20, 3)]
        public void Sprite_ExpansionTakenOffInCycle15_MixesTheCounters(int cycle, int expected)
        {
            Write(VReg.SCROLY_ctrl_1, 0x0B);
            Write(VReg.SPENA_me, 1);
            Write(VReg.SP0Y, 100);
            Write(VReg.XPAND_mye, 1);
            // Lines 100 and 101 read bytes 0-2, line 102 reads 3-5: MCBASE is 3 and MC is 6.
            MoveTo(103, cycle);
            Write(VReg.XPAND_mye, 0);
            _fetches.Clear();
            Cycles(CyclesPerLine - cycle);
            int first = -1;
            for (int i = 0; i < _fetches.Count && first < 0; i++)
            {
                first = _fetches[i] >= 0x0C00 && _fetches[i] < 0x0C40 ? _fetches[i] - 0x0C00 : -1;
            }
            Assert.That(first, Is.EqualTo(expected));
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

        private static uint At(uint[] picture, int column, int line)
        {
            return picture[((line - FirstLine) * VicTiming.Pal().VisibleW) + WindowLeft + column];
        }

        /// <summary>The window is 320 by 200, or 304 by 192 starting 7 dots and 4 lines later (3.9).</summary>
        /// <param name="wide">CSEL and RSEL both set.</param>
        /// <param name="left">First column.</param>
        /// <param name="right">Last column.</param>
        /// <param name="top">First line.</param>
        /// <param name="bottom">Last line.</param>
        [TestCase(true, 0, 319, 51, 250)]
        [TestCase(false, 7, 310, 55, 246)]
        public void Border_OpensAndClosesAtItsDots(bool wide, int left, int right, int top, int bottom)
        {
            Write(VReg.SCROLY_ctrl_1, wide ? 0x1B : 0x13);
            Write(VReg.SCROLX_ctrl_2, wide ? 0x08 : 0x00);
            Write(VReg.EXTCOL_ec, 2);
            Write(VReg.BGCOL0, 5);
            uint[] picture = Picture();
            uint border = VicPalette.Colors[2];
            uint inside = VicPalette.Colors[5];
            Assert.That(At(picture, left - 1, 100), Is.EqualTo(border), "left - 1, 100");
            Assert.That(At(picture, left, 100), Is.EqualTo(inside), "left, 100");
            Assert.That(At(picture, right, 100), Is.EqualTo(inside), "right, 100");
            Assert.That(At(picture, right + 1, 100), Is.EqualTo(border), "right + 1, 100");
            Assert.That(At(picture, 100, top - 1), Is.EqualTo(border), "100, top - 1");
            Assert.That(At(picture, 100, top), Is.EqualTo(inside), "100, top");
            Assert.That(At(picture, 100, bottom), Is.EqualTo(inside), "100, bottom");
            Assert.That(At(picture, 100, bottom + 1), Is.EqualTo(border), "100, bottom + 1");
        }

        /// <summary>In ECM text mode bits 6 and 7 of the screen code choose the background (3.7.3.5).</summary>
        /// <param name="code">Screen code.</param>
        /// <param name="colour">Expected colour; background register n holds colour n + 4.</param>
        [TestCase(0x00, 4)]
        [TestCase(0x40, 5)]
        [TestCase(0x80, 6)]
        [TestCase(0xC0, 7)]
        public void EcmText_TakesTheBackgroundFromTheScreenCode(int code, int colour)
        {
            _matrix = (byte)code;
            Write(VReg.SCROLY_ctrl_1, 0x5B);
            for (int i = 0; i < 4; i++)
            {
                Write(VReg.BGCOL0 + i, 4 + i);
            }
            Assert.That(At(Picture(), 100, 100), Is.EqualTo(VicPalette.Colors[colour]));
        }

        /// <summary>
        /// ECM with BMM shows black, but the graphics under it still count as foreground (3.7.3.7).
        /// </summary>
        [Test]
        public void InvalidMode_IsBlack_ButStillCollides()
        {
            _pattern = 0xFF;
            Write(VReg.SCROLY_ctrl_1, 0x7B);
            Write(VReg.SP0X, 24 + 100);
            Write(VReg.SP0Y, 150);
            Write(VReg.SPENA_me, 1);
            Read(VReg.SPFGCL_mcd);
            uint[] picture = Picture();
            Assert.That(At(picture, 20, 100), Is.EqualTo(VicPalette.Colors[0]));
            Assert.That(Read(VReg.SPFGCL_mcd), Is.EqualTo(1));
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
                Write(VReg.SP0X + (2 * sprite), 24 + 100);
                Write(VReg.SP0Y + (2 * sprite), 150);
                Write(VReg.SP0COL + sprite, 7 + sprite);
            }
            Write(VReg.SPBGPR_mdp, 1);
            Write(VReg.SPENA_me, 3);
            // Colour 1 is the foreground.
            Assert.That(At(Picture(), 105, 155), Is.EqualTo(VicPalette.Colors[1]));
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
                Write(VReg.SP0X + (2 * sprite), 0x80);
                Write(VReg.SP0Y + (2 * sprite), 150);
            }
            Write(VReg.SPENA_me, 3);
            int readsFollowedByAnother = 0;
            int reads = 0;
            for (int cycle = 15; cycle < 50; cycle++)
            {
                MoveTo(155, 1);
                Read(VReg.SPSPCL_mcm);
                Cycles(cycle - 1);
                if (Read(VReg.SPSPCL_mcm) == 0)
                {
                    continue;
                }
                reads++;
                Cycles(CyclesPerLine - cycle);
                readsFollowedByAnother += Read(VReg.SPSPCL_mcm) != 0 ? 1 : 0;
                if (reads == 3)
                {
                    break;
                }
            }
            Assert.That(reads, Is.EqualTo(3));
            Assert.That(readsFollowedByAnother, Is.EqualTo(1));
        }
    }
}
