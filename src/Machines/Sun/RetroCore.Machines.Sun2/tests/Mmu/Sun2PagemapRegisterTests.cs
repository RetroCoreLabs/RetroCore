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
    public class Sun2PagemapRegisterTests
    {
        [Test]
        public void IsMappedAddress_TrueForLowNibble0Through3()
        {
            Sun2MMU mmu = new Sun2MMU();
            Sun2PagemapRegister chip = new Sun2PagemapRegister(mmu);
            Assert.That(chip.IsMappedAddress(0x0000_0000), Is.True);
            Assert.That(chip.IsMappedAddress(0x0000_0001), Is.True);
            Assert.That(chip.IsMappedAddress(0x0000_0002), Is.True);
            Assert.That(chip.IsMappedAddress(0x0000_0003), Is.True);
            Assert.That(chip.IsMappedAddress(0x0000_0004), Is.False);
            Assert.That(chip.IsMappedAddress(0x0000_0007), Is.False);
        }

        [Test]
        public void WriteAllFourBytes_RoundTripsAsSinglePte()
        {
            Sun2MMU mmu = new Sun2MMU();
            Sun2PagemapRegister chip = new Sun2PagemapRegister(mmu);

            // Pick a VA whose segindex 0 → PMEG 0 (default seg map = zero).
            // PTE bits 31..24 (offset 0), 23..16 (offset 1), 15..8 (offset 2), 7..0 (offset 3).
            uint va = 0u;
            chip.WriteByte(va | 0x00, 0xAA); // bits 31..24
            chip.WriteByte(va | 0x01, 0xBB); // bits 23..16
            chip.WriteByte(va | 0x02, 0xCC); // bits 15..8
            chip.WriteByte(va | 0x03, 0xDD); // bits 7..0

            Assert.That(chip.ReadByte(va | 0x00), Is.EqualTo(0xAA));
            Assert.That(chip.ReadByte(va | 0x01), Is.EqualTo(0xBB));
            Assert.That(chip.ReadByte(va | 0x02), Is.EqualTo(0xCC));
            Assert.That(chip.ReadByte(va | 0x03), Is.EqualTo(0xDD));

            // Also visible via the MMU's full-PTE helper.
            uint pte = mmu.ReadPte(va);
            Assert.That(pte, Is.EqualTo(0xAABB_CCDDu));
        }
    }
}
