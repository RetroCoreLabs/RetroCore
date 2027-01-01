//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Commodore.Bus;
using RetroCore.Chips.Commodore.Denise;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// Lines and pictures of another length than PAL (Amiga Hardware Reference Manual, appendix C, "New BEAMCON0
    /// Register"; AA chip set specification, BEAMCON0, HTOTAL, VTOTAL and FMODE). The values are those that the
    /// monitor drivers of the system software write.
    /// </summary>
    [TestFixture]
    public class ProgrammedBeamTests
    {
        private const int Multiscan = 0x1B88;
        private const uint White = 0xFFFFFFFF;
        private const uint Red = 0xFFFF0000;
        private const uint Plane = 0x10000;

        // 640 x 480: 122 clocks a line, 506 lines, one more in a long picture.
        private static ChipSet Productivity(int control = Multiscan)
        {
            ChipSet set = new ChipSet(ChipGeneration.Advanced);
            set.Set(AmigaRegister.HTOTAL, 0x79);
            set.Set(AmigaRegister.HBSTRT, 0x01);
            set.Set(AmigaRegister.HBSTOP, 0x21);
            set.Set(AmigaRegister.VTOTAL, 0x1F9);
            set.Set(AmigaRegister.VBSTRT, 0x1FA);
            set.Set(AmigaRegister.VBSTOP, 0x18);
            set.Set(AmigaRegister.BPLCON3, 0x0C81);
            set.Set(AmigaRegister.BPLCON0, 0x0241);
            set.Set(AmigaRegister.BEAMCON0, control);
            return set;
        }

        private static int ClocksOfOnePicture(ChipSet set)
        {
            while (!set.Agnus.Beam.FrameStarted) set.Clock();
            int clocks = 0;
            do
            {
                set.Clock();
                clocks++;
            }
            while (!set.Agnus.Beam.FrameStarted);
            return clocks;
        }

        [TestCase(0x8000, 507)]
        [TestCase(0x0000, 506)]
        public void Lengths_ComeFromTheRegisters(int longFrame, int lines)
        {
            ChipSet set = Productivity();
            set.Set(AmigaRegister.VPOSW, longFrame);
            Assert.That(ClocksOfOnePicture(set), Is.EqualTo(lines * 122));
        }

        [Test]
        public void Lengths_WithoutTheBitOfTheBeam_StayThoseOfPal()
        {
            Assert.That(ClocksOfOnePicture(Productivity(0x1B08 | 0x20)), Is.EqualTo(313 * 227));
        }

        // 263 lines of 227 and 228 clocks in turn; the odd line falls on one kind, then on the other.
        [Test]
        public void WithoutThePalBit_TheCountsAreThoseOfNtsc()
        {
            ChipSet set = new ChipSet(ChipGeneration.Advanced);
            set.Set(AmigaRegister.BEAMCON0, 0);
            Assert.That(ClocksOfOnePicture(set) + ClocksOfOnePicture(set), Is.EqualTo(263 * 455));
        }

        [Test]
        public void NtscLongLine_ShowsInThePositionRegister()
        {
            ChipSet set = new ChipSet(ChipGeneration.Advanced);
            set.Set(AmigaRegister.BEAMCON0, 0);
            set.RunTo(100, 50);
            int first = set.Get(AmigaRegister.VPOSR) & 0x80;
            set.RunTo(101, 50);
            Assert.That(set.Get(AmigaRegister.VPOSR) & 0x80, Is.EqualTo(first ^ 0x80));
        }

        [Test]
        public void OriginalAgnus_HasNoSuchRegisters()
        {
            ChipSet set = new ChipSet();
            set.Set(AmigaRegister.HTOTAL, 0x79);
            set.Set(AmigaRegister.VTOTAL, 0x1F9);
            set.Set(AmigaRegister.BEAMCON0, Multiscan);
            Assert.That(ClocksOfOnePicture(set), Is.EqualTo(313 * 227));
        }

        [Test]
        public void LineNumber_HasElevenBits()
        {
            ChipSet set = Productivity();
            set.Set(AmigaRegister.VTOTAL, 0x7FF);
            set.Set(AmigaRegister.VPOSW, 5);
            while ((set.Agnus.Beam.Line & 0xFF) != 0x30) set.Clock(122);
            Assert.That(set.Get(AmigaRegister.VPOSR) & 7, Is.EqualTo(5));
        }

        // The interrupt comes on the first full line of the blank: line 0, because the blank starts on the last line.
        [Test]
        public void VerticalBlank_StartsAndStopsOnTheProgrammedLines()
        {
            ChipSet set = Productivity();
            set.RunTo(400, 50);
            set.Set(AmigaRegister.INTREQ, 0x0020);
            while (set.Agnus.Beam.Line != 506) set.Clock();
            set.Clock(100);
            Assert.That(set.Get(AmigaRegister.INTREQR) & 0x20, Is.Zero, "last line");
            Assert.That(set.Agnus.Beam.InBlank, Is.False);
            set.RunTo(0, 50);
            Assert.That(set.Get(AmigaRegister.INTREQR) & 0x20, Is.EqualTo(0x20), "line 0");
            set.RunTo(24, 50);
            Assert.That(set.Agnus.Beam.InBlank, Is.True);
            set.RunTo(25, 50);
            Assert.That(set.Agnus.Beam.InBlank, Is.False);
        }

        [Test]
        public void VerticalBlank_ThatStartsAfterLineZero_LeavesTheLinesBeforeItOut()
        {
            ChipSet set = Productivity();
            set.Set(AmigaRegister.VBSTRT, 10);
            set.RunTo(0, 50);
            set.RunTo(5, 50);
            Assert.That(set.Agnus.Beam.InBlank, Is.False);
            set.RunTo(11, 50);
            Assert.That(set.Agnus.Beam.InBlank, Is.True);
        }

        [Test]
        public void Picture_HasTheDotsAndLinesBetweenTheBlanks()
        {
            ChipSet set = Productivity();
            _ = set.WholePicture();
            uint[] picture = set.WholePicture();
            DisplayCapabilitiesOf(set, out int width, out int height, out int x, out int y);
            // 90 clocks of eight dots; lines 25 to 505.
            Assert.That((width, height, x, y), Is.EqualTo((720, 481, 1, 1)));
            Assert.That(picture, Has.Length.EqualTo(720 * 481));
        }

        [Test]
        public void InterlacedPicture_HasTwoRowsForEachLine()
        {
            ChipSet set = Productivity();
            set.Set(AmigaRegister.BPLCON0, 0x0245);
            _ = set.WholePicture();
            _ = set.WholePicture();
            DisplayCapabilitiesOf(set, out int width, out int height, out int x, out int y);
            Assert.That((width, height, x, y), Is.EqualTo((720, 962, 2, 1)));
        }

        // 800 x 300: 154 clocks a line. So few lines are shown twice, as those of a television.
        [Test]
        public void PictureOfFewLines_HasTwoRowsForEachLine()
        {
            ChipSet set = Productivity();
            set.Set(AmigaRegister.HTOTAL, 0x99);
            set.Set(AmigaRegister.VTOTAL, 0x147);
            set.Set(AmigaRegister.VBSTRT, 0x148);
            set.Set(AmigaRegister.VBSTOP, 0x14);
            _ = set.WholePicture();
            _ = set.WholePicture();
            DisplayCapabilitiesOf(set, out int width, out int height, out int x, out int y);
            Assert.That((width, height, x, y), Is.EqualTo((976, 614, 1, 2)));
        }

        [Test]
        public void NtscPicture_Has241Lines()
        {
            ChipSet set = new ChipSet(ChipGeneration.Advanced);
            set.Set(AmigaRegister.BEAMCON0, 0);
            _ = set.WholePicture();
            _ = set.WholePicture();
            DisplayCapabilitiesOf(set, out int width, out int height, out int x, out int y);
            Assert.That((width, height, x, y), Is.EqualTo((DeniseBase.PictureWidth, 482, 1, 1)));
        }

        // The end of a long line has one clock more than a row. Within four pictures the last row gets one.
        [Test]
        public void InterlacedNtscPicture_LeavesTheLastClockOfALongLineOut()
        {
            ChipSet set = new ChipSet(ChipGeneration.Advanced);
            set.Set(AmigaRegister.BEAMCON0, 0);
            set.Set(AmigaRegister.BPLCON0, 0x0204);
            Assert.That(() =>
            {
                for (int i = 0; i < 6; i++) _ = set.WholePicture();
            }, Throws.Nothing);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BackToPal_ThePictureHasItsUsualSize(bool reset)
        {
            ChipSet set = Productivity();
            _ = set.WholePicture();
            _ = set.WholePicture();
            if (reset)
            {
                set.Agnus.Reset();
                set.Denise.Reset();
            }
            set.Set(AmigaRegister.BPLCON0, 0x0200);
            set.Set(AmigaRegister.BEAMCON0, 0x20);
            _ = set.WholePicture();
            uint[] picture = set.WholePicture();
            DisplayCapabilitiesOf(set, out int width, out int height, out int x, out int y);
            Assert.That((width, height, x, y), Is.EqualTo((DeniseBase.PictureWidth, DeniseBase.PictureHeight, 1, 1)));
            Assert.That(picture, Has.Length.EqualTo(width * height));
        }

        // The whole way from memory to the picture: 640 dots of 35 ns, 480 lines, a dot in each corner.
        [Test]
        public void Productivity_ShowsAllItsDots()
        {
            ChipSet set = Productivity();
            Screen(set, fetchMode: 0, modulo1: 0, modulo2: 0);
            set.Poke(Plane, 0x8000);
            set.Poke(Plane + 78, 0x0001);
            set.Poke(Plane + (479 * 80), 0x8000);
            set.Poke(Plane + (479 * 80) + 78, 0x0001);
            uint[] picture = Shown(set);
            int lit = 0;
            for (int i = 0; i < picture.Length; i++) if (picture[i] == White) lit++;
            Assert.That(lit, Is.EqualTo(4));
            // The window starts at dot $53; the picture at $21 * 2, as Lisa counts.
            const int Left = (0x53 - 0x42) * 4;
            Assert.That(picture[Left], Is.EqualTo(White), "top left");
            Assert.That(picture[Left + 639], Is.EqualTo(White), "top right");
            Assert.That(picture[(479 * 720) + Left], Is.EqualTo(White), "bottom left");
            Assert.That(picture[(479 * 720) + Left + 639], Is.EqualTo(White), "bottom right");
        }

        // Only the fixed PAL and NTSC pictures close the window on their last line.
        [Test]
        public void WindowToTheEndOfThePicture_ShowsTheLastLineToo()
        {
            ChipSet set = Productivity();
            Screen(set, fetchMode: 0, modulo1: 0, modulo2: 0);
            // A short picture, whose last line is 505.
            set.Set(AmigaRegister.VPOSW, 0);
            set.Set(AmigaRegister.VBSTRT, 505);
            set.Set(AmigaRegister.DIWSTOP, 0xFFF3);
            set.Set(AmigaRegister.DIWHIGH, 0x0100);
            set.Poke(Plane + (480 * 80), 0x8000);
            Assert.That(Shown(set)[(480 * 720) + ((0x53 - 0x42) * 4)], Is.EqualTo(White));
        }

        // BSCAN2: BPL1MOD leads back to the start of the line, BPL2MOD on to the next.
        [Test]
        public void BitplaneLines_CanBeShownTwice()
        {
            ChipSet set = Productivity();
            Screen(set, fetchMode: 0x4000, modulo1: -80, modulo2: 0);
            set.Poke(Plane, 0xFFFF);
            set.Poke(Plane + 160, 0xFFFF);
            uint[] picture = Shown(set);
            string rows = "";
            for (int row = 0; row < 8; row++) rows += picture[(row * 720) + ((0x53 - 0x42) * 4)] == White ? '1' : '0';
            Assert.That(rows, Is.EqualTo("11001100"));
        }

        // SSCAN2: bit 7 of the position is the switch of one sprite, and no longer a part of its place. The three
        // lines of the sprite are: a dot, nothing, a dot.
        [TestCase(0x8000, 0x80, "110011")]
        [TestCase(0x8000, 0x00, "101000")]
        [TestCase(0x0000, 0x00, "101000")]
        public void SpriteLines_CanBeShownTwice(int fetchMode, int bit7, string expected)
        {
            ChipSet set = Productivity();
            Screen(set, fetchMode, modulo1: 0, modulo2: 0);
            ShowSprite(set, bit7 | 0x40, lines: expected == "110011" ? 6 : 3);
            Assert.That(RowsWithRed(Shown(set), 720, firstRow: 40 - 25, step: 1), Is.EqualTo(expected));
        }

        // Without SSCAN2 the same bit is a part of the place: dot 256 and up of a television line.
        [Test]
        public void SpriteOnTheRightHalf_WithoutDoubling_FetchesEveryLine()
        {
            ChipSet set = new ChipSet(ChipGeneration.Advanced);
            set.Set(AmigaRegister.COLOR00 + (17 * 2), 0xF00);
            set.Set(AmigaRegister.BPLCON0, 0x0201);
            set.Set(AmigaRegister.BPLCON2, 0x0024);
            set.Set(AmigaRegister.BPLCON3, 0x0C02);
            set.SetPointer(AmigaRegister.COP1LCH, 0x1000);
            set.Set(AmigaRegister.DMACON, 0x8280);
            ShowSprite(set, 0x90, lines: 3);
            uint[] picture = Shown(set);
            Assert.That(RowsWithRed(picture, DeniseBase.PictureWidth, firstRow: (40 - DeniseBase.FirstPictureLine) * 2, step: 2), Is.EqualTo("101000"));
        }

        // Sprite 0 from line 40 on. The other seven point at an empty list.
        private static void ShowSprite(ChipSet set, int place, int lines)
        {
            const uint List = 0x20000;
            set.Poke(List, (40 << 8) | place, (40 + lines) << 8, 0x8000, 0, 0, 0, 0x8000, 0, 0, 0);
            int[] pointers = new int[32];
            for (int sprite = 0; sprite < 8; sprite++)
            {
                uint address = sprite == 0 ? List : 0x30000;
                pointers[sprite * 4] = AmigaRegister.SPR0PTH + (sprite * 4);
                pointers[(sprite * 4) + 1] = (int)(address >> 16);
                pointers[(sprite * 4) + 2] = AmigaRegister.SPR0PTH + (sprite * 4) + 2;
                pointers[(sprite * 4) + 3] = (int)(address & 0xFFFF);
            }
            set.Poke(0x1000, AmigaRegister.BPL1PTH, (int)(Plane >> 16), AmigaRegister.BPL1PTH + 2, (int)(Plane & 0xFFFF));
            set.Poke(0x1008, pointers);
            set.Poke(0x1008 + 64, 0xFFFF, 0xFFFE);
            set.Set(AmigaRegister.DMACON, 0x8020);
        }

        private static string RowsWithRed(uint[] picture, int width, int firstRow, int step)
        {
            string rows = "";
            for (int line = 0; line < 6; line++)
            {
                bool red = false;
                for (int dot = 0; dot < width; dot++) red |= picture[((firstRow + (line * step)) * width) + dot] == Red;
                rows += red ? '1' : '0';
            }
            return rows;
        }

        // One plane of 80 bytes a line, with the window and fetch of the system software.
        private static void Screen(ChipSet set, int fetchMode, int modulo1, int modulo2)
        {
            set.Poke(0x1000, AmigaRegister.BPL1PTH, (int)(Plane >> 16), AmigaRegister.BPL1PTH + 2, (int)(Plane & 0xFFFF), 0xFFFF, 0xFFFE);
            set.SetPointer(AmigaRegister.COP1LCH, 0x1000);
            set.Set(AmigaRegister.FMODE, fetchMode);
            set.Set(AmigaRegister.BPLCON0, 0x1241);
            set.Set(AmigaRegister.BPLCON1, 0x0022);
            set.Set(AmigaRegister.BPLCON2, 0x0024);
            set.Set(AmigaRegister.BPL1MOD, modulo1);
            set.Set(AmigaRegister.BPL1MOD + 2, modulo2);
            set.Set(AmigaRegister.DIWSTRT, 0x1953);
            set.Set(AmigaRegister.DIWSTOP, 0xF9F3);
            set.Set(AmigaRegister.DIWHIGH, 0x0100);
            // The first word comes in slot $2B, for a window that starts at dot $53. Ten units of 64 dots.
            set.Set(AmigaRegister.DDFSTRT, 0x26);
            set.Set(AmigaRegister.DDFSTOP, 0x6E);
            set.Set(AmigaRegister.COLOR00, 0x000);
            set.Set(AmigaRegister.COLOR00 + 2, 0xFFF);
            set.Set(AmigaRegister.COLOR00 + (17 * 2), 0xF00);
            set.Set(AmigaRegister.DMACON, 0x8380);
        }

        private static uint[] Shown(ChipSet set)
        {
            _ = set.WholePicture();
            _ = set.WholePicture();
            return set.WholePicture();
        }

        private static void DisplayCapabilitiesOf(ChipSet set, out int width, out int height, out int x, out int y)
        {
            width = set.Denise.Capabilities.Width;
            height = set.Denise.Capabilities.Height;
            x = set.Denise.Capabilities.XFactor;
            y = set.Denise.Capabilities.YFactor;
        }
    }
}
