//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Checks <see cref="SunCgTwoBoard"/> against the Sun-3 Color Graphics Board hardware manual,
    /// 800-1377-02. The page is named at each test.
    /// </summary>
    [TestFixture]
    public class SunCgTwoBoardManualTests
    {
        private const uint Words = 0x000000;
        private const uint Pixels = 0x100000;
        private const uint Raster = 0x200000;
        private const uint PlaneSize = 0x20000;
        private const uint Chips = 0x300000;
        private const uint ChipSize = 0x1000;
        private const uint AllChips = Chips + (8 * ChipSize);
        private const uint Status = 0x309000;
        private const uint PlaneMask = 0x30A000;
        private const uint DoubleBuffer = 0x30B000;
        private const uint DmaOrigin = 0x30C000;
        private const uint DmaWidth = 0x30D000;
        private const uint FrameCount = 0x30E000;
        private const uint Vector = 0x30F000;
        private const uint Map = 0x310000;
        private const uint DmaWindow = 0x320000;

        private const int VideoOn = 0x01;
        private const int UpdateMap = 0x02;
        private const int InterruptOn = 0x04;
        private const int InterruptPending = 0x40;
        private const int Retrace = 0x80;

        // RasterOp functions (manual p33).
        private const ushort CopySource = 0xCC;
        private const ushort InvertOld = 0x55;
        private const ushort SourceXorOld = 0x66;
        private const ushort CopyPattern = 0xF0;

        private SunCgTwoBoard _board = null!;

        /// <summary>
        /// A board at address 0.
        /// </summary>
        [SetUp]
        public void SetUp() => _board = new SunCgTwoBoard();

        private ushort Read(uint address) => _board.Read16(address, true);

        private void Write(uint address, int value) => _board.Write16(address, (ushort)value, true);

        private void Chip(int chip, SunCgTwoRasterRegister register, int value)
            => Write(Chips + ((uint)chip * ChipSize) + ((uint)register * 2), value);

        private void EveryChip(SunCgTwoRasterRegister register, int value) => Chip(8, register, value);

        private void Mode(int mode) => Write(Status, mode << 3);

        private void Lines(long lines) => _board.Clock(new SchedulerTick(0, 0, lines));

        private void SetColour(int colour, int red, int green, int blue)
        {
            Write(Map + ((uint)colour * 2), red);
            Write(Map + 0x200 + ((uint)colour * 2), green);
            Write(Map + 0x400 + ((uint)colour * 2), blue);
        }

        private void FillPixels(uint first, int count, byte value)
        {
            for (uint i = 0; i < count; i++) _board.WriteByte(Pixels + first + i, value);
        }

        // ── Memory, table 3-8 and p28 ─────────────────────────────────────

        /// <summary>
        /// Every plane holds one bit of each pixel, the leftmost pixel in the highest bit of the word.
        /// </summary>
        [Test]
        public void EachPlane_IsOneBitOfThePixels()
        {
            for (uint i = 0; i < 16; i++) _board.WriteByte(Pixels + 32 + i, (byte)((i * 37) + 5));

            for (int plane = 0; plane < 8; plane++)
            {
                int expected = 0;
                for (int i = 0; i < 16; i++) expected |= ((((i * 37) + 5) >> plane) & 1) << (15 - i);
                Assert.That(Read(Words + ((uint)plane * PlaneSize) + 4), Is.EqualTo(expected), $"plane {plane}");
            }
        }

        /// <summary>
        /// A write to one plane leaves the other seven.
        /// </summary>
        [Test]
        public void PlaneWrite_ChangesOneBitOfThePixels()
        {
            FillPixels(0, 16, 0xFF);

            Write(Words + (3 * PlaneSize), 0xA5C3);
            _board.WriteByte(Words + (6 * PlaneSize) + 1, 0x00);

            for (int i = 0; i < 16; i++)
            {
                int expected = 0xF7 | (((0xA5C3 >> (15 - i)) & 1) << 3);
                if (i >= 8) expected &= 0xBF;
                Assert.That(_board.ReadByte(Pixels + (uint)i), Is.EqualTo(expected), $"pixel {i}");
            }
        }

        /// <summary>
        /// Pixel mode: a masked plane reads 0 and keeps its bit; word mode does not look at the mask (p18, p20).
        /// </summary>
        [Test]
        public void PlaneMask_WorksOnPixelsAndNotOnWords()
        {
            _board.WriteByte(Pixels, 0xFF);
            Write(PlaneMask, 0x0F);

            Assert.That(_board.ReadByte(Pixels), Is.EqualTo(0x0F));
            _board.WriteByte(Pixels, 0x00);
            Write(PlaneMask, 0xFF);
            Assert.That(_board.ReadByte(Pixels), Is.EqualTo(0xF0));

            Write(PlaneMask, 0x00);
            Assert.That(Read(Words + (7 * PlaneSize)), Is.EqualTo(0x8000));
            Write(Words + (7 * PlaneSize), 0x0001);
            Assert.That(Read(Words + (7 * PlaneSize)), Is.EqualTo(0x0001));
        }

        // ── Time ──────────────────────────────────────────────────────────

        /// <summary>
        /// The retrace bit is on for the lines after the 900 of the picture, and a read does not change it.
        /// </summary>
        [Test]
        public void Retrace_ComesFromTheLineCounterAndNotFromReads()
        {
            Lines(899);
            for (int i = 0; i < 1000; i++) Assert.That(Read(Status) & Retrace, Is.Zero);

            Lines(1);
            for (int i = 0; i < 1000; i++) Assert.That(Read(Status) & Retrace, Is.EqualTo(Retrace));

            Lines(_board.LinesPerFrame - 901);
            Assert.That(Read(Status) & Retrace, Is.EqualTo(Retrace), "last line of the retrace");
            Lines(1);
            Assert.That(Read(Status) & Retrace, Is.Zero, "first line of the next picture");
        }

        /// <summary>
        /// The retrace lasts 600 microseconds (Architecture Manual, colour map), and 66 frames make a second.
        /// </summary>
        [Test]
        public void Retrace_LastsSixHundredMicroseconds()
        {
            double line = 1 / _board.LineHz;
            Assert.That((_board.LinesPerFrame - 900) * line, Is.EqualTo(600e-6).Within(line));
            Assert.That(_board.LineHz / _board.LinesPerFrame, Is.EqualTo(66.0).Within(1e-9));
        }

        /// <summary>
        /// Many lines in one call end in the same state as the same lines one by one.
        /// </summary>
        /// <param name="lines">
        /// The lines to run.
        /// </param>
        [TestCase(1)]
        [TestCase(900)]
        [TestCase(937)]
        [TestCase(5000)]
        public void LinesInOneCall_EqualSingleLines(int lines)
        {
            SunCgTwoBoard single = new SunCgTwoBoard();
            int batchedSyncs = 0;
            int singleSyncs = 0;
            _board.OnVsync += _ => batchedSyncs++;
            single.OnVsync += _ => singleSyncs++;
            Write(DoubleBuffer, 0x0200);
            single.Write16(DoubleBuffer, 0x0200, true);

            Lines(lines);
            for (int i = 0; i < lines; i++) single.Clock(new SchedulerTick(0, 0, 1));

            Assert.That(batchedSyncs, Is.EqualTo(singleSyncs));
            Assert.That(batchedSyncs, Is.EqualTo((lines + 37) / 937));
            Assert.That(_board.Csr, Is.EqualTo(single.Csr));
            Assert.That(Read(FrameCount), Is.EqualTo(single.Read16(FrameCount, true)));
            Assert.That(Read(DoubleBuffer), Is.EqualTo(single.Read16(DoubleBuffer, true)));
        }

        /// <summary>
        /// The frame counter goes up by one each retrace, has eight bits and cannot be written (p20).
        /// </summary>
        [Test]
        public void FrameCounter_CountsRetraces()
        {
            Write(FrameCount, 0x55);
            Assert.That(Read(FrameCount), Is.Zero);
            _board.Tick();
            _board.Tick();
            Assert.That(Read(FrameCount), Is.EqualTo(2));
            for (int i = 0; i < 254; i++) _board.Tick();
            Assert.That(Read(FrameCount), Is.Zero);
        }

        /// <summary>
        /// The interrupt comes at the start of the retrace and stays until its enable bit is cleared (p36).
        /// </summary>
        [Test]
        public void Interrupt_StaysUntilTheEnableBitIsCleared()
        {
            bool line = false;
            _board.OnIRQ += state => line = state;
            Write(Status, InterruptOn);

            Lines(899);
            Assert.That(line, Is.False);
            Lines(1);
            Assert.That(line, Is.True);
            Lines(500);
            Write(Status, InterruptOn | VideoOn);
            Assert.That(line, Is.True, "the end of the retrace and a write with the bit set change nothing");
            Assert.That(Read(Status) & InterruptPending, Is.EqualTo(InterruptPending));

            Write(Status, 0);
            Assert.That(line, Is.False);
            Assert.That(Read(Status) & InterruptPending, Is.Zero);
            _board.Tick();
            Assert.That(line, Is.False);
        }

        /// <summary>
        /// The vector register has eight bits (table 3-3).
        /// </summary>
        [Test]
        public void VectorRegister_HasEightBits()
        {
            Write(Vector, 0xAB5C);
            Assert.That(Read(Vector), Is.EqualTo(0x005C));
        }

        /// <summary>
        /// The resolution bit shows the jumper (table 3-5).
        /// </summary>
        [Test]
        public void ResolutionBit_IsSetOnASquareScreen()
        {
            Assert.That(_board.Csr & 0x0F00, Is.Zero);
            Assert.That(new SunCgTwoBoard(1024, 1024).Csr & 0x0F00, Is.EqualTo(0x0100));
        }

        // ── Colour map, p35 and p36 ───────────────────────────────────────

        /// <summary>
        /// The screen gets the map at the start of the retrace, not before.
        /// </summary>
        [Test]
        public void ColourMap_IsCopiedAtTheRetrace()
        {
            _board.WriteByte(Pixels, 0x42);
            SetColour(0x42, 0x10, 0x20, 0x30);
            Write(Status, VideoOn | UpdateMap);

            Lines(899);
            Assert.That(_board.GetDisplayBuffer()[0], Is.EqualTo(0xFF000000u));
            Lines(1);
            Assert.That(_board.GetDisplayBuffer()[0], Is.EqualTo(0xFF102030u));
        }

        /// <summary>
        /// With no update bit set a new colour stays on the CPU's side, retrace or not.
        /// </summary>
        [Test]
        public void ColourMap_IsNotCopiedWithoutTheUpdateBit()
        {
            _board.WriteByte(Pixels, 0x42);
            SetColour(0x42, 0x10, 0x20, 0x30);
            Write(Status, VideoOn);
            Lines(900);
            Assert.That(_board.GetDisplayBuffer()[0], Is.EqualTo(0xFF000000u));
        }

        /// <summary>
        /// While one of the two update bits is set the CPU can neither write nor read its map.
        /// </summary>
        /// <param name="register">
        /// The register with the update bit.
        /// </param>
        /// <param name="bit">
        /// The update bit.
        /// </param>
        [TestCase(Status, UpdateMap)]
        [TestCase(DoubleBuffer, 0x0100)]
        public void ColourMap_IsClosedWhileUpdateIsSet(uint register, int bit)
        {
            SetColour(7, 1, 2, 3);
            Write(register, bit);
            SetColour(7, 9, 9, 9);
            Assert.That(Read(Map + 14), Is.Zero);

            Write(register, 0);
            Assert.That(Read(Map + 14), Is.EqualTo(1));
        }

        /// <summary>
        /// With the read bit the copy goes the other way: the CPU gets the map the screen uses.
        /// </summary>
        [Test]
        public void ColourMap_CanBeReadBackFromTheScreenSide()
        {
            SetColour(5, 0x11, 0x22, 0x33);
            Write(Status, VideoOn | UpdateMap);
            _board.Tick();
            Write(Status, VideoOn);
            SetColour(5, 0, 0, 0);

            Write(DoubleBuffer, 0x0900);
            _board.Tick();
            Write(DoubleBuffer, 0);

            Assert.That(Read(Map + 10), Is.EqualTo(0x11));
            Assert.That(Read(Map + 0x200 + 10), Is.EqualTo(0x22));
            Assert.That(Read(Map + 0x400 + 10), Is.EqualTo(0x33));
            _board.WriteByte(Pixels, 5);
            Assert.That(_board.GetDisplayBuffer()[0], Is.EqualTo(0xFF112233u), "the screen keeps its map");
        }

        /// <summary>
        /// A map of two colours is a map like any other: both colours come from the map, the other entries too.
        /// </summary>
        [Test]
        public void TwoColourMap_IsDrawnFromTheMap()
        {
            SetColour(0, 0xFF, 0xFF, 0xFF);
            for (int colour = 1; colour < 256; colour++) SetColour(colour, 0, 0, 0);
            Write(Status, VideoOn | UpdateMap);
            _board.Tick();
            _board.WriteByte(Pixels + 1, 0x01);
            _board.WriteByte(Pixels + 2, 0x80);

            uint[] screen = _board.GetDisplayBuffer();
            Assert.That(screen[0], Is.EqualTo(0xFFFFFFFFu));
            Assert.That(screen[1], Is.EqualTo(0xFF000000u));
            Assert.That(screen[2], Is.EqualTo(0xFF000000u));

            Write(Status, VideoOn);
            SetColour(0x80, 0x12, 0x34, 0x56);
            Write(Status, VideoOn | UpdateMap);
            _board.Tick();
            Assert.That(_board.GetDisplayBuffer()[2], Is.EqualTo(0xFF123456u));
        }

        // ── Double buffer, table 3-6 ──────────────────────────────────────

        /// <summary>
        /// Writes go to both pictures until one is closed; reads and the screen pick one.
        /// </summary>
        [Test]
        public void TwoPictures_AreWrittenReadAndShownByTheirBits()
        {
            for (int i = 0; i < 4; i++) SetColour(i, i, i, i);
            Write(Status, VideoOn | UpdateMap);
            _board.WriteByte(Pixels, 1);

            Write(DoubleBuffer, 0x1000); // A closed
            _board.WriteByte(Pixels, 2);
            Write(DoubleBuffer, 0x2000); // B closed
            _board.WriteByte(Pixels + 1, 3);

            Write(DoubleBuffer, 0x0000);
            Assert.That(Read(Pixels), Is.EqualTo(0x0103), "picture A");
            Write(DoubleBuffer, 0x4000);
            Assert.That(Read(Pixels), Is.EqualTo(0x0200), "picture B");

            Write(DoubleBuffer, 0x8000);
            _board.Tick();
            Assert.That(_board.GetDisplayBuffer()[0], Is.EqualTo(0xFF020202u));
            Write(DoubleBuffer, 0x0000);
            Assert.That(_board.GetDisplayBuffer()[0], Is.EqualTo(0xFF020202u), "the change waits for the retrace");
            _board.Tick();
            Assert.That(_board.GetDisplayBuffer()[0], Is.EqualTo(0xFF010101u));
        }

        /// <summary>
        /// The wait bit stays until a whole retrace is over, and writing 0 does not clear it.
        /// </summary>
        [Test]
        public void WaitBit_FallsAfterAWholeRetrace()
        {
            Lines(910);
            Write(DoubleBuffer, 0x0200);
            Write(DoubleBuffer, 0x0000);
            Lines(_board.LinesPerFrame - 910);
            Assert.That(Read(DoubleBuffer), Is.EqualTo(0x0200), "this retrace had begun before");

            Lines(_board.LinesPerFrame - 1);
            Assert.That(Read(DoubleBuffer), Is.EqualTo(0x0200));
            Lines(1);
            Assert.That(Read(DoubleBuffer), Is.Zero);
        }

        // ── RasterOp chips, p32 to p35 ────────────────────────────────────

        /// <summary>
        /// The function register is a table: pattern, source and old bit are the number of the result bit.
        /// </summary>
        [Test]
        public void Function_IsATableOfThreeInputs()
        {
            const int Source = 0xCCCC;
            const int Old = 0xAAAA;
            const int PatternWord = 0xF0F0;
            EveryChip(SunCgTwoRasterRegister.Width, 1);
            EveryChip(SunCgTwoRasterRegister.Counter, 2);
            EveryChip(SunCgTwoRasterRegister.SourceLow, Source);
            EveryChip(SunCgTwoRasterRegister.Pattern, PatternWord);
            EveryChip(SunCgTwoRasterRegister.Destination, Old);
            for (int function = 0; function < 256; function++)
            {
                EveryChip(SunCgTwoRasterRegister.Function, function);

                // The three words above count from 7 down to 0 over eight bits, so the output is the
                // function itself, twice.
                Assert.That(_board.PeekIndirectRegister16(0, (int)SunCgTwoRasterRegister.DecoderOutput),
                    Is.EqualTo(function * 0x0101), $"function {function:X2}");
            }
        }

        /// <summary>
        /// The source operand is any sixteen bits of the two source words, counted from the right end (p33).
        /// </summary>
        /// <param name="direction">
        /// The direction bit.
        /// </param>
        /// <param name="shift">
        /// The shift count.
        /// </param>
        /// <param name="expected">
        /// The operand of left word 1234 and right word ABCD.
        /// </param>
        [TestCase(0, 0, 0xABCD)]
        [TestCase(1, 0, 0x1234)]
        [TestCase(0, 4, 0x4ABC)]
        [TestCase(1, 4, 0x4ABC)]
        [TestCase(0, 15, 0x2469)]
        public void Shift_TakesSixteenBitsFromTheRightEnd(int direction, int shift, int expected)
        {
            EveryChip(SunCgTwoRasterRegister.Function, CopySource);
            EveryChip(SunCgTwoRasterRegister.SourceHigh, 0x1234);
            EveryChip(SunCgTwoRasterRegister.SourceLow, 0xABCD);
            EveryChip(SunCgTwoRasterRegister.Shift, (direction << 8) | shift);
            Assert.That(_board.PeekIndirectRegister16(3, (int)SunCgTwoRasterRegister.DecoderOutput), Is.EqualTo(expected));
        }

        /// <summary>
        /// A source load pushes the older word to the left with direction 1 and to the right with 0 (p34).
        /// </summary>
        /// <param name="direction">
        /// The direction bit.
        /// </param>
        /// <param name="left">
        /// The left word after two loads.
        /// </param>
        /// <param name="right">
        /// The right word after two loads.
        /// </param>
        [TestCase(1, 0x1111, 0x2222)]
        [TestCase(0, 0x2222, 0x1111)]
        public void SourceLoad_PushesByDirection(int direction, int left, int right)
        {
            EveryChip(SunCgTwoRasterRegister.Shift, direction << 8);
            EveryChip(SunCgTwoRasterRegister.LoadSource, 0x1111);
            EveryChip(SunCgTwoRasterRegister.LoadSource, 0x2222);
            Assert.That(_board.PeekIndirectRegister16(0, (int)SunCgTwoRasterRegister.SourceHigh), Is.EqualTo(left));
            Assert.That(_board.PeekIndirectRegister16(0, (int)SunCgTwoRasterRegister.SourceLow), Is.EqualTo(right));
        }

        /// <summary>
        /// The first word of a line takes the first mask, the last one the second, and the counter
        /// starts again for the next line (p35). A 1 in a mask keeps the old bit.
        /// </summary>
        [Test]
        public void Masks_ClipBothEndsOfEveryLine()
        {
            Mode(2);
            EveryChip(SunCgTwoRasterRegister.Function, 0xFF);
            EveryChip(SunCgTwoRasterRegister.Width, 2);
            EveryChip(SunCgTwoRasterRegister.Counter, 2);
            EveryChip(SunCgTwoRasterRegister.FirstMask, 0xF000);
            EveryChip(SunCgTwoRasterRegister.LastMask, 0x003F);

            for (uint line = 0; line < 2; line++)
            {
                for (uint word = 0; word < 3; word++) Write(Raster + (line * 144) + (word * 2), 0);
            }

            for (uint line = 0; line < 2; line++)
            {
                Assert.That(Read(Words + (line * 144)), Is.EqualTo(0x0FFF));
                Assert.That(Read(Words + (line * 144) + 2), Is.EqualTo(0xFFFF));
                Assert.That(Read(Words + (line * 144) + 4), Is.EqualTo(0xFFC0));
            }
        }

        /// <summary>
        /// A line of one word has width 0 and takes both masks (p35).
        /// </summary>
        [Test]
        public void Masks_CountTogetherWhenTheWidthIsZero()
        {
            Mode(2);
            EveryChip(SunCgTwoRasterRegister.Function, 0xFF);
            EveryChip(SunCgTwoRasterRegister.FirstMask, 0xF000);
            EveryChip(SunCgTwoRasterRegister.LastMask, 0x000F);
            Write(Raster, 0);
            Assert.That(Read(Words), Is.EqualTo(0x0FF0));
        }

        /// <summary>
        /// The pseudo chip writes the chips the plane mask lets through and reads chip 0 (p31); the mask
        /// keeps the registers of a single chip too (p18).
        /// </summary>
        [Test]
        public void AllChips_AreWrittenThroughThePlaneMask()
        {
            Write(PlaneMask, 0x05);
            EveryChip(SunCgTwoRasterRegister.Pattern, 0x1234);
            Chip(1, SunCgTwoRasterRegister.Pattern, 0x9999);
            Chip(2, SunCgTwoRasterRegister.Flag, 0x77);

            Assert.That(Read(Chips + 6), Is.EqualTo(0x1234));
            Assert.That(Read(Chips + ChipSize + 6), Is.Zero);
            Assert.That(Read(Chips + (2 * ChipSize) + 6), Is.EqualTo(0x1234));
            Assert.That(Read(Chips + (2 * ChipSize) + 26), Is.EqualTo(0x77));
            Assert.That(Read(AllChips + 6), Is.EqualTo(0x1234));
        }

        /// <summary>
        /// In the second copy of the registers a byte loads every other bit of a source register:
        /// the upper byte the odd bits, the lower one the even bits (p32, cg2reg.h "prime").
        /// </summary>
        [Test]
        public void PrimeCopy_ByteLoadsEveryOtherSourceBit()
        {
            uint source = AllChips + 0x800 + 2;
            _board.WriteByte(source, 0xFF);
            Assert.That(Read(Chips + 2), Is.EqualTo(0xAAAA));
            _board.WriteByte(source + 1, 0x0F);
            Assert.That(Read(Chips + 2), Is.EqualTo(0xAAFF));

            _board.WriteByte(AllChips + 0x800 + 6, 0x12);
            Assert.That(Read(Chips + 6), Is.EqualTo(0x1200), "the other registers take the byte as it is");
        }

        // ── RasterOp modes, table 3-7 and the table on p27 ─────────────────

        /// <summary>
        /// Which registers a read and a write load in each mode.
        /// </summary>
        /// <param name="mode">
        /// The mode.
        /// </param>
        /// <param name="readOld">
        /// A read loads the destination registers.
        /// </param>
        /// <param name="readSource">
        /// A read loads the source registers.
        /// </param>
        /// <param name="writeOld">
        /// A write loads the destination registers.
        /// </param>
        /// <param name="writeSource">
        /// A write loads the source registers.
        /// </param>
        [TestCase(0, true, false, false, true)]
        [TestCase(1, true, false, false, true)]
        [TestCase(2, false, false, true, true)]
        [TestCase(3, false, false, true, true)]
        [TestCase(4, true, true, false, false)]
        [TestCase(5, true, false, false, true)]
        [TestCase(6, false, true, true, false)]
        [TestCase(7, false, false, true, true)]
        public void Mode_LoadsTheRegistersOfTheTable(int mode, bool readOld, bool readSource, bool writeOld, bool writeSource)
        {
            const int Kept = 0x1357;
            Write(Words, 0x8001);
            EveryChip(SunCgTwoRasterRegister.Function, 0xAA); // leaves the memory as the destination register is
            Mode(mode);

            Prepare();
            Read(Raster);
            Check("read", readOld, readSource);

            Prepare();
            Write(Raster, 0xFFFF);
            Check("write", writeOld, writeSource);

            void Prepare()
            {
                Chip(0, SunCgTwoRasterRegister.Destination, Kept);
                Chip(0, SunCgTwoRasterRegister.SourceHigh, Kept);
            }

            void Check(string access, bool old, bool source)
            {
                int destination = _board.PeekIndirectRegister16(0, (int)SunCgTwoRasterRegister.Destination);
                int word = _board.PeekIndirectRegister16(0, (int)SunCgTwoRasterRegister.SourceHigh);
                Assert.That(destination != Kept, Is.EqualTo(old), $"{access}: destination {destination:X4}");
                Assert.That(word != Kept, Is.EqualTo(source), $"{access}: source {word:X4}");
            }
        }

        /// <summary>
        /// A look of the debugger loads nothing.
        /// </summary>
        [Test]
        public void Peek_LoadsNoRegister()
        {
            Mode(4);
            Write(Words, 0xFFFF);
            _board.PeekByte(Raster);
            Assert.That(_board.PeekIndirectRegister16(0, (int)SunCgTwoRasterRegister.SourceHigh), Is.Zero);
            Read(Raster);
            Assert.That(_board.PeekIndirectRegister16(0, (int)SunCgTwoRasterRegister.SourceHigh), Is.EqualTo(0xFFFF));
        }

        /// <summary>
        /// Word mode paints one bit a pixel on all planes the mask lets through; the plane bits of the
        /// address do not count for a write (p21, p28).
        /// </summary>
        [Test]
        public void WordMode_PaintsSixteenPixelsOnAllPlanes()
        {
            Mode(0);
            Write(PlaneMask, 0x3F);
            EveryChip(SunCgTwoRasterRegister.Function, CopySource);
            EveryChip(SunCgTwoRasterRegister.Shift, 0x0100);
            EveryChip(SunCgTwoRasterRegister.LoadSource, 0x8421);
            Write(Raster + (5 * PlaneSize) + 2, 0); // brings the word loaded before to the left
            Write(PlaneMask, 0xFF);
            for (int i = 0; i < 16; i++)
            {
                Assert.That(_board.ReadByte(Pixels + 16 + (uint)i), Is.EqualTo(i % 5 == 0 ? 0x3F : 0), $"pixel {i}");
            }
        }

        /// <summary>
        /// A byte in a word mode writes eight pixels (table 3-7, mode 1: "8/16 bit").
        /// </summary>
        [Test]
        public void WordMode_ByteWritesEightPixels()
        {
            Mode(2);
            EveryChip(SunCgTwoRasterRegister.Function, 0xFF);
            _board.WriteByte(Raster + 1, 0);
            Assert.That(Read(Words), Is.EqualTo(0x00FF));
        }

        /// <summary>
        /// Single pixel mode: a word puts two pixels through the chips, a byte one (p22).
        /// </summary>
        [Test]
        public void PixelMode_CombinesTheAddressedPixelsOnly()
        {
            FillPixels(0, 16, 0x0F);
            Mode(3);
            EveryChip(SunCgTwoRasterRegister.Function, SourceXorOld);
            EveryChip(SunCgTwoRasterRegister.Shift, 0x0000);

            // Direction 0 with shift 0 takes the right word, the one loaded before: load it by hand.
            EveryChip(SunCgTwoRasterRegister.SourceHigh, 0xFFFF);
            _board.WriteByte(Raster + 5, 0);
            Assert.That(Read(Pixels + 4), Is.EqualTo(0x0FF0));

            EveryChip(SunCgTwoRasterRegister.SourceHigh, 0xFFFF);
            Write(Raster + 10, 0);
            Assert.That(Read(Pixels + 10), Is.EqualTo(0xF0F0));
            Assert.That(Read(Pixels + 8), Is.EqualTo(0x0F0F));
            Assert.That(Read(Pixels + 12), Is.EqualTo(0x0F0F));
        }

        /// <summary>
        /// A word of two pixels gives each chip a word of alternating bits: D8, D0 for plane 0, D9, D1 for
        /// plane 1; a byte fills the word with one bit (p22, p26).
        /// </summary>
        [Test]
        public void PixelMode_SpreadsTheDataOverTheSourceWords()
        {
            Mode(1);
            Write(Raster, 0xF00C);
            for (int plane = 0; plane < 8; plane++)
            {
                int expected = (((0xF0 >> plane) & 1) * 0xAAAA) | (((0x0C >> plane) & 1) * 0x5555);
                Assert.That(_board.PeekIndirectRegister16(plane, (int)SunCgTwoRasterRegister.SourceHigh), Is.EqualTo(expected), $"word, plane {plane}");
            }

            _board.WriteByte(Raster + 1, 0x21);
            for (int plane = 0; plane < 8; plane++)
            {
                Assert.That(_board.PeekIndirectRegister16(plane, (int)SunCgTwoRasterRegister.SourceHigh),
                    Is.EqualTo(((0x21 >> plane) & 1) * 0xFFFF), $"byte, plane {plane}");
            }
        }

        /// <summary>
        /// Parallel pixel modes fill sixteen pixels with a word, eight with a byte, on even boundaries (p26).
        /// </summary>
        /// <param name="mode">
        /// The mode.
        /// </param>
        [TestCase(5)]
        [TestCase(7)]
        public void ParallelPixelMode_FillsAlignedPixels(int mode)
        {
            Mode(mode);
            EveryChip(SunCgTwoRasterRegister.Function, CopySource);
            EveryChip(SunCgTwoRasterRegister.Shift, 0x0100);
            Write(Raster + 0x46, 0x5A5A); // primes the source words
            Write(Raster + 0x26, 0x5A5A);
            for (uint i = 0x1F; i <= 0x30; i++)
            {
                bool inside = i is >= 0x20 and < 0x30;
                Assert.That(_board.ReadByte(Pixels + i), Is.EqualTo(inside ? 0x5A : 0), $"pixel {i:X}");
            }

            _board.WriteByte(Raster + 0x6B, 0x5A);
            Assert.That(_board.ReadByte(Pixels + 0x67), Is.Zero);
            Assert.That(_board.ReadByte(Pixels + 0x68), Is.EqualTo(0x5A));
            Assert.That(_board.ReadByte(Pixels + 0x6F), Is.EqualTo(0x5A));
            Assert.That(_board.ReadByte(Pixels + 0x70), Is.Zero);
        }

        /// <summary>
        /// A long word to the pixels writes four of them, in the planes the mask lets through, at any address (p20).
        /// </summary>
        /// <param name="first">
        /// The first pixel.
        /// </param>
        [TestCase(0x100u)]
        [TestCase(0x203u)]
        [TestCase(0xFFFFCu)]
        public void LongWord_WritesFourPixels(uint first)
        {
            _board.Write32(Pixels + first, 0x11223344, true);
            Write(PlaneMask, 0x0F);
            _board.Write32(Pixels + first, 0xABCDEF90, true);
            Write(PlaneMask, 0xFF);
            Assert.That(_board.Read32(Pixels + first, true), Is.EqualTo(0x1B2D3F40u));
        }

        /// <summary>
        /// A long word is two word cycles; in the parallel pixel modes both go to the same address (p21, p26).
        /// </summary>
        [Test]
        public void LongWord_IsTwoCycles()
        {
            Mode(2);
            EveryChip(SunCgTwoRasterRegister.Function, 0xFF);
            _board.Write32(Raster, 0, true);
            Assert.That(_board.Read32(Words, true), Is.EqualTo(0xFFFFFFFFu));

            Mode(7);
            _board.Write32(Raster + 0x1000, 0, true);
            Assert.That(_board.ReadByte(Pixels + 0x100F), Is.EqualTo(0xFF));
            Assert.That(_board.ReadByte(Pixels + 0x1010), Is.Zero);

            EveryChip(SunCgTwoRasterRegister.Function, InvertOld);
            _board.Write32(Raster + 0x1000, 0, true);
            Assert.That(_board.ReadByte(Pixels + 0x1000), Is.EqualTo(0xFF), "inverted twice");

            _board.Write32(Raster + 0x200E, 0, true);
            Assert.That(_board.ReadByte(Pixels + 0x2000), Is.Zero, "inverted twice");
            Assert.That(_board.ReadByte(Pixels + 0x2010), Is.Zero, "the second cycle goes to the same sixteen pixels");
        }

        /// <summary>
        /// The copy of p25: reading and writing words in mode 4 moves sixteen whole pixels a word.
        /// </summary>
        [Test]
        public void CopyMode_MovesSixteenPixelsAWord()
        {
            for (uint i = 0; i < 64; i++) _board.WriteByte(Pixels + i, (byte)((i * 7) + 1));
            Mode(4);
            EveryChip(SunCgTwoRasterRegister.Function, CopySource);
            EveryChip(SunCgTwoRasterRegister.Shift, 0x0100);

            // Direction 1 with shift 0 takes the left word, so the first read only primes.
            Read(Raster);
            for (uint word = 0; word < 4; word++)
            {
                Read(Raster + ((word + 1) * 2));
                Write(Raster + 0x900 + (word * 2), 0);
            }
            for (uint i = 0; i < 64; i++) Assert.That(_board.ReadByte(Pixels + 0x4800 + i), Is.EqualTo((byte)((i * 7) + 1)));
        }

        /// <summary>
        /// The pattern stands still on the screen, whatever the source is.
        /// </summary>
        [Test]
        public void Pattern_IsDrawnByItsFunction()
        {
            Mode(2);
            EveryChip(SunCgTwoRasterRegister.Function, CopyPattern);
            EveryChip(SunCgTwoRasterRegister.Pattern, 0xC3A5);
            Write(Raster + 6, 0x1234);
            Assert.That(Read(Words + (4 * PlaneSize) + 6), Is.EqualTo(0xC3A5));
        }

        // ── DMA window, p19 and p38 ───────────────────────────────────────

        /// <summary>
        /// The window fills a rectangle: after the width the next byte goes one line down.
        /// </summary>
        [Test]
        public void DmaWindow_WritesARectangle()
        {
            const int FirstPixel = (10 * 1152) + 160;
            Write(DmaWidth, 1); // (1 + 1) x 16 pixels
            Write(DmaOrigin, FirstPixel >> 4);

            for (uint i = 0; i < 3 * 32; i += 2) Write(DmaWindow + i, (int)(((i + 1) << 8) | (i + 2)));

            for (uint line = 0; line < 3; line++)
            {
                uint start = Pixels + FirstPixel + (line * 1152);
                for (uint i = 0; i < 32; i++) Assert.That(_board.ReadByte(start + i), Is.EqualTo((line * 32) + i + 1));
                Assert.That(_board.ReadByte(start - 1), Is.Zero);
                Assert.That(_board.ReadByte(start + 32), Is.Zero);
            }

            Write(DmaOrigin, FirstPixel >> 4);
            for (uint i = 0; i < 3 * 32; i++) Assert.That(_board.ReadByte(DmaWindow + i), Is.EqualTo(i + 1), $"read back {i}");
        }

        // ── Reset ─────────────────────────────────────────────────────────

        /// <summary>
        /// A reset clears the status and the double buffer register (p17, p18), so the screen is dark.
        /// </summary>
        [Test]
        public void Reset_TurnsThePictureOff()
        {
            bool line = false;
            _board.OnIRQ += state => line = state;
            Write(Status, 0x3F);
            Write(DoubleBuffer, 0xFF00);
            _board.Tick();
            Assert.That(line, Is.True);

            _board.Reset();

            Assert.That(line, Is.False);
            Assert.That(Read(Status), Is.Zero);
            Assert.That(Read(DoubleBuffer), Is.Zero);
            Assert.That(_board.IsVideoEnabled, Is.False);
        }

        /// <summary>
        /// A screen that does not fit in the memory of the board is refused.
        /// </summary>
        [Test]
        public void Constructor_RefusesAScreenLargerThanTheMemory()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new SunCgTwoBoard(1280, 1024));
        }
    }
}
