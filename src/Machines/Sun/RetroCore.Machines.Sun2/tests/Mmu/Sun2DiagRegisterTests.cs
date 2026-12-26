//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Sun2.Mmu;
using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests.Mmu
{
    [TestFixture]
    public class Sun2DiagRegisterTests
    {
        [Test]
        public void IsMappedAddress_TrueForBothByteAddresses()
        {
            Sun2DiagRegister chip = new Sun2DiagRegister();
            Assert.That(chip.IsMappedAddress(0x0A), Is.True);
            Assert.That(chip.IsMappedAddress(0x0B), Is.True);
            Assert.That(chip.IsMappedAddress(0x09), Is.False);
            Assert.That(chip.IsMappedAddress(0x0C), Is.False);
        }

        [Test]
        public void WriteThenRead_PreservesEachByte()
        {
            Sun2DiagRegister chip = new Sun2DiagRegister();
            chip.WriteByte(0x0A, 0xAA); // high byte
            chip.WriteByte(0x0B, 0x55); // low byte
            Assert.That(chip.ReadByte(0x0A), Is.EqualTo(0xAA));
            Assert.That(chip.ReadByte(0x0B), Is.EqualTo(0x55));
            Assert.That(chip.Value, Is.EqualTo(0xAA55));
        }

        [Test]
        public void Reset_ClearsValue()
        {
            Sun2DiagRegister chip = new Sun2DiagRegister();
            chip.Value = 0x1234;
            chip.Reset();
            Assert.That(chip.Value, Is.EqualTo(0));
        }
    }
}
