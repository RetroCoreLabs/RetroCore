//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Sun3.Mmu;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests.Mmu
{
    [TestFixture]
    public class Sun3IdpromChipTests
    {
        [Test]
        public void ForSun3_60_HasMachineType0x17()
        {
            Sun3IdpromChip id = Sun3IdpromChip.ForSun3(0x17);
            Assert.That(id.Length, Is.EqualTo(32));
            Assert.That(id[0], Is.EqualTo((byte)0x01), "format byte");
            Assert.That(id[1], Is.EqualTo((byte)0x17), "machine type Sun-3/60");
            Assert.That(id[2], Is.EqualTo((byte)0x08), "Sun OUI byte 0");
            Assert.That(id[3], Is.EqualTo((byte)0x00), "Sun OUI byte 1");
            Assert.That(id[4], Is.EqualTo((byte)0x20), "Sun OUI byte 2");
        }

        [Test]
        public void ForSun3_PerVariant_MachineTypeByteMatchesTable()
        {
            // Per Sun-3 variant table (briefing): 0x12 = 3/50, 0x17 = 3/60,
            // 0x11 = 3/75|140|160, 0x14 = 3/110, 0x13 = 3/260.
            Assert.That(Sun3IdpromChip.ForSun3(0x12)[1], Is.EqualTo((byte)0x12));
            Assert.That(Sun3IdpromChip.ForSun3(0x17)[1], Is.EqualTo((byte)0x17));
            Assert.That(Sun3IdpromChip.ForSun3(0x11)[1], Is.EqualTo((byte)0x11));
            Assert.That(Sun3IdpromChip.ForSun3(0x14)[1], Is.EqualTo((byte)0x14));
            Assert.That(Sun3IdpromChip.ForSun3(0x13)[1], Is.EqualTo((byte)0x13));
        }

        [Test]
        public void ChecksumByte15_IsXorOfBytes0To14()
        {
            Sun3IdpromChip id = Sun3IdpromChip.ForSun3(0x17);
            byte sum = 0;
            for (int i = 0; i < 15; i++) sum ^= id[i];
            Assert.That(id[15], Is.EqualTo(sum));
        }

        [Test]
        public void ReadByte_UsesLow5BitsAsIndex()
        {
            Sun3IdpromChip id = Sun3IdpromChip.ForSun3(0x17);
            // Address 0x00000001 should read byte 1 (machine type).
            Assert.That(id.ReadByte(0x0000_0001), Is.EqualTo((byte)0x17));
            // Address mask wraps every 32 bytes.
            Assert.That(id.ReadByte(0x0000_0021), Is.EqualTo(id.ReadByte(0x0000_0001)),
                "Address wraps at the low 5 bits.");
        }

        [Test]
        public void WriteByte_SilentlyIgnored()
        {
            Sun3IdpromChip id = Sun3IdpromChip.ForSun3(0x17);
            byte before = id[1];
            id.WriteByte(0x0000_0001, 0xAA);
            Assert.That(id[1], Is.EqualTo(before), "IDPROM is read-only on real silicon.");
        }

        [Test]
        public void IsMappedAddress_OnlyType0()
        {
            Sun3IdpromChip id = Sun3IdpromChip.ForSun3(0x17);
            Assert.That(id.IsMappedAddress(0x0000_0000), Is.True);
            Assert.That(id.IsMappedAddress(0x0FFF_FFFF), Is.True);
            Assert.That(id.IsMappedAddress(0x1000_0000), Is.False, "0x1 = PGMAP");
            Assert.That(id.IsMappedAddress(0x4000_0000), Is.False, "0x4 = ENABLE");
        }
    }
}
