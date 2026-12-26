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
    /// Behavioural coverage for <see cref="Sun3BusErrorRegister"/> -- the FC=3
    /// region 6 CSR whose cold-boot zero value drives the Sun-3/60 v3.0.1 PROM
    /// down the PMEG-setup branch path at the first <c>BTST</c> after reset.
    /// </summary>
    [TestFixture]
    public class Sun3BusErrorRegisterTests
    {
        [Test]
        public void ResetState_IsZero()
        {
            Sun3BusErrorRegister reg = new Sun3BusErrorRegister();
            Assert.That(reg.Register, Is.EqualTo((byte)0));
        }

        [Test]
        public void Read_AtColdBoot_ReturnsZero()
        {
            Sun3BusErrorRegister reg = new Sun3BusErrorRegister();
            Assert.That(reg.ReadByte(0x6000_0000), Is.EqualTo((byte)0));
        }

        [Test]
        public void Read_AutoClearsLatchedCause()
        {
            Sun3BusErrorRegister reg = new Sun3BusErrorRegister();
            reg.RaiseBusError(0xA5);
            Assert.That(reg.ReadByte(0x6000_0000), Is.EqualTo((byte)0xA5), "first read returns latched cause");
            Assert.That(reg.ReadByte(0x6000_0000), Is.EqualTo((byte)0), "second read sees auto-clear");
            Assert.That(reg.Register, Is.EqualTo((byte)0));
        }

        [Test]
        public void Write_ClearsRegister_RegardlessOfValue()
        {
            Sun3BusErrorRegister reg = new Sun3BusErrorRegister();
            reg.RaiseBusError(0x42);
            reg.WriteByte(0x6000_0000, 0xFF);
            Assert.That(reg.Register, Is.EqualTo((byte)0), "any write clears the register");
            Assert.That(reg.ReadByte(0x6000_0000), Is.EqualTo((byte)0));
        }

        [Test]
        public void Write_AlsoClearsWhenCauseAlreadyZero()
        {
            Sun3BusErrorRegister reg = new Sun3BusErrorRegister();
            reg.WriteByte(0x6000_0000, 0x55);
            Assert.That(reg.Register, Is.EqualTo((byte)0));
        }

        [Test]
        public void RaiseBusError_LatchesCauseUntilReadOrWrite()
        {
            Sun3BusErrorRegister reg = new Sun3BusErrorRegister();
            reg.RaiseBusError(0x11);
            Assert.That(reg.Register, Is.EqualTo((byte)0x11), "RaiseBusError sets the latch");
            // Latch survives across multiple Register accesses (which do not auto-clear)
            Assert.That(reg.Register, Is.EqualTo((byte)0x11));
        }

        [Test]
        public void Reset_ClearsLatchedCause()
        {
            Sun3BusErrorRegister reg = new Sun3BusErrorRegister();
            reg.RaiseBusError(0x77);
            reg.Reset();
            Assert.That(reg.Register, Is.EqualTo((byte)0));
        }

        [Test]
        public void IsMappedAddress_OnlyType6()
        {
            Sun3BusErrorRegister reg = new Sun3BusErrorRegister();
            Assert.That(reg.IsMappedAddress(0x6000_0000), Is.True, "0x6 nibble must claim");
            Assert.That(reg.IsMappedAddress(0x6FFF_FFFF), Is.True);
            Assert.That(reg.IsMappedAddress(0x5000_0000), Is.False, "0x5 = UDVMA");
            Assert.That(reg.IsMappedAddress(0x7000_0000), Is.False, "0x7 = DIAG");
            Assert.That(reg.IsMappedAddress(0x4000_0000), Is.False, "0x4 = ENABLE");
        }

        [Test]
        public void AddressWindow_CoversWholeType6Nibble()
        {
            Sun3BusErrorRegister reg = new Sun3BusErrorRegister();
            Assert.That(reg.StartAddress, Is.EqualTo(0x6000_0000u));
            Assert.That(reg.EndAddress, Is.EqualTo(0x6FFF_FFFFu));
            Assert.That(reg.Size, Is.EqualTo(0x1000_0000u));
        }

        [Test]
        public void ReadAtAnyAddressInWindow_BehavesIdentically()
        {
            Sun3BusErrorRegister reg = new Sun3BusErrorRegister();
            reg.RaiseBusError(0x33);
            // Any address inside the window aliases to the same register
            Assert.That(reg.ReadByte(0x6ABC_DEF0), Is.EqualTo((byte)0x33));
            Assert.That(reg.ReadByte(0x6000_0001), Is.EqualTo((byte)0), "auto-clear visible at any alias");
        }

        // Peek-does-not-mutate contract for the Cli chip browser: chip.read
        // calls PeekByte by default, which must leave the latched cause in
        // place; only a live ReadByte clears it.
        [Test]
        public void PeekByte_DoesNotClearLatchedCause_LiveReadStillDoes()
        {
            Sun3BusErrorRegister reg = new Sun3BusErrorRegister();
            reg.RaiseBusError(0x80);

            Assert.That(reg.PeekByte(0x6000_0000), Is.EqualTo((byte)0x80), "peek sees the latched cause");
            Assert.That(reg.PeekByte(0x6000_0000), Is.EqualTo((byte)0x80), "a second peek still sees it -- peek must not clear");
            Assert.That(reg.Register, Is.EqualTo((byte)0x80));

            Assert.That(reg.ReadByte(0x6000_0000), Is.EqualTo((byte)0x80), "live read returns the cause");
            Assert.That(reg.PeekByte(0x6000_0000), Is.EqualTo((byte)0), "the live read DID clear it");
        }
    }
}
