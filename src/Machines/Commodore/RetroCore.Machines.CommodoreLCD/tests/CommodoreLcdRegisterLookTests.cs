//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// The registers as the chip tools show them.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdRegisterLookTests
    {
        private static ulong Look(object chip, string name)
        {
            Assert.That(ChipRegisterInspection.TryResolveRegister(chip, name, out ChipRegisterDescriptor? register), Is.True, name);
            return ChipRegisterInspection.ReadRegister(chip, register!, 0, live: false);
        }

        /// <summary>
        /// The memory map and its offsets show, though the program cannot read them.
        /// </summary>
        [Test]
        public void Mmu_ShowsModeAndOffsets()
        {
            CommodoreLcdMmu mmu = new CommodoreLcdMmu(new byte[CommodoreLcdMmu.RomSize], 0x8000);
            mmu.WriteByte(0xFA80, 0);      // program
            mmu.WriteByte(0xFC00, 0);      // save it
            mmu.WriteByte(0xFB00, 0);      // RAM
            mmu.WriteByte(0xFD80, 0x34);
            mmu.WriteByte(0xFF00, 0x56);
            Assert.That(Look(mmu, nameof(CommodoreLcdMmuRegister.Mode)), Is.EqualTo(2));
            Assert.That(Look(mmu, nameof(CommodoreLcdMmuRegister.SavedMode)), Is.EqualTo(1));
            Assert.That(Look(mmu, nameof(CommodoreLcdMmuRegister.Offset2)), Is.EqualTo(0x34));
            Assert.That(Look(mmu, nameof(CommodoreLcdMmuRegister.Offset5)), Is.EqualTo(0x56));
        }

        /// <summary>
        /// The four registers of the display show what was written.
        /// </summary>
        [Test]
        public void Display_ShowsItsRegisters()
        {
            CommodoreLcdDisplay display = new CommodoreLcdDisplay(new byte[2048], new byte[0x8000]);
            display.WriteRegister(0, 0x11);
            display.WriteRegister(1, 0x10);
            display.WriteRegister(2, 0x02);
            display.WriteRegister(3, 0x04);
            Assert.That(Look(display, nameof(CommodoreLcdDisplayRegister.ScrollX)), Is.EqualTo(0x11));
            Assert.That(Look(display, nameof(CommodoreLcdDisplayRegister.ScrollY)), Is.EqualTo(0x10));
            Assert.That(Look(display, nameof(CommodoreLcdDisplayRegister.Mode)), Is.EqualTo(2));
            Assert.That(Look(display, nameof(CommodoreLcdDisplayRegister.Size)), Is.EqualTo(4));
        }
    }
}
