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
    public class Sun3ContextRegisterTests
    {
        [Test]
        public void ResetState_IsZero()
        {
            Sun3MMU mmu = new Sun3MMU();
            Sun3ContextRegister ctx = new Sun3ContextRegister(mmu);
            Assert.That(ctx.ReadByte(0x3000_0000), Is.EqualTo((byte)0));
        }

        [Test]
        public void Write_ThenRead_RoundTripsLow3Bits()
        {
            Sun3MMU mmu = new Sun3MMU();
            Sun3ContextRegister ctx = new Sun3ContextRegister(mmu);
            for (byte v = 0; v < 8; v++)
            {
                ctx.WriteByte(0x3000_0000, v);
                Assert.That(ctx.ReadByte(0x3000_0000), Is.EqualTo(v));
                Assert.That(mmu.Context, Is.EqualTo(v));
            }
        }

        [Test]
        public void Write_MasksToThreeBits()
        {
            Sun3MMU mmu = new Sun3MMU();
            Sun3ContextRegister ctx = new Sun3ContextRegister(mmu);
            ctx.WriteByte(0x3000_0000, 0xFF);
            Assert.That(ctx.ReadByte(0x3000_0000), Is.EqualTo((byte)7));
        }

        [Test]
        public void IsMappedAddress_OnlyType3()
        {
            Sun3MMU mmu = new Sun3MMU();
            Sun3ContextRegister ctx = new Sun3ContextRegister(mmu);
            Assert.That(ctx.IsMappedAddress(0x3000_0000), Is.True, "0x3 nibble must claim");
            Assert.That(ctx.IsMappedAddress(0x3FFF_FFFF), Is.True);
            Assert.That(ctx.IsMappedAddress(0x2000_0000), Is.False, "0x2 = SEGMAP");
            Assert.That(ctx.IsMappedAddress(0x4000_0000), Is.False, "0x4 = ENABLE");
            Assert.That(ctx.IsMappedAddress(0x0000_0000), Is.False, "0x0 = IDPROM");
        }
    }
}
