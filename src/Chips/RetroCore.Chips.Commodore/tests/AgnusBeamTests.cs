//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// Beam counters: Amiga Hardware Reference Manual, chapter 2, "Horizontal Beam Position" and
    /// "Vertical Beam Position" (PAL: 227 colour clocks a line, 312 or 313 lines).
    /// </summary>
    [TestFixture]
    public class AgnusBeamTests
    {
        [TestCase(true, 313)]
        [TestCase(false, 312)]
        public void PictureLength_FollowsTheLongFrameBit(bool longFrame, int lines)
        {
            ChipSet set = new ChipSet();
            set.Set(AmigaRegister.VPOSW, longFrame ? 0x8000 : 0);
            set.RunTo(0, 2);
            int clocks = 0;
            do
            {
                set.Clock();
                clocks++;
            }
            while (!set.Agnus.Beam.FrameStarted);
            Assert.That(clocks, Is.EqualTo(lines * 227));
        }

        [Test]
        public void LineNumber_StepsAtCountTwo()
        {
            ChipSet set = new ChipSet();
            // The register shows the count of the next slot.
            set.RunTo(100, 225);
            Assert.That(set.Get(AmigaRegister.VHPOSR), Is.EqualTo(0x64E2));
            set.Clock();
            Assert.That(set.Get(AmigaRegister.VHPOSR), Is.EqualTo(0x6400));
            set.Clock();
            Assert.That(set.Get(AmigaRegister.VHPOSR), Is.EqualTo(0x6401));
            set.Clock();
            Assert.That(set.Get(AmigaRegister.VHPOSR), Is.EqualTo(0x6502));
        }

        [Test]
        public void BothPositionRegisters_GoToLineZeroOnTheSameClock()
        {
            ChipSet set = new ChipSet();
            set.RunTo(312, 0);
            Assert.That(set.Get(AmigaRegister.VPOSR) & 1, Is.EqualTo(1));
            Assert.That(set.Get(AmigaRegister.VHPOSR), Is.EqualTo(0x3801));
            set.Clock();
            Assert.That(set.Get(AmigaRegister.VPOSR) & 1, Is.Zero);
            Assert.That(set.Get(AmigaRegister.VHPOSR), Is.EqualTo(0x0002));
        }

        [Test]
        public void VerticalPositionRegister_ShowsLineBit8AndLongFrame()
        {
            ChipSet set = new ChipSet();
            set.RunTo(300, 10);
            Assert.That(set.Get(AmigaRegister.VPOSR), Is.EqualTo(0x8001));
            Assert.That(set.Get(AmigaRegister.VHPOSR) >> 8, Is.EqualTo(300 - 256));
        }

        [Test]
        public void Interlace_MakesPicturesTakeTurns()
        {
            ChipSet set = new ChipSet();
            set.Set(AmigaRegister.BPLCON0, 4);
            set.RunTo(0, 5);
            bool first = set.Agnus.Beam.LongFrame;
            set.RunTo(0, 5);
            Assert.That(set.Agnus.Beam.LongFrame, Is.Not.EqualTo(first));
        }

        // BPLCON0 bit 1 takes the sync from outside (manual, chapter 3, "Using an External Video Source").
        // Kickstart finds a genlock with it: a beam that goes on has one.
        [Test]
        public void SyncFromOutside_WithNothingConnected_StopsTheBeamAtTheEndOfTheLine()
        {
            ChipSet set = new ChipSet();
            set.RunTo(100, 50);
            set.Set(AmigaRegister.BPLCON0, 2);
            set.Clock(500);
            int position = set.Get(AmigaRegister.VHPOSR);
            Assert.That(position, Is.EqualTo(0x6400));
            set.Clock(500);
            Assert.That(set.Get(AmigaRegister.VHPOSR), Is.EqualTo(position));

            set.Set(AmigaRegister.BPLCON0, 0);
            set.Clock();
            Assert.That(set.Get(AmigaRegister.VHPOSR), Is.EqualTo(0x6502));
        }

        [Test]
        public void SyncFromOutside_WithNothingConnected_LeavesAllSlotsToTheProcessor()
        {
            ChipSet set = new ChipSet();
            // A copper list that would go on for a long time.
            for (uint at = 0x1000; at < 0x3000; at += 4) set.Poke(at, 0x01FE, 0x0000);
            set.SetPointer(AmigaRegister.COP1LCH, 0x1000);
            set.Set(AmigaRegister.COPJMP1, 0);
            set.Set(AmigaRegister.DMACON, 0x83A0);
            set.Set(AmigaRegister.BPLCON0, 2);
            set.Clock(300);
            for (int i = 0; i < 300; i++)
            {
                set.Clock();
                Assert.That(set.Agnus.TryTakeSlot(), Is.True);
            }
        }

        [Test]
        public void DmaControl_Bit15SetsOrClears()
        {
            ChipSet set = new ChipSet();
            set.Set(AmigaRegister.DMACON, 0x83C0);
            Assert.That(set.Get(AmigaRegister.DMACONR) & 0x7FF, Is.EqualTo(0x3C0));
            set.Set(AmigaRegister.DMACON, 0x0100);
            Assert.That(set.Get(AmigaRegister.DMACONR) & 0x7FF, Is.EqualTo(0x2C0));
        }

        [Test]
        public void Processor_LosesTheFourRefreshSlotsOnly_WhenNothingRuns()
        {
            ChipSet set = new ChipSet();
            set.RunTo(50, 2);
            int lost = 0;
            for (int i = 0; i < 227; i++)
            {
                set.Clock();
                if (!set.Agnus.TryTakeSlot()) lost++;
            }
            Assert.That(lost, Is.EqualTo(4));
        }
    }
}
