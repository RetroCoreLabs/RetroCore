//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The framebuffer card: its registers, video memory and FCode PROM in one SBus slot.
    /// </summary>
    [TestFixture]
    public class SunSbusFramebufferTests
    {
        private const uint Slot = 0x3000_0000;

        [Test]
        public void CgSix_PutsItsPartsAtTheOffsetsOfTheTurboGxPlusFCode()
        {
            SunSbusFramebuffer card = NewTurboGxPlus();
            card.FitProm(NewProm(), "test image");

            Assert.That(card.Prom!.StartAddress, Is.EqualTo(Slot), "FCode PROM at card offset 0");
            Assert.That(card.Prom.EndAddress, Is.EqualTo(Slot + 0x7FFFu), "/prom 8000");
            Assert.That(card.Registers.StartAddress, Is.EqualTo(Slot + 0x20_0000u), "dac-map");
            Assert.That(card.Registers.IsMappedAddress(Slot + 0x30_0000u), Is.True, "fhc-thc-map");
            Assert.That(card.Registers.IsMappedAddress(Slot + 0x70_0000u), Is.True, "fbc-map");
            Assert.That(card.VideoMemory.StartAddress, Is.EqualTo(Slot + 0x80_0000u), "fb-map");
        }

        [Test]
        public void CgThree_PutsItsPartsAtTheOffsetsOfTheDataSheet()
        {
            SunSbusFramebuffer card = SunSbusFramebuffer.CreateCgThree(Slot, "cgthree", SunSbusFramebuffer.CgThreePromSize);
            Assert.That(card.NeedsProm, Is.True);
            card.FitProm(new byte[SunSbusFramebuffer.CgThreePromSize], "test image");

            Assert.That(card.Prom!.StartAddress, Is.EqualTo(Slot));
            Assert.That(card.Prom.EndAddress, Is.EqualTo(Slot + 0x7FFu));
            Assert.That(card.Registers.StartAddress, Is.EqualTo(Slot + 0x40_0000u), "video registers");
            Assert.That(card.VideoMemory.StartAddress, Is.EqualTo(Slot + 0x80_0000u), "video RAM");
        }

        [Test]
        public void NoTwoPartsOfTheCard_AnswerAtTheSameAddress()
        {
            SunSbusFramebuffer card = NewTurboGxPlus();
            card.FitProm(NewProm(), "test image");

            Assert.That(card.Registers.IsMappedAddress(card.Prom!.StartAddress), Is.False);
            Assert.That(card.Registers.IsMappedAddress(card.Prom.EndAddress), Is.False);
            Assert.That(card.Registers.IsMappedAddress(card.VideoMemory.StartAddress), Is.False);
        }

        [Test]
        public void Prom_ReadsTheImage_AndCannotBeWritten()
        {
            SunSbusFramebuffer card = NewTurboGxPlus();
            card.FitProm(NewProm(), "test image");

            card.Prom!.WriteByte(Slot, 0x55);

            Assert.That(card.Prom.ReadByte(Slot), Is.EqualTo(0xFD));
            Assert.That(card.Prom.ReadByte(Slot + 0x7FFF), Is.EqualTo(0x5A));
        }

        [Test]
        public void Prom_OfTheWrongSize_IsRefused_AndTheCardStillNeedsOne()
        {
            SunSbusFramebuffer card = NewTurboGxPlus();

            Assert.Throws<InvalidDataException>(() => card.FitProm(new byte[0x4000], "short image"));
            Assert.That(card.NeedsProm, Is.True);
            Assert.That(card.Prom, Is.Null);
        }

        [Test]
        public void GxOnTheBoard_TakesNoProm()
        {
            SunSbusFramebuffer onBoard = SunSbusFramebuffer.CreateCgSix(Slot, "cgsix (on board)", promSize: 0);

            Assert.That(onBoard.NeedsProm, Is.False);
            Assert.Throws<InvalidOperationException>(() => onBoard.FitProm(NewProm(), "test image"));
        }

        [Test]
        public void OneTick_IsOneNewFrame_AndResetTakesItBack()
        {
            SunSbusFramebuffer card = NewTurboGxPlus();
            card.Clock(new SchedulerTick());
            Assert.That(card.Chip.HasNewFrame, Is.True);

            card.Clock(new SchedulerTick());
            card.Reset();
            Assert.That(card.Chip.HasNewFrame, Is.False);
        }

        private static SunSbusFramebuffer NewTurboGxPlus()
        {
            return SunSbusFramebuffer.CreateCgSix(Slot, "cgsix", SunSbusFramebuffer.TurboGxPlusPromSize);
        }

        private static byte[] NewProm()
        {
            byte[] image = new byte[SunSbusFramebuffer.TurboGxPlusPromSize];
            image[0] = 0xFD;
            image[^1] = 0x5A;
            return image;
        }
    }
}
