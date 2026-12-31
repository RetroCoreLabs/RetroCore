//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.Commodore.Bus;
using RetroCore.Chips.Commodore.Denise;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// Bitplanes from memory to dots, with the manual's normal values: window $2C81 to $2CC1, fetch
    /// $38 to $D0 (low resolution) or $3C to $D4 (high resolution). Amiga Hardware Reference Manual,
    /// chapter 3.
    /// </summary>
    [TestFixture(ChipGeneration.Original)]
    [TestFixture(ChipGeneration.Enhanced)]
    [TestFixture(ChipGeneration.Advanced)]
    public class BitplaneTests
    {
        // The same picture is asked of all three chip sets.
        private readonly ChipGeneration _chips;

        public BitplaneTests(ChipGeneration chips)
        {
            _chips = chips;
        }

        private const uint Plane1 = 0x10000;
        private const uint Plane2 = 0x18000;
        private const uint Black = 0xFF000000;
        private const uint White = 0xFFFFFFFF;
        private const uint Red = 0xFFFF0000;
        private const uint Blue = 0xFF0000FF;

        // The pointers are not put back by the chip, so a small copper list does it, as programs do.
        private ChipSet Display(int control, bool high = false)
        {
            ChipSet set = new ChipSet(_chips);
            int[] list = new int[(6 * 4) + 2];
            for (int plane = 0; plane < 6; plane++)
            {
                uint address = plane == 0 ? Plane1 : plane == 1 ? Plane2 : 0x20000 + ((uint)plane * 0x4000);
                list[plane * 4] = AmigaRegister.BPL1PTH + (plane * 4);
                list[(plane * 4) + 1] = (int)(address >> 16);
                list[(plane * 4) + 2] = AmigaRegister.BPL1PTH + (plane * 4) + 2;
                list[(plane * 4) + 3] = (int)(address & 0xFFFF);
            }
            list[^2] = 0xFFFF;
            list[^1] = 0xFFFE;
            set.Poke(0x1000, list);
            set.SetPointer(AmigaRegister.COP1LCH, 0x1000);
            set.Set(AmigaRegister.BPLCON0, control);
            set.Set(AmigaRegister.DIWSTRT, 0x2C81);
            set.Set(AmigaRegister.DIWSTOP, 0x2CC1);
            set.Set(AmigaRegister.DDFSTRT, high ? 0x3C : 0x38);
            set.Set(AmigaRegister.DDFSTOP, high ? 0xD4 : 0xD0);
            set.Set(AmigaRegister.COLOR00, 0x000);
            set.Set(AmigaRegister.COLOR00 + 2, 0xFFF);
            set.Set(AmigaRegister.COLOR00 + 4, 0xF00);
            set.Set(AmigaRegister.COLOR00 + 6, 0x00F);
            set.Set(AmigaRegister.DMACON, 0x8380);
            return set;
        }

        [Test]
        public void LowResolution_FirstBitIsTheFirstDotOfTheWindow()
        {
            ChipSet set = Display(0x2200);
            // Line 0: a dot at each end of the 320. Line 1: colours 1, 2 and 3 side by side.
            set.Poke(Plane1, 0x8000);
            set.Poke(Plane1 + 38, 0x0001);
            set.Poke(Plane1 + 40, 0xA000);
            set.Poke(Plane2 + 40, 0x6000);
            uint[] picture = set.WholePicture();
            Assert.Multiple(() =>
            {
                Assert.That(ChipSet.Dot(picture, 0x2C, 0x80), Is.EqualTo(Black));
                Assert.That(ChipSet.Dot(picture, 0x2C, 0x81), Is.EqualTo(White));
                Assert.That(ChipSet.Dot(picture, 0x2C, 0x81, 1), Is.EqualTo(White));
                Assert.That(ChipSet.Dot(picture, 0x2C, 0x82), Is.EqualTo(Black));
                Assert.That(ChipSet.Dot(picture, 0x2C, 0x81 + 319), Is.EqualTo(White));
                Assert.That(ChipSet.Dot(picture, 0x2D, 0x81), Is.EqualTo(White));
                Assert.That(ChipSet.Dot(picture, 0x2D, 0x82), Is.EqualTo(Red));
                Assert.That(ChipSet.Dot(picture, 0x2D, 0x83), Is.EqualTo(Blue));
            });
            Assert.That(CountLit(picture), Is.EqualTo(5 * 4), "five dots, each two wide and two high, and nothing else");
        }

        [Test]
        public void HighResolution_Has640Dots()
        {
            ChipSet set = Display(0x9200, high: true);
            set.Poke(Plane1, 0x4000);
            set.Poke(Plane1 + 78, 0x0001);
            uint[] picture = set.WholePicture();
            Assert.Multiple(() =>
            {
                Assert.That(ChipSet.Dot(picture, 0x2C, 0x81, 0), Is.EqualTo(Black));
                Assert.That(ChipSet.Dot(picture, 0x2C, 0x81, 1), Is.EqualTo(White));
                Assert.That(ChipSet.Dot(picture, 0x2C, 0x81 + 319, 0), Is.EqualTo(Black));
                Assert.That(ChipSet.Dot(picture, 0x2C, 0x81 + 319, 1), Is.EqualTo(White));
            });
            Assert.That(CountLit(picture), Is.EqualTo(4));
        }

        [Test]
        public void Window_CutsThePicture()
        {
            ChipSet set = Display(0x1200);
            Array.Fill(set.Ram, (byte)0xFF, (int)Plane1, 40 * 256);
            set.Set(AmigaRegister.DIWSTRT, 0x3C91);
            set.Set(AmigaRegister.DIWSTOP, 0xF4B1);
            uint[] picture = set.WholePicture();
            Assert.That(CountLit(picture), Is.EqualTo((0x1B1 - 0x91) * 2 * (0xF4 - 0x3C) * 2));
            Assert.That(ChipSet.Dot(picture, 0x3C, 0x90), Is.EqualTo(Black));
            Assert.That(ChipSet.Dot(picture, 0x3C, 0x91), Is.EqualTo(White));
        }

        [Test]
        public void WindowThatStartsInTheBlank_ShowsPlanesFromLine26()
        {
            // The window of Kickstart 1.3's own screen: line 5 to line $140, which no picture has.
            ChipSet set = Display(0x1200);
            Array.Fill(set.Ram, (byte)0xFF, (int)Plane1, 40 * 288);
            set.Set(AmigaRegister.DIWSTRT, 0x0581);
            set.Set(AmigaRegister.DIWSTOP, 0x40C1);
            uint[] picture = set.WholePicture();
            Assert.That(CountLit(picture), Is.EqualTo(320 * 2 * (312 - 26) * 2));
            // One word a slot: a fetch in the blank would have used up part of the filled memory.
            Assert.That(ChipSet.Dot(picture, 311, 0x81), Is.EqualTo(White));
        }

        [Test]
        public void StopInTheMiddleOfAUnit_LetsOneMoreUnitFollow()
        {
            // $38 to $D4 is 19 and a half units: the one that is running, then one more, gives 21 words.
            ChipSet set = Display(0x1200);
            set.Set(AmigaRegister.DDFSTOP, 0xD4);
            set.Poke(Plane1 + 42, 0x8000);
            uint[] picture = set.WholePicture();
            Assert.That(ChipSet.Dot(picture, 0x2D, 0x81), Is.EqualTo(White));
            Assert.That(CountLit(picture), Is.EqualTo(4));
        }

        [Test]
        public void Scroll_MovesOddAndEvenPlanesApart()
        {
            ChipSet set = Display(0x2200);
            set.Set(AmigaRegister.BPLCON1, 0x0053);
            set.Poke(Plane1, 0x8000);
            set.Poke(Plane2, 0x8000);
            uint[] picture = set.WholePicture();
            Assert.That(ChipSet.Dot(picture, 0x2C, 0x81 + 3), Is.EqualTo(White));
            Assert.That(ChipSet.Dot(picture, 0x2C, 0x81 + 5), Is.EqualTo(Red));
            Assert.That(CountLit(picture), Is.EqualTo(8));
        }

        [Test]
        public void Modulo_IsAddedAfterEachLine()
        {
            ChipSet set = Display(0x1200);
            set.Set(AmigaRegister.BPL1MOD, 10);
            set.Poke(Plane1 + 50, 0x8000);
            uint[] picture = set.WholePicture();
            Assert.That(ChipSet.Dot(picture, 0x2D, 0x81), Is.EqualTo(White));
            Assert.That(CountLit(picture), Is.EqualTo(4));
        }

        [Test]
        public void HalfBright_ShowsTheColourAtHalf()
        {
            ChipSet set = Display(0x6200);
            set.Poke(Plane1, 0x8000);
            set.Poke(0x20000 + (5 * 0x4000), 0x8000);
            Assert.That(ChipSet.Dot(set.WholePicture(), 0x2C, 0x81), Is.EqualTo(_chips == ChipGeneration.Advanced ? 0xFF7F7F7F : 0xFF777777), "4 or 8 bits for each part");
        }

        [Test]
        public void HoldAndModify_ChangesOnePartOfTheDotBefore()
        {
            ChipSet set = Display(0x6A00);
            // Dot 1: colour 1. Dot 2: blue = 0. Dot 3: red = 1.
            set.Poke(Plane1, 0xA000);
            set.Poke(0x20000 + (4 * 0x4000), 0x4000);
            set.Poke(0x20000 + (5 * 0x4000), 0x2000);
            uint[] picture = set.WholePicture();
            Assert.That(ChipSet.Dot(picture, 0x2C, 0x81), Is.EqualTo(White));
            Assert.That(ChipSet.Dot(picture, 0x2C, 0x82), Is.EqualTo(0xFFFFFF00));
            Assert.That(ChipSet.Dot(picture, 0x2C, 0x83), Is.EqualTo(0xFF11FF00));
        }

        [TestCase(0x0000, 0xFFFFFFFF)]
        [TestCase(0x0040, 0xFF00FF00)]
        public void DualPlayfield_ShowsTheOneInFront(int control2, uint expected)
        {
            ChipSet set = Display(0x2600);
            set.Set(AmigaRegister.BPLCON2, control2);
            set.Set(AmigaRegister.COLOR00 + 18, 0x0F0);
            set.Poke(Plane1, 0x8000);
            set.Poke(Plane2, 0xC000);
            uint[] picture = set.WholePicture();
            Assert.That(ChipSet.Dot(picture, 0x2C, 0x81), Is.EqualTo(expected));
            Assert.That(ChipSet.Dot(picture, 0x2C, 0x82), Is.EqualTo(0xFF00FF00));
        }

        // Manual, chapter 6: up to four low resolution planes the processor loses only the plane's own
        // slots, all odd; four high resolution planes leave it nothing inside the fetch.
        [TestCase(0x4200, 0x38, 0xD0, 80 + 4)]
        [TestCase(0x6200, 0x38, 0xD0, 120 + 4)]
        [TestCase(0xC200, 0x3C, 0xD4, 160 + 4)]
        public void Fetches_TakeTheirSlots(int control, int start, int stop, int expected)
        {
            ChipSet set = Display(control);
            set.Set(AmigaRegister.DDFSTRT, start);
            set.Set(AmigaRegister.DDFSTOP, stop);
            set.RunTo(100, 2);
            int lost = 0;
            for (int i = 0; i < 227; i++)
            {
                set.Clock();
                if (!set.Agnus.TryTakeSlot()) lost++;
            }
            Assert.That(lost, Is.EqualTo(expected));
        }

        // A word that is left in the data register of plane 2 from an earlier screen with more planes.
        [Test]
        public void PlaneThatIsSwitchedOff_IsNotSeen()
        {
            ChipSet set = Display(0x1200);
            set.Set(AmigaRegister.BPL1DAT + 2, 0xFFFF);
            Assert.That(CountLit(set.WholePicture()), Is.Zero);
        }

        private int CountLit(uint[] picture)
        {
            int lit = 0;
            for (int i = 0; i < Denise8362.PictureWidth * Denise8362.PictureHeight; i++)
            {
                if (picture[i] != Black) lit++;
            }
            return lit;
        }
    }
}
