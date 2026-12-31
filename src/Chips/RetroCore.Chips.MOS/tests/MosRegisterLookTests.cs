//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Chips.MOS.MMU.MOS6510;
using RetroCore.Chips.MOS.Rtc.MSM58321;
using RetroCore.Chips.MOS.Rtc.RP5C01A;
using RetroCore.Chips.MOS.Rtc.RTC72421;
using RetroCore.Chips.MOS.Video.VDC;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The registers of the MOS chips and the clock chips as the chip tools show them. Looking must not change the chip.
    /// </summary>
    [TestFixture]
    public class MosRegisterLookTests
    {
        private static ulong Look(object chip, string register)
        {
            bool found = ChipRegisterInspection.TryResolveRegister(chip, register, out ChipRegisterDescriptor? descriptor);
            Assert.That(found, Is.True, register);
            return ChipRegisterInspection.ReadRegister(chip, descriptor!, 0, live: false);
        }

        /// <summary>
        /// The mask of the interrupt register can be written and not read by a program. The tools show it on its own.
        /// </summary>
        [Test]
        public void Cia_TheInterruptMaskIsShown_AndTheFlagsStay()
        {
            MOS6526 cia = new MOS6526("CIA");
            cia.WriteByte(0x0D, 0x83);
            cia.WriteByte(0x04, 0x02);
            cia.WriteByte(0x05, 0x00);
            cia.WriteByte(0x0E, 0x01);
            for (int i = 0; i < 10; i++) cia.Tick();

            Assert.That(Look(cia, "InterruptMask"), Is.EqualTo(0x03));
            Assert.That(Look(cia, "ICR") & 0x81, Is.EqualTo(0x81));
            Assert.That(Look(cia, "ICR") & 0x81, Is.EqualTo(0x81), "a look leaves the flags");
            Assert.That(cia.ReadByte(0x0D) & 0x81, Is.EqualTo(0x81));
            Assert.That(Look(cia, "ICR"), Is.Zero, "a read clears them");
        }

        /// <summary>
        /// The 8520 has a 24-bit counter where the 6526 has its clock of day. Reading the high byte holds the count, a look
        /// must not.
        /// </summary>
        [Test]
        public void Cia8520_HasItsOwnNames_AndALookDoesNotHoldTheCounter()
        {
            MOS8520 cia = new MOS8520();

            Assert.That(cia.Device, Is.EqualTo(DeviceType.CIA8520));
            Assert.That(ChipRegisterInspection.TryResolveRegister(cia, "TOD10TH", out _), Is.False);
            cia.WriteByte(0x0A, 0);
            cia.WriteByte(0x09, 0);
            cia.WriteByte(0x08, 0);
            Assert.That(Look(cia, "TODHI"), Is.Zero);
            cia.SetTodInput(false);
            cia.SetTodInput(true);
            for (int i = 0; i < 4; i++) cia.Tick();
            Assert.That(cia.ReadByte(0x08), Is.EqualTo(1), "the count went on after the look");
        }

        /// <summary>
        /// The 6510 port shows its direction and data registers.
        /// </summary>
        [Test]
        public void CpuPort_ShowsDirectionAndData()
        {
            Mos6510CpuPort port = new Mos6510CpuPort();
            port.WriteByte(0, 0x2F);
            port.WriteByte(1, 0x37);

            Assert.That(Look(port, "Direction"), Is.EqualTo(0x2F));
            Assert.That(Look(port, "Data") & 0x07, Is.EqualTo(0x07));
        }

        /// <summary>
        /// Every internal register of the 8563 shows, whichever the program has picked, and the picked one stays.
        /// </summary>
        [Test]
        public void Vdc_InternalRegistersShow_AndThePickedOneStays()
        {
            MOS8563 vdc = new MOS8563(0xD600);
            vdc.Write(0xD600, 1);
            vdc.Write(0xD601, 64);
            vdc.Write(0xD600, 6);
            vdc.Write(0xD601, 20);

            Assert.That(Look(vdc, "HD"), Is.EqualTo(64));
            Assert.That(Look(vdc, "Data"), Is.EqualTo(20));
            Assert.That(((IIndirectRegisterFile)vdc).PeekIndirectRegister(0, 64), Is.Zero);
        }

        /// <summary>
        /// All pages of the RP5C01A show, whatever page is chosen, and digits written to a stopped clock are not lost.
        /// </summary>
        [Test]
        public void Rp5C01A_EveryPageShows_AndWrittenDigitsStay()
        {
            DateTime now = new DateTime(2026, 12, 31, 17, 48, 39);
            RP5C01A clock = new RP5C01A(() => now);
            clock.Write(0xD, 0x9);
            clock.Write(0xA, 1);
            clock.Write(0xD, 0xA);
            clock.Write(0x3, 7);
            clock.Write(0xD, 0x0);
            clock.Write(0x0, 5);

            Assert.That(Look(clock, "Hours24"), Is.EqualTo(1));
            Assert.That(Look(clock, "Memory23"), Is.EqualTo(7));
            Assert.That(Look(clock, "TimeSeconds1"), Is.EqualTo(5));
            Assert.That(Look(clock, "TimeMinutes10"), Is.EqualTo(4));
            Assert.That(Look(clock, "Mode"), Is.Zero, "the page the program chose");
            Assert.That(clock.Read(0), Is.EqualTo(5));
        }

        /// <summary>
        /// The digits of the RTC-72421 show the time now. Under HOLD they show what is held.
        /// </summary>
        [Test]
        public void Rtc72421_TheTimeShows_AndHoldIsKept()
        {
            DateTime now = new DateTime(2026, 12, 31, 17, 48, 39);
            RTC72421 clock = new RTC72421(() => now, "RTC");
            clock.Write(0xF, 0x4);

            Assert.That(Look(clock, "S1"), Is.EqualTo(9));
            now = now.AddSeconds(2);
            Assert.That(Look(clock, "S1"), Is.EqualTo(1));
            clock.Write(0xD, 0x1);
            now = now.AddSeconds(5);
            Assert.That(Look(clock, "S1"), Is.EqualTo(1), "HOLD");
            Assert.That(Look(clock, "CD") & 1, Is.EqualTo(1));
            Assert.That(clock.Read(0), Is.EqualTo(1));
        }

        /// <summary>
        /// The MSM58321 shows its sixteen registers by name.
        /// </summary>
        [Test]
        public void Msm58321_ShowsItsRegisters()
        {
            IReadOnlyList<ChipRegisterDescriptor> registers = ChipRegisterInspection.DescribeRegistersOfType(typeof(MSM58321));

            Assert.That(registers, Has.Count.EqualTo(16));
            Assert.That(registers[5].Name, Is.EqualTo("H10"));
        }
    }
}
