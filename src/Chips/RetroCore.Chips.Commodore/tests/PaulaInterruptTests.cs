//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// Interrupt requests, enables and levels: Amiga Hardware Reference Manual, chapter 7, table 7-4.
    /// </summary>
    [TestFixture]
    public class PaulaInterruptTests
    {
        [TestCase(0, 1)]
        [TestCase(1, 1)]
        [TestCase(2, 1)]
        [TestCase(3, 2)]
        [TestCase(4, 3)]
        [TestCase(5, 3)]
        [TestCase(6, 3)]
        [TestCase(7, 4)]
        [TestCase(8, 4)]
        [TestCase(9, 4)]
        [TestCase(10, 4)]
        [TestCase(11, 5)]
        [TestCase(12, 5)]
        [TestCase(13, 6)]
        public void EachRequest_HasItsLevel_WhenItAndTheMasterAreEnabled(int bit, int level)
        {
            ChipSet set = new ChipSet();
            set.Set(AmigaRegister.INTREQ, 0x8000 | (1 << bit));
            Assert.That(set.Paula.InterruptLevel, Is.Zero, "not enabled");
            set.Set(AmigaRegister.INTENA, 0x8000 | (1 << bit));
            Assert.That(set.Paula.InterruptLevel, Is.Zero, "master off");
            set.Set(AmigaRegister.INTENA, 0xC000);
            Assert.That(set.Paula.InterruptLevel, Is.EqualTo(level));
            set.Set(AmigaRegister.INTREQ, 1 << bit);
            Assert.That(set.Paula.InterruptLevel, Is.Zero, "request cleared");
        }

        [Test]
        public void HeldLine_AsksAgainAfterAClear_UntilItIsLetGo()
        {
            ChipSet set = new ChipSet();
            List<int> levels = new List<int>();
            set.Paula.OnInterruptLevelChanged += levels.Add;
            set.Set(AmigaRegister.INTENA, 0xC008);
            set.Paula.SetPortsLine(true);
            set.Set(AmigaRegister.INTREQ, 0x0008);
            Assert.That(set.Get(AmigaRegister.INTREQR), Is.EqualTo(8));
            set.Paula.SetPortsLine(false);
            Assert.That(set.Get(AmigaRegister.INTREQR), Is.EqualTo(8), "the request stays after the line is let go");
            set.Set(AmigaRegister.INTREQ, 0x0008);
            Assert.That(levels, Is.EqualTo(new[] { 2, 0 }));
        }

        [Test]
        public void VerticalBlank_IsAskedForOnceInEachPicture()
        {
            ChipSet set = new ChipSet();
            set.RunTo(100, 0);
            set.Set(AmigaRegister.INTREQ, 0x7FFF);
            // The strobe is in slot 3, and the request shows one clock later. A program that waits for line 0
            // needs the time between count 2 and count 5 to see it before the interrupt comes.
            set.RunTo(0, 3);
            Assert.That(set.Get(AmigaRegister.INTREQR), Is.Zero);
            set.Clock();
            Assert.That(set.Get(AmigaRegister.INTREQR), Is.EqualTo(0x20));
            Assert.That(set.Get(AmigaRegister.VHPOSR), Is.EqualTo(0x0005));
            set.Set(AmigaRegister.INTREQ, 0x20);
            set.RunTo(312, 0);
            Assert.That(set.Get(AmigaRegister.INTREQR), Is.Zero);
        }

        [Test]
        public void SerialPort_TakesTenBitsForAByte()
        {
            ChipSet set = new ChipSet();
            set.Set(AmigaRegister.SERPER, 99);
            set.Set(AmigaRegister.SERDAT, 0x141);
            set.Clock();
            Assert.That(set.Get(AmigaRegister.SERDATR) & 0x3000, Is.EqualTo(0x2000), "buffer empty, shift register busy");
            set.Clock(999);
            Assert.That(set.Get(AmigaRegister.SERDATR) & 0x3000, Is.EqualTo(0x2000));
            set.Clock();
            Assert.That(set.Get(AmigaRegister.SERDATR) & 0x3000, Is.EqualTo(0x3000));
        }

        [Test]
        public void PotPins_ReadHigh_UnlessDrivenLow()
        {
            ChipSet set = new ChipSet();
            Assert.That(set.Get(AmigaRegister.POTGOR), Is.EqualTo(0x5500));
            set.Set(AmigaRegister.POTGO, 0x0800);
            Assert.That(set.Get(AmigaRegister.POTGOR), Is.EqualTo(0x5100));
        }
    }
}
