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
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// The registers of the custom chips as the chip tools show them. Most can only be written by a program; the tools
    /// show what the chip holds, and looking must not change the machine.
    /// </summary>
    [TestFixture]
    public class AmigaRegisterLookTests
    {
        private static ulong Look(object chip, string register)
        {
            bool found = ChipRegisterInspection.TryResolveRegister(chip, register, out ChipRegisterDescriptor? descriptor);
            Assert.That(found, Is.True, register);
            return ChipRegisterInspection.ReadRegister(chip, descriptor!, 0, live: false);
        }

        /// <summary>
        /// Every word that a program writes comes back on the tools. The values have only bits that the chip keeps.
        /// </summary>
        [TestCase(false, "Agnus", "COPCON", AmigaRegister.COPCON, 0x0002)]
        [TestCase(false, "Agnus", "BLTCON0", AmigaRegister.BLTCON0, 0x1234)]
        [TestCase(false, "Agnus", "BLTCON1", AmigaRegister.BLTCON1, 0x5678)]
        [TestCase(false, "Agnus", "BLTAFWM", AmigaRegister.BLTAFWM, 0x0FF1)]
        [TestCase(false, "Agnus", "BLTALWM", AmigaRegister.BLTALWM, 0x0FF2)]
        [TestCase(false, "Agnus", "BLTAMOD", AmigaRegister.BLTAMOD, 0xFFF0)]
        [TestCase(false, "Agnus", "BLTBMOD", AmigaRegister.BLTBMOD, 0x0012)]
        [TestCase(false, "Agnus", "BLTCMOD", AmigaRegister.BLTCMOD, 0x0014)]
        [TestCase(false, "Agnus", "BLTDMOD", AmigaRegister.BLTDMOD, 0x0016)]
        [TestCase(false, "Agnus", "BLTADAT", AmigaRegister.BLTADAT, 0xA001)]
        [TestCase(false, "Agnus", "BLTBDAT", AmigaRegister.BLTBDAT, 0xB002)]
        [TestCase(false, "Agnus", "BLTCDAT", AmigaRegister.BLTCDAT, 0xC003)]
        [TestCase(false, "Agnus", "DIWSTRT", AmigaRegister.DIWSTRT, 0x2C81)]
        [TestCase(false, "Agnus", "DIWSTOP", AmigaRegister.DIWSTOP, 0x2CC1)]
        [TestCase(false, "Agnus", "DDFSTRT", AmigaRegister.DDFSTRT, 0x0038)]
        [TestCase(false, "Agnus", "DDFSTOP", AmigaRegister.DDFSTOP, 0x00D0)]
        [TestCase(false, "Agnus", "BPLCON0", AmigaRegister.BPLCON0, 0x5204)]
        [TestCase(false, "Agnus", "BPL1MOD", AmigaRegister.BPL1MOD, 0xFFD8)]
        [TestCase(false, "Agnus", "BPL2MOD", AmigaRegister.BPL2MOD, 0x0028)]
        [TestCase(true, "Agnus", "DIWHIGH", AmigaRegister.DIWHIGH, 0x2101)]
        [TestCase(true, "Agnus", "HTOTAL", AmigaRegister.HTOTAL, 0x0071)]
        [TestCase(true, "Agnus", "VTOTAL", AmigaRegister.VTOTAL, 0x020C)]
        [TestCase(true, "Agnus", "VBSTRT", AmigaRegister.VBSTRT, 0x0201)]
        [TestCase(true, "Agnus", "VBSTOP", AmigaRegister.VBSTOP, 0x001C)]
        [TestCase(true, "Agnus", "BEAMCON0", AmigaRegister.BEAMCON0, 0x1880)]
        [TestCase(true, "Agnus", "FMODE", AmigaRegister.FMODE, 0xC00F)]
        [TestCase(false, "Denise", "DIWSTRT", AmigaRegister.DIWSTRT, 0x2C81)]
        [TestCase(false, "Denise", "DIWSTOP", AmigaRegister.DIWSTOP, 0x2CC1)]
        [TestCase(false, "Denise", "CLXCON", AmigaRegister.CLXCON, 0xF3C5)]
        [TestCase(false, "Denise", "BPLCON0", AmigaRegister.BPLCON0, 0x5204)]
        [TestCase(false, "Denise", "BPLCON1", AmigaRegister.BPLCON1, 0x0042)]
        [TestCase(false, "Denise", "BPLCON2", AmigaRegister.BPLCON2, 0x0024)]
        [TestCase(false, "Denise", "BPL1DAT", AmigaRegister.BPL1DAT, 0x8001)]
        [TestCase(false, "Denise", "BPL6DAT", AmigaRegister.BPL6DAT, 0x8006)]
        [TestCase(false, "Denise", "SPR0POS", AmigaRegister.SPR0POS, 0x5A40)]
        [TestCase(false, "Denise", "SPR1CTL", AmigaRegister.SPR0POS + 0xA, 0x6A87)]
        [TestCase(false, "Denise", "SPR7DATA", AmigaRegister.SPR0POS + 0x3C, 0x7004)]
        [TestCase(false, "Denise", "SPR7DATB", AmigaRegister.SPR7DATB, 0x7006)]
        [TestCase(false, "Denise", "COLOR01", AmigaRegister.COLOR00 + 2, 0x0ABC)]
        [TestCase(false, "Denise", "COLOR31", AmigaRegister.COLOR31, 0x0123)]
        [TestCase(true, "Denise", "BPLCON0", AmigaRegister.BPLCON0, 0x0211)]
        [TestCase(true, "Denise", "BPLCON1", AmigaRegister.BPLCON1, 0x5342)]
        [TestCase(true, "Denise", "BPLCON3", AmigaRegister.BPLCON3, 0x0C00)]
        [TestCase(true, "Denise", "BPLCON4", AmigaRegister.BPLCON4, 0x3321)]
        [TestCase(true, "Denise", "CLXCON2", AmigaRegister.CLXCON2, 0x00C1)]
        [TestCase(true, "Denise", "HBSTRT", AmigaRegister.HBSTRT, 0x0008)]
        [TestCase(true, "Denise", "HBSTOP", AmigaRegister.HBSTOP, 0x001E)]
        [TestCase(true, "Denise", "DIWHIGH", AmigaRegister.DIWHIGH, 0x2101)]
        [TestCase(true, "Denise", "FMODE", AmigaRegister.FMODE, 0xC00F)]
        [TestCase(true, "Denise", "BPL1DAT", AmigaRegister.BPL1DAT, 0x8001)]
        [TestCase(true, "Denise", "BPL8DAT", AmigaRegister.BPL8DAT, 0x8008)]
        [TestCase(true, "Denise", "SPR7DATA", AmigaRegister.SPR0POS + 0x3C, 0x7004)]
        [TestCase(true, "Denise", "COLOR01", AmigaRegister.COLOR00 + 2, 0x0ABC)]
        [TestCase(false, "Paula", "DSKLEN", AmigaRegister.DSKLEN, 0x5234)]
        [TestCase(false, "Paula", "SERPER", AmigaRegister.SERPER, 0x8170)]
        [TestCase(false, "Paula", "POTGO", AmigaRegister.POTGO, 0x0F00)]
        [TestCase(false, "Paula", "DSKSYNC", AmigaRegister.DSKSYNC, 0x4489)]
        [TestCase(false, "Paula", "AUD0LEN", AmigaRegister.AUD0LCH + 0x4, 0x1001)]
        [TestCase(false, "Paula", "AUD1PER", AmigaRegister.AUD0LCH + 0x16, 0x01AC)]
        [TestCase(false, "Paula", "AUD2VOL", AmigaRegister.AUD0LCH + 0x28, 0x0021)]
        [TestCase(false, "Paula", "AUD3DAT", AmigaRegister.AUD3DAT, 0x7F81)]
        public void WhatAProgramWrites_IsShown(bool advanced, string chip, string register, int offset, int value)
        {
            ChipSet set = new ChipSet(advanced);
            object target = chip == "Agnus" ? set.Agnus : chip == "Denise" ? set.Denise : set.Paula;
            set.Set(offset, value);
            Assert.That(Look(target, register), Is.EqualTo((ulong)value), "at once");
            set.Clock(3);
            Assert.That(Look(target, register), Is.EqualTo((ulong)value), "after it took effect");
        }

        /// <summary>
        /// A pointer is two registers for a program and one value for the tools.
        /// </summary>
        [TestCase("DSKPT", AmigaRegister.DSKPTH)]
        [TestCase("BLTAPT", AmigaRegister.BLTAPTH)]
        [TestCase("BLTBPT", AmigaRegister.BLTBPTH)]
        [TestCase("BLTCPT", AmigaRegister.BLTCPTH)]
        [TestCase("BLTDPT", AmigaRegister.BLTDPTH)]
        [TestCase("COP1LC", AmigaRegister.COP1LCH)]
        [TestCase("COP2LC", AmigaRegister.COP2LCH)]
        [TestCase("AUD0LC", AmigaRegister.AUD0LCH)]
        [TestCase("AUD3LC", AmigaRegister.AUD0LCH + 0x30)]
        [TestCase("BPL1PT", AmigaRegister.BPL1PTH)]
        [TestCase("BPL8PT", AmigaRegister.BPL1PTH + 0x1C)]
        [TestCase("SPR0PT", AmigaRegister.SPR0PTH)]
        [TestCase("SPR7PT", AmigaRegister.SPR0PTH + 0x1C)]
        public void APointer_IsShownWhole(string register, int offset)
        {
            ChipSet set = new ChipSet(advanced: true);
            set.SetPointer(offset, 0x123456);
            Assert.That(Look(set.Agnus, register), Is.EqualTo(0x123456));
        }

        /// <summary>
        /// A read of DSKBYTR takes the byte: bit 15 goes back to 0. A look must leave it for the program.
        /// </summary>
        [Test]
        public void DiskByte_ALookLeavesTheNewByte()
        {
            ChipSet set = new ChipSet();
            set.Set(AmigaRegister.ADKCON, 0x8100);
            for (int i = 0; i < 16; i++) set.Paula.DiskBit(true);
            Assert.That(Look(set.Paula, "DSKBYTR") & 0x80FF, Is.EqualTo(0x80FF));
            Assert.That(Look(set.Paula, "DSKBYTR") & 0x80FF, Is.EqualTo(0x80FF), "a look leaves it");
            Assert.That(set.Get(AmigaRegister.DSKBYTR) & 0x80FF, Is.EqualTo(0x80FF));
            Assert.That(Look(set.Paula, "DSKBYTR") & 0x80FF, Is.EqualTo(0x00FF), "a read takes it");
        }

        /// <summary>
        /// The 32 colour registers show the bank that BPLCON3 picks, and with LOCT the low halves of the colour parts.
        /// </summary>
        [Test]
        public void Lisa_AColourRegister_ShowsTheBankAndTheHalfThatIsPicked()
        {
            ChipSet set = new ChipSet(advanced: true);
            set.Set(AmigaRegister.COLOR00 + 2, 0x0111);
            set.Clock(2);
            set.Set(AmigaRegister.BPLCON3, 0x2000);
            set.Set(AmigaRegister.COLOR00 + 2, 0x0ABC);
            set.Clock(2);
            set.Set(AmigaRegister.BPLCON3, 0x2200);
            set.Set(AmigaRegister.COLOR00 + 2, 0x0DEF);
            set.Clock(2);
            Assert.That(Look(set.Denise, "COLOR01"), Is.EqualTo(0xDEF), "bank 1, low halves");
            set.Set(AmigaRegister.BPLCON3, 0x2000);
            set.Clock(2);
            Assert.That(Look(set.Denise, "COLOR01"), Is.EqualTo(0xABC), "bank 1, high halves");
            set.Set(AmigaRegister.BPLCON3, 0x0000);
            set.Clock(2);
            Assert.That(Look(set.Denise, "COLOR01"), Is.EqualTo(0x111), "bank 0");
        }

        /// <summary>
        /// A look at every register of the three chips goes to no register as an access of the processor: that would be a
        /// write to each register that can only be written.
        /// </summary>
        /// <param name="advanced">
        /// True for the advanced chip set.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void ALookAtEveryRegister_LeavesTheChips(bool advanced)
        {
            ChipSet set = new ChipSet(advanced);
            set.Set(AmigaRegister.BPLCON0, 0x1200);
            set.Set(AmigaRegister.INTENA, 0xC008);
            set.Set(AmigaRegister.DMACON, 0x8380);
            set.SetPointer(AmigaRegister.COP1LCH, 0x1000);
            set.Clock(500);
            bool used = false;
            set.Bus.OnProcessorAccess += (offset, value, isWrite) => used = true;

            object[] chips = { set.Agnus, set.Denise, set.Paula };
            string before = All(chips);
            Assert.That(before, Does.Contain("BPLCON0=1200").And.Contain("COP1LC=1000").And.Contain("INTENAR=4008").And.Contain("DMACONR=380"));
            Assert.That(All(chips), Is.EqualTo(before));
            Assert.That(used, Is.False);
        }

        private static string All(object[] chips)
        {
            string text = "";
            for (int chip = 0; chip < chips.Length; chip++)
            {
                IReadOnlyList<ChipRegisterDescriptor> registers = ChipRegisterInspection.DescribeRegisters(chips[chip]);
                Assert.That(registers, Is.Not.Empty);
                for (int i = 0; i < registers.Count; i++)
                {
                    text += registers[i].Name + "=" + ChipRegisterInspection.ReadRegister(chips[chip], registers[i], 0, live: false).ToString("X") + "\n";
                }
            }
            return text;
        }
    }
}
