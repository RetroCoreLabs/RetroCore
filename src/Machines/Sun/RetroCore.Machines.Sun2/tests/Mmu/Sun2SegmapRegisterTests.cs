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
    public class Sun2SegmapRegisterTests
    {
        [Test]
        public void IsMappedAddress_TrueForLowNibble4And5_FalseOthers()
        {
            Sun2MMU mmu = new Sun2MMU();
            Sun2SegmapRegister chip = new Sun2SegmapRegister(mmu);
            Assert.That(chip.IsMappedAddress(0x0000_0004), Is.True);
            Assert.That(chip.IsMappedAddress(0x0000_0005), Is.True);
            Assert.That(chip.IsMappedAddress(0x0000_0000), Is.False);
            Assert.That(chip.IsMappedAddress(0x0000_0007), Is.False);
            // Upper-bit VA must not affect low-nibble selection.
            Assert.That(chip.IsMappedAddress(0x0012_3404), Is.True);
            Assert.That(chip.IsMappedAddress(0x0012_3405), Is.True);
            Assert.That(chip.IsMappedAddress(0x0012_3406), Is.False);
        }

        [Test]
        public void WriteThenRead_LowByte_RoundTripsPmegNumber()
        {
            Sun2MMU mmu = new Sun2MMU();
            Sun2SegmapRegister chip = new Sun2SegmapRegister(mmu);

            // Write PMEG = 0x7F at segment index 5 (VA bits 23..15 carry seg).
            // VA picks segment index via (va >> 15) & 0x1FF — choose VA so seg = 5.
            uint va = (5u << 15);
            chip.WriteByte(va | 0x05, 0x7F);

            // Read back via the low byte (offset 0x5).
            byte got = chip.ReadByte(va | 0x05);
            Assert.That(got, Is.EqualTo(0x7F));

            // High byte (offset 0x4) is always 0 on Sun-2.
            byte hi = chip.ReadByte(va | 0x04);
            Assert.That(hi, Is.EqualTo(0));
        }

        [Test]
        public void Write_HighByte_IsIgnored()
        {
            Sun2MMU mmu = new Sun2MMU();
            Sun2SegmapRegister chip = new Sun2SegmapRegister(mmu);

            uint va = 0u;
            chip.WriteByte(va | 0x05, 0x33);
            // Stomping the high byte must not corrupt the low byte.
            chip.WriteByte(va | 0x04, 0xFF);
            Assert.That(chip.ReadByte(va | 0x05), Is.EqualTo(0x33));
            Assert.That(chip.ReadByte(va | 0x04), Is.EqualTo(0));
        }
    }
}
