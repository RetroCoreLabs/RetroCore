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
    /// <summary>
    /// Behavioural coverage for <see cref="Sun3UdvmaRegister"/> -- the FC=3
    /// region 5 user-DVMA enable byte. Round-trip read/write semantics with
    /// no side-effects, matching the legacy <c>MachineSun3Memory.cs:2493/2564-2566</c>.
    /// </summary>
    [TestFixture]
    public class Sun3UdvmaRegisterTests
    {
        [Test]
        public void ResetState_IsZero()
        {
            Sun3UdvmaRegister reg = new Sun3UdvmaRegister();
            Assert.That(reg.Register, Is.EqualTo((byte)0));
            Assert.That(reg.ReadByte(0x5000_0000), Is.EqualTo((byte)0));
        }

        [Test]
        public void Write_ThenRead_RoundTripsAllByteValues()
        {
            Sun3UdvmaRegister reg = new Sun3UdvmaRegister();
            for (int v = 0; v <= 0xFF; v++)
            {
                reg.WriteByte(0x5000_0000, (byte)v);
                Assert.That(reg.ReadByte(0x5000_0000), Is.EqualTo((byte)v));
                Assert.That(reg.Register, Is.EqualTo((byte)v));
            }
        }

        [Test]
        public void Read_DoesNotAutoClear()
        {
            Sun3UdvmaRegister reg = new Sun3UdvmaRegister();
            reg.WriteByte(0x5000_0000, 0xA5);
            Assert.That(reg.ReadByte(0x5000_0000), Is.EqualTo((byte)0xA5));
            Assert.That(reg.ReadByte(0x5000_0000), Is.EqualTo((byte)0xA5), "read must not clear");
        }

        [Test]
        public void Reset_ClearsRegister()
        {
            Sun3UdvmaRegister reg = new Sun3UdvmaRegister();
            reg.WriteByte(0x5000_0000, 0xAB);
            reg.Reset();
            Assert.That(reg.Register, Is.EqualTo((byte)0));
        }

        [Test]
        public void IsMappedAddress_OnlyType5()
        {
            Sun3UdvmaRegister reg = new Sun3UdvmaRegister();
            Assert.That(reg.IsMappedAddress(0x5000_0000), Is.True);
            Assert.That(reg.IsMappedAddress(0x5FFF_FFFF), Is.True);
            Assert.That(reg.IsMappedAddress(0x4000_0000), Is.False, "0x4 = ENABLE");
            Assert.That(reg.IsMappedAddress(0x6000_0000), Is.False, "0x6 = BUSERR");
            Assert.That(reg.IsMappedAddress(0x7000_0000), Is.False, "0x7 = DIAG");
        }

        [Test]
        public void AddressWindow_CoversWholeType5Nibble()
        {
            Sun3UdvmaRegister reg = new Sun3UdvmaRegister();
            Assert.That(reg.StartAddress, Is.EqualTo(0x5000_0000u));
            Assert.That(reg.EndAddress, Is.EqualTo(0x5FFF_FFFFu));
            Assert.That(reg.Size, Is.EqualTo(0x1000_0000u));
        }

        [Test]
        public void WriteAtAnyAddressInWindow_AliasesSameRegister()
        {
            Sun3UdvmaRegister reg = new Sun3UdvmaRegister();
            reg.WriteByte(0x5ABC_DEF0, 0x77);
            Assert.That(reg.ReadByte(0x5000_0000), Is.EqualTo((byte)0x77));
            Assert.That(reg.ReadByte(0x5FFF_FFFF), Is.EqualTo((byte)0x77));
        }

        [Test]
        public void MultipleWrites_LastWriteWins()
        {
            Sun3UdvmaRegister reg = new Sun3UdvmaRegister();
            reg.WriteByte(0x5000_0000, 0x11);
            reg.WriteByte(0x5000_0000, 0x22);
            reg.WriteByte(0x5000_0000, 0x33);
            Assert.That(reg.Register, Is.EqualTo((byte)0x33));
        }
    }
}
