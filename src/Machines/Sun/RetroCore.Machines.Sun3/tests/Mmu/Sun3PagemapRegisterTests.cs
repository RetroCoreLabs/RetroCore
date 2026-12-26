//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Sun;
using RetroCore.Machines.Sun3.Mmu;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests.Mmu
{
    [TestFixture]
    public class Sun3PagemapRegisterTests
    {
        // VA in segment 0, PMEG 0 (after writing segmap entry 0 := 0). Address
        // bits 27:4 select segment+PTE; bits 1:0 select byte in PTE.
        private const uint VaBase = 0x1000_0000u;

        [Test]
        public void Write32BitPte_AsFourBytes_ReadBack()
        {
            Sun3MMU mmu = new Sun3MMU();
            // Map segment 0 to PMEG 0 so the PTE walk doesn't land in the
            // catch-all PMEG 255.
            mmu.WriteSegmap(0, 0);

            Sun3PagemapRegister pgmap = new Sun3PagemapRegister(mmu);

            // Write big-endian byte order matching Sun-3 PTE layout.
            pgmap.WriteByte(VaBase + 0, 0xDE);   // bits 31:24
            pgmap.WriteByte(VaBase + 1, 0xAD);   // bits 23:16
            pgmap.WriteByte(VaBase + 2, 0xBE);   // bits 15:8
            pgmap.WriteByte(VaBase + 3, 0xEF);   // bits 7:0

            Assert.That(pgmap.ReadByte(VaBase + 0), Is.EqualTo((byte)0xDE));
            Assert.That(pgmap.ReadByte(VaBase + 1), Is.EqualTo((byte)0xAD));
            Assert.That(pgmap.ReadByte(VaBase + 2), Is.EqualTo((byte)0xBE));
            Assert.That(pgmap.ReadByte(VaBase + 3), Is.EqualTo((byte)0xEF));

            // The full 32-bit PTE accessor must reconstruct the same value
            // (verifies byte ordering matches Sun3MMU.ReadPte).
            Assert.That(mmu.ReadPte(0), Is.EqualTo(0xDEAD_BEEFu));
        }

        [Test]
        public void IsMappedAddress_OnlyType1()
        {
            Sun3PagemapRegister pgmap = new Sun3PagemapRegister(new Sun3MMU());
            Assert.That(pgmap.IsMappedAddress(0x1000_0000), Is.True);
            Assert.That(pgmap.IsMappedAddress(0x1FFF_FFFF), Is.True);
            Assert.That(pgmap.IsMappedAddress(0x0000_0000), Is.False, "0x0 = IDPROM");
            Assert.That(pgmap.IsMappedAddress(0x2000_0000), Is.False, "0x2 = SEGMAP");
            Assert.That(pgmap.IsMappedAddress(0x3000_0000), Is.False, "0x3 = CONTEXT");
        }

        [Test]
        public void DifferentPmegSlots_IndependentPtes()
        {
            Sun3MMU mmu = new Sun3MMU();
            mmu.WriteSegmap(0x0000_0000, 1);   // segment 0 -> PMEG 1
            mmu.WriteSegmap(0x0002_0000, 2);   // segment 1 -> PMEG 2

            Sun3PagemapRegister pgmap = new Sun3PagemapRegister(mmu);

            // Write a different PTE byte-0 in each segment.
            pgmap.WriteByte(0x1000_0000, 0xAA);
            pgmap.WriteByte(0x1002_0000, 0xBB);

            Assert.That(pgmap.ReadByte(0x1000_0000), Is.EqualTo((byte)0xAA));
            Assert.That(pgmap.ReadByte(0x1002_0000), Is.EqualTo((byte)0xBB));
        }
    }
}
