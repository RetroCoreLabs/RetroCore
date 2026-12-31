//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Cirrus.Tests
{
    /// <summary>
    /// The registers of the CL-GD5428 as the chip tools show them.
    /// </summary>
    [TestFixture]
    [Category("ChipDecoration")]
    public class CirrusRegisterLookTests
    {
        /// <summary>
        /// The extension registers show while they are locked, and SR6 shows the lock.
        /// </summary>
        [Test]
        public void ExtensionRegisters_ShowWhileLocked()
        {
            CirrusGd5428 chip = new CirrusGd5428();
            chip.WritePort(0x3C4, 6);
            chip.WritePort(0x3C5, 0x12);
            chip.WritePort(0x3C4, 7);
            chip.WritePort(0x3C5, 0x01);
            chip.WritePort(0x3CE, 0x20);
            chip.WritePort(0x3CF, 0x55);
            Assert.That(chip.PeekIndirectRegister(0, 0x106), Is.EqualTo(0x12));
            chip.WritePort(0x3C4, 6);
            chip.WritePort(0x3C5, 0x00);
            Assert.That(chip.PeekIndirectRegister(0, 0x106), Is.EqualTo(0x0F));
            Assert.That(chip.PeekIndirectRegister(0, 0x107) & 1, Is.EqualTo(1));
            Assert.That(chip.PeekIndirectRegister(0, 0x220), Is.EqualTo(0x55));
        }

        /// <summary>
        /// Looks do not count as the four reads that open the hidden DAC register.
        /// </summary>
        [Test]
        public void ALook_IsNotOneOfTheReadsThatOpenTheHiddenRegister()
        {
            CirrusGd5428 chip = new CirrusGd5428();
            chip.WritePort(0x3C6, 0xA5);
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(chip);
            for (int look = 0; look < 4; look++)
            {
                for (int i = 0; i < registers.Length; i++) ChipRegisterInspection.TryReadRegister(chip, registers[i], 0, live: false, out _, out _);
            }
            Assert.That(chip.ReadPort(0x3C6), Is.EqualTo(0xA5));
        }
    }
}
