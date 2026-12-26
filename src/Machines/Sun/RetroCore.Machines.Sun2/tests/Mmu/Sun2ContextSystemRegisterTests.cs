//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Sun;
using RetroCore.Machines.Sun2.Mmu;
using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests.Mmu
{
    [TestFixture]
    public class Sun2ContextSystemRegisterTests
    {
        [Test]
        public void IsMappedAddress_OnlyTrueForLowNibble6()
        {
            Sun2MMU mmu = new Sun2MMU();
            Sun2ContextSystemRegister chip = new Sun2ContextSystemRegister(mmu);
            Assert.That(chip.IsMappedAddress(0x0000_0006), Is.True);
            Assert.That(chip.IsMappedAddress(0x0000_0007), Is.False);
            Assert.That(chip.IsMappedAddress(0x0000_0005), Is.False);
        }

        [Test]
        public void Write_TouchesOnlyContextSystem_NotContextUser()
        {
            Sun2MMU mmu = new Sun2MMU();
            Sun2ContextSystemRegister sysChip = new Sun2ContextSystemRegister(mmu);

            // Pre-seed contextUser so a regression that swapped them would
            // stomp it.
            mmu.ContextUser = 0x04;

            sysChip.WriteByte(0x06, 0x02);

            Assert.That(mmu.ContextSystem, Is.EqualTo(0x02));
            Assert.That(mmu.ContextUser, Is.EqualTo(0x04),
                "context-system wrapper must NOT touch contextUser — Sun-2 has TWO context registers, easy port bug to swap them.");
            Assert.That(sysChip.ReadByte(0x06), Is.EqualTo(0x02));
        }

        [Test]
        public void Write_MasksTo3Bits()
        {
            Sun2MMU mmu = new Sun2MMU();
            Sun2ContextSystemRegister chip = new Sun2ContextSystemRegister(mmu);
            chip.WriteByte(0x06, 0xFF);
            Assert.That(chip.ReadByte(0x06), Is.EqualTo(0x07));
        }
    }
}
