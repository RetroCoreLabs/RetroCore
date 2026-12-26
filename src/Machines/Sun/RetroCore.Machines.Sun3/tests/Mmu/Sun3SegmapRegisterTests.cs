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
    public class Sun3SegmapRegisterTests
    {
        // Pick a VA in segment index 0 (segindex = (va >> 17) & 0x7FF).
        private const uint Va_Seg0 = 0x2000_0000u;
        // VA in segment index 1 (bit 17 set).
        private const uint Va_Seg1 = 0x2002_0000u;

        [Test]
        public void ResetState_AllPmegsAreInvalidCatchAll255()
        {
            // Per Sun3MMU.Reset, every segmap entry resets to PMEG 255.
            Sun3MMU mmu = new Sun3MMU();
            Sun3SegmapRegister seg = new Sun3SegmapRegister(mmu);
            Assert.That(seg.ReadByte(Va_Seg0), Is.EqualTo((byte)255));
            Assert.That(seg.ReadByte(Va_Seg1), Is.EqualTo((byte)255));
        }

        [Test]
        public void Write_ThenRead_PerSegment_RoundTrip()
        {
            Sun3MMU mmu = new Sun3MMU();
            Sun3SegmapRegister seg = new Sun3SegmapRegister(mmu);
            seg.WriteByte(Va_Seg0, 0x10);
            seg.WriteByte(Va_Seg1, 0x20);
            Assert.That(seg.ReadByte(Va_Seg0), Is.EqualTo((byte)0x10));
            Assert.That(seg.ReadByte(Va_Seg1), Is.EqualTo((byte)0x20));
        }

        [Test]
        public void Write_IsolatedPerContext()
        {
            Sun3MMU mmu = new Sun3MMU();
            Sun3SegmapRegister seg = new Sun3SegmapRegister(mmu);

            mmu.Context = 0;
            seg.WriteByte(Va_Seg0, 0x33);

            mmu.Context = 1;
            seg.WriteByte(Va_Seg0, 0x44);

            mmu.Context = 0;
            Assert.That(seg.ReadByte(Va_Seg0), Is.EqualTo((byte)0x33));
            mmu.Context = 1;
            Assert.That(seg.ReadByte(Va_Seg0), Is.EqualTo((byte)0x44));
        }

        [Test]
        public void IsMappedAddress_OnlyType2()
        {
            Sun3SegmapRegister seg = new Sun3SegmapRegister(new Sun3MMU());
            Assert.That(seg.IsMappedAddress(0x2000_0000), Is.True);
            Assert.That(seg.IsMappedAddress(0x2FFF_FFFF), Is.True);
            Assert.That(seg.IsMappedAddress(0x1000_0000), Is.False, "0x1 = PGMAP");
            Assert.That(seg.IsMappedAddress(0x3000_0000), Is.False, "0x3 = CONTEXT");
            Assert.That(seg.IsMappedAddress(0x0000_0000), Is.False, "0x0 = IDPROM");
        }
    }
}
