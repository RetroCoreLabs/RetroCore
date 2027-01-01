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
        [TestCase(ChipGeneration.Original, "Agnus", "COPCON", AmigaRegister.COPCON, 0x0002)]
        [TestCase(ChipGeneration.Original, "Agnus", "BLTCON0", AmigaRegister.BLTCON0, 0x1234)]
        [TestCase(ChipGeneration.Original, "Agnus", "BLTCON1", AmigaRegister.BLTCON1, 0x5678)]
        [TestCase(ChipGeneration.Original, "Agnus", "BLTAFWM", AmigaRegister.BLTAFWM, 0x0FF1)]
        [TestCase(ChipGeneration.Original, "Agnus", "BLTALWM", AmigaRegister.BLTALWM, 0x0FF2)]
        [TestCase(ChipGeneration.Original, "Agnus", "BLTAMOD", AmigaRegister.BLTAMOD, 0xFFF0)]
        [TestCase(ChipGeneration.Original, "Agnus", "BLTBMOD", AmigaRegister.BLTBMOD, 0x0012)]
        [TestCase(ChipGeneration.Original, "Agnus", "BLTCMOD", AmigaRegister.BLTCMOD, 0x0014)]
        [TestCase(ChipGeneration.Original, "Agnus", "BLTDMOD", AmigaRegister.BLTDMOD, 0x0016)]
        [TestCase(ChipGeneration.Original, "Agnus", "BLTADAT", AmigaRegister.BLTADAT, 0xA001)]
        [TestCase(ChipGeneration.Original, "Agnus", "BLTBDAT", AmigaRegister.BLTBDAT, 0xB002)]
        [TestCase(ChipGeneration.Original, "Agnus", "BLTCDAT", AmigaRegister.BLTCDAT, 0xC003)]
        [TestCase(ChipGeneration.Original, "Agnus", "DIWSTRT", AmigaRegister.DIWSTRT, 0x2C81)]
        [TestCase(ChipGeneration.Original, "Agnus", "DIWSTOP", AmigaRegister.DIWSTOP, 0x2CC1)]
        [TestCase(ChipGeneration.Original, "Agnus", "DDFSTRT", AmigaRegister.DDFSTRT, 0x0038)]
        [TestCase(ChipGeneration.Original, "Agnus", "DDFSTOP", AmigaRegister.DDFSTOP, 0x00D0)]
        [TestCase(ChipGeneration.Original, "Agnus", "BPLCON0", AmigaRegister.BPLCON0, 0x5204)]
        [TestCase(ChipGeneration.Original, "Agnus", "BPL1MOD", AmigaRegister.BPL1MOD, 0xFFD8)]
        [TestCase(ChipGeneration.Original, "Agnus", "BPL2MOD", AmigaRegister.BPL2MOD, 0x0028)]
        [TestCase(ChipGeneration.Advanced, "Agnus", "DIWHIGH", AmigaRegister.DIWHIGH, 0x2101)]
        [TestCase(ChipGeneration.Advanced, "Agnus", "HTOTAL", AmigaRegister.HTOTAL, 0x0071)]
        [TestCase(ChipGeneration.Advanced, "Agnus", "VTOTAL", AmigaRegister.VTOTAL, 0x020C)]
        [TestCase(ChipGeneration.Advanced, "Agnus", "VBSTRT", AmigaRegister.VBSTRT, 0x0201)]
        [TestCase(ChipGeneration.Advanced, "Agnus", "VBSTOP", AmigaRegister.VBSTOP, 0x001C)]
        [TestCase(ChipGeneration.Advanced, "Agnus", "BEAMCON0", AmigaRegister.BEAMCON0, 0x1880)]
        [TestCase(ChipGeneration.Advanced, "Agnus", "FMODE", AmigaRegister.FMODE, 0xC00F)]
        [TestCase(ChipGeneration.Original, "Denise", "DIWSTRT", AmigaRegister.DIWSTRT, 0x2C81)]
        [TestCase(ChipGeneration.Original, "Denise", "DIWSTOP", AmigaRegister.DIWSTOP, 0x2CC1)]
        [TestCase(ChipGeneration.Original, "Denise", "CLXCON", AmigaRegister.CLXCON, 0xF3C5)]
        [TestCase(ChipGeneration.Original, "Denise", "BPLCON0", AmigaRegister.BPLCON0, 0x5204)]
        [TestCase(ChipGeneration.Original, "Denise", "BPLCON1", AmigaRegister.BPLCON1, 0x0042)]
        [TestCase(ChipGeneration.Original, "Denise", "BPLCON2", AmigaRegister.BPLCON2, 0x0024)]
        [TestCase(ChipGeneration.Original, "Denise", "BPL1DAT", AmigaRegister.BPL1DAT, 0x8001)]
        [TestCase(ChipGeneration.Original, "Denise", "BPL6DAT", AmigaRegister.BPL6DAT, 0x8006)]
        [TestCase(ChipGeneration.Original, "Denise", "SPR0POS", AmigaRegister.SPR0POS, 0x5A40)]
        [TestCase(ChipGeneration.Original, "Denise", "SPR1CTL", AmigaRegister.SPR0POS + 0xA, 0x6A87)]
        [TestCase(ChipGeneration.Original, "Denise", "SPR7DATA", AmigaRegister.SPR0POS + 0x3C, 0x7004)]
        [TestCase(ChipGeneration.Original, "Denise", "SPR7DATB", AmigaRegister.SPR7DATB, 0x7006)]
        [TestCase(ChipGeneration.Original, "Denise", "COLOR01", AmigaRegister.COLOR00 + 2, 0x0ABC)]
        [TestCase(ChipGeneration.Original, "Denise", "COLOR31", AmigaRegister.COLOR31, 0x0123)]
        [TestCase(ChipGeneration.Advanced, "Denise", "BPLCON0", AmigaRegister.BPLCON0, 0x0211)]
        [TestCase(ChipGeneration.Advanced, "Denise", "BPLCON1", AmigaRegister.BPLCON1, 0x5342)]
        [TestCase(ChipGeneration.Advanced, "Denise", "BPLCON3", AmigaRegister.BPLCON3, 0x0C00)]
        [TestCase(ChipGeneration.Advanced, "Denise", "BPLCON4", AmigaRegister.BPLCON4, 0x3321)]
        [TestCase(ChipGeneration.Advanced, "Denise", "CLXCON2", AmigaRegister.CLXCON2, 0x00C1)]
        [TestCase(ChipGeneration.Advanced, "Denise", "HBSTRT", AmigaRegister.HBSTRT, 0x0008)]
        [TestCase(ChipGeneration.Advanced, "Denise", "HBSTOP", AmigaRegister.HBSTOP, 0x001E)]
        [TestCase(ChipGeneration.Advanced, "Denise", "DIWHIGH", AmigaRegister.DIWHIGH, 0x2101)]
        [TestCase(ChipGeneration.Advanced, "Denise", "FMODE", AmigaRegister.FMODE, 0xC00F)]
        [TestCase(ChipGeneration.Advanced, "Denise", "BPL1DAT", AmigaRegister.BPL1DAT, 0x8001)]
        [TestCase(ChipGeneration.Advanced, "Denise", "BPL8DAT", AmigaRegister.BPL8DAT, 0x8008)]
        [TestCase(ChipGeneration.Advanced, "Denise", "SPR7DATA", AmigaRegister.SPR0POS + 0x3C, 0x7004)]
        [TestCase(ChipGeneration.Advanced, "Denise", "COLOR01", AmigaRegister.COLOR00 + 2, 0x0ABC)]
        [TestCase(ChipGeneration.Enhanced, "Agnus", "DIWHIGH", AmigaRegister.DIWHIGH, 0x2101)]
        [TestCase(ChipGeneration.Enhanced, "Agnus", "HTOTAL", AmigaRegister.HTOTAL, 0x0071)]
        [TestCase(ChipGeneration.Enhanced, "Agnus", "BEAMCON0", AmigaRegister.BEAMCON0, 0x1880)]
        [TestCase(ChipGeneration.Enhanced, "Denise", "BPLCON0", AmigaRegister.BPLCON0, 0x0241)]
        [TestCase(ChipGeneration.Enhanced, "Denise", "BPLCON2", AmigaRegister.BPLCON2, 0x0224)]
        [TestCase(ChipGeneration.Enhanced, "Denise", "BPLCON3", AmigaRegister.BPLCON3, 0x0021)]
        [TestCase(ChipGeneration.Enhanced, "Denise", "HBSTRT", AmigaRegister.HBSTRT, 0x0008)]
        [TestCase(ChipGeneration.Enhanced, "Denise", "HBSTOP", AmigaRegister.HBSTOP, 0x001E)]
        [TestCase(ChipGeneration.Enhanced, "Denise", "DIWHIGH", AmigaRegister.DIWHIGH, 0x2101)]
        [TestCase(ChipGeneration.Enhanced, "Denise", "BPL1DAT", AmigaRegister.BPL1DAT, 0x8001)]
        [TestCase(ChipGeneration.Enhanced, "Denise", "COLOR31", AmigaRegister.COLOR31, 0x0123)]
        [TestCase(ChipGeneration.Original, "Paula", "DSKLEN", AmigaRegister.DSKLEN, 0x5234)]
        [TestCase(ChipGeneration.Original, "Paula", "SERPER", AmigaRegister.SERPER, 0x8170)]
        [TestCase(ChipGeneration.Original, "Paula", "POTGO", AmigaRegister.POTGO, 0x0F00)]
        [TestCase(ChipGeneration.Original, "Paula", "DSKSYNC", AmigaRegister.DSKSYNC, 0x4489)]
        [TestCase(ChipGeneration.Original, "Paula", "AUD0LEN", AmigaRegister.AUD0LCH + 0x4, 0x1001)]
        [TestCase(ChipGeneration.Original, "Paula", "AUD1PER", AmigaRegister.AUD0LCH + 0x16, 0x01AC)]
        [TestCase(ChipGeneration.Original, "Paula", "AUD2VOL", AmigaRegister.AUD0LCH + 0x28, 0x0021)]
        [TestCase(ChipGeneration.Original, "Paula", "AUD3DAT", AmigaRegister.AUD3DAT, 0x7F81)]
        public void WhatAProgramWrites_IsShown(ChipGeneration chips, string chip, string register, int offset, int value)
        {
            ChipSet set = new ChipSet(chips);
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
            ChipSet set = new ChipSet(ChipGeneration.Advanced);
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
            ChipSet set = new ChipSet(ChipGeneration.Advanced);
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
        /// <param name="chips">
        /// Which chip set.
        /// </param>
        [TestCase(ChipGeneration.Original)]
        [TestCase(ChipGeneration.Enhanced)]
        [TestCase(ChipGeneration.Advanced)]
        public void ALookAtEveryRegister_LeavesTheChips(ChipGeneration chips)
        {
            ChipSet set = new ChipSet(chips);
            set.Set(AmigaRegister.BPLCON0, 0x1200);
            set.Set(AmigaRegister.INTENA, 0xC008);
            set.Set(AmigaRegister.DMACON, 0x8380);
            set.SetPointer(AmigaRegister.COP1LCH, 0x1000);
            set.Clock(500);
            bool used = false;
            set.Bus.OnProcessorAccess += (offset, value, isWrite) => used = true;

            object[] all = { set.Agnus, set.Denise, set.Paula };
            string before = All(all);
            Assert.That(before, Does.Contain("BPLCON0=1200").And.Contain("COP1LC=1000").And.Contain("INTENAR=4008").And.Contain("DMACONR=380"));
            Assert.That(All(all), Is.EqualTo(before));
            Assert.That(used, Is.False);
        }

        /// <summary>
        /// A register is marked write only exactly when no chip answers a program that reads its address, so the mark
        /// on the list of the tools says what the chips do. (Amiga Hardware Reference Manual, appendix B, column R/W.)
        /// </summary>
        /// <param name="chips">
        /// Which chip set.
        /// </param>
        [TestCase(ChipGeneration.Original)]
        [TestCase(ChipGeneration.Enhanced)]
        [TestCase(ChipGeneration.Advanced)]
        public void ARegisterNoChipAnswersAReadOf_IsMarkedWriteOnly(ChipGeneration chips)
        {
            ChipSet set = new ChipSet(chips);
            IAmigaRegisterTarget[] targets = { set.Agnus, set.Denise, set.Paula };
            string wrong = "";
            int marked = 0;
            for (int chip = 0; chip < targets.Length; chip++)
            {
                ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(targets[chip]);
                Assert.That(registers, Is.Not.Empty);
                for (int i = 0; i < registers.Length; i++)
                {
                    bool answered = false;
                    for (int t = 0; t < targets.Length; t++)
                    {
                        if (targets[t].ReadRegister(registers[i].Index, peek: true, out _)) answered = true;
                    }

                    bool writeOnly = registers[i].Access == RegisterAccess.WriteOnly;
                    if (writeOnly) marked++;
                    if (writeOnly == answered) wrong += targets[chip].GetType().Name + "." + registers[i].Name + (answered ? " is read by programs" : " is not marked") + "\n";
                }
            }

            Assert.That(wrong, Is.Empty);
            Assert.That(marked, Is.GreaterThan(100));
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
