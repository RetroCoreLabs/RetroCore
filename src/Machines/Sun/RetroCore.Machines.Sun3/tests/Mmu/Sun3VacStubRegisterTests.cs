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
    /// Unit tests for <see cref="Sun3VacStubRegister"/> -- verifies the four
    /// non-contiguous FC=3 register types (0x8, 0x9, 0xA, 0xB) are claimed by
    /// the chip and return <c>0</c> on read / accept writes. Fix C2b.2 per
    /// <c>src/docs/worklogs/2026-05-17_Sun3_Legacy_vs_New_Diff.md</c>.
    /// </summary>
    [TestFixture]
    public class Sun3VacStubRegisterTests
    {
        [Test]
        public void IsMappedAddress_ClaimsRegTypes_8_9_A_B()
        {
            Sun3VacStubRegister vac = new Sun3VacStubRegister();
            Assert.That(vac.IsMappedAddress(0x8000_0000), Is.True, "VAC Tags");
            Assert.That(vac.IsMappedAddress(0x9000_0000), Is.True, "VAC Data");
            Assert.That(vac.IsMappedAddress(0xA000_0000), Is.True, "VAC Flush");
            Assert.That(vac.IsMappedAddress(0xB000_0000), Is.True, "Block Copy");
        }

        [Test]
        public void IsMappedAddress_RejectsOtherRegTypes()
        {
            Sun3VacStubRegister vac = new Sun3VacStubRegister();
            // Other regtypes belong to IDPROM / PGMAP / SEGMAP / CONTEXT /
            // ENABLE / UDVMA / BUSERR / DIAG / UART-Bypass; the stub must
            // not claim them.
            Assert.That(vac.IsMappedAddress(0x0000_0000), Is.False, "IDPROM");
            Assert.That(vac.IsMappedAddress(0x1000_0000), Is.False, "PGMAP");
            Assert.That(vac.IsMappedAddress(0x2000_0000), Is.False, "SEGMAP");
            Assert.That(vac.IsMappedAddress(0x3000_0000), Is.False, "CONTEXT");
            Assert.That(vac.IsMappedAddress(0x4000_0000), Is.False, "ENABLE");
            Assert.That(vac.IsMappedAddress(0x5000_0000), Is.False, "UDVMA");
            Assert.That(vac.IsMappedAddress(0x6000_0000), Is.False, "BUSERR");
            Assert.That(vac.IsMappedAddress(0x7000_0000), Is.False, "DIAG");
            Assert.That(vac.IsMappedAddress(0xC000_0000), Is.False, "unmapped C");
            Assert.That(vac.IsMappedAddress(0xF000_0000), Is.False, "UART bypass");
        }

        [Test]
        public void ReadByte_AlwaysReturnsZero()
        {
            // Legacy: regtypes 0x8/0x9/0xA/0xB return 0 (MachineSun3Memory.cs:2506-2510).
            // Critical contrast with the default ControlSpace 0xFF policy.
            Sun3VacStubRegister vac = new Sun3VacStubRegister();
            Assert.That(vac.ReadByte(0x8000_1234), Is.EqualTo((byte)0));
            Assert.That(vac.ReadByte(0x9ABC_DEF0), Is.EqualTo((byte)0));
            Assert.That(vac.ReadByte(0xA000_0001), Is.EqualTo((byte)0));
            Assert.That(vac.ReadByte(0xBFFF_FFFF), Is.EqualTo((byte)0));
        }

        [Test]
        public void WriteByte_SilentlyAccepted_NoStateChange()
        {
            // Legacy silently accepts writes (MachineSun3Memory.cs:2581-2585).
            // After any write, subsequent reads still return 0.
            Sun3VacStubRegister vac = new Sun3VacStubRegister();
            vac.WriteByte(0x8000_0000, 0xAA);
            vac.WriteByte(0xB000_0000, 0xFF);
            Assert.That(vac.ReadByte(0x8000_0000), Is.EqualTo((byte)0));
            Assert.That(vac.ReadByte(0xB000_0000), Is.EqualTo((byte)0));
        }
    }
}
