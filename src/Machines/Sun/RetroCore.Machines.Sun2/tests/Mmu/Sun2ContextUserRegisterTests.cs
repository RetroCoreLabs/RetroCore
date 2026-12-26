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
    public class Sun2ContextUserRegisterTests
    {
        [Test]
        public void IsMappedAddress_OnlyTrueForLowNibble7()
        {
            Sun2MMU mmu = new Sun2MMU();
            Sun2ContextUserRegister chip = new Sun2ContextUserRegister(mmu);
            Assert.That(chip.IsMappedAddress(0x0000_0007), Is.True);
            Assert.That(chip.IsMappedAddress(0x0000_0006), Is.False);
            Assert.That(chip.IsMappedAddress(0x0000_0005), Is.False);
        }

        [Test]
        public void Write_TouchesOnlyContextUser_NotContextSystem()
        {
            Sun2MMU mmu = new Sun2MMU();
            Sun2ContextUserRegister userChip = new Sun2ContextUserRegister(mmu);

            // Pre-seed contextSystem so a regression that swapped user/system
            // in the wrapper would visibly stomp it.
            mmu.ContextSystem = 0x05;

            userChip.WriteByte(0x07, 0x03);

            Assert.That(mmu.ContextUser, Is.EqualTo(0x03));
            Assert.That(mmu.ContextSystem, Is.EqualTo(0x05),
                "context-user wrapper must NOT touch contextSystem — common Sun-2 vs Sun-3 port bug.");
            Assert.That(userChip.ReadByte(0x07), Is.EqualTo(0x03));
        }

        [Test]
        public void Write_MasksTo3Bits()
        {
            Sun2MMU mmu = new Sun2MMU();
            Sun2ContextUserRegister chip = new Sun2ContextUserRegister(mmu);
            chip.WriteByte(0x07, 0xFF);
            // Sun2MMU clamps the context register to 3 bits (0..7).
            Assert.That(chip.ReadByte(0x07), Is.EqualTo(0x07));
        }
    }
}
