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
    public class Sun2BusErrRegisterTests
    {
        [Test]
        public void IsMappedAddress_TrueForBothByteAddresses()
        {
            Sun2BusErrRegister chip = new Sun2BusErrRegister();
            Assert.That(chip.IsMappedAddress(0x0C), Is.True);
            Assert.That(chip.IsMappedAddress(0x0D), Is.True);
            Assert.That(chip.IsMappedAddress(0x0B), Is.False);
            Assert.That(chip.IsMappedAddress(0x0E), Is.False);
        }

        [Test]
        public void Read_HighByte_DoesNotClearLatch()
        {
            Sun2BusErrRegister chip = new Sun2BusErrRegister();
            chip.Value = 0x8001;
            byte hi = chip.ReadByte(0x0C);
            Assert.That(hi, Is.EqualTo(0x80));
            Assert.That(chip.Value, Is.EqualTo(0x8001),
                "reading the high byte must NOT clear the latch — only the low-byte read clears it.");
        }

        [Test]
        public void Read_LowByte_AutoClearsLatch()
        {
            Sun2BusErrRegister chip = new Sun2BusErrRegister();
            chip.Value = 0x8001;
            byte lo = chip.ReadByte(0x0D);
            Assert.That(lo, Is.EqualTo(0x01));
            Assert.That(chip.Value, Is.EqualTo(0),
                "per legacy SunDevices.cs:73-79, reading the low byte clears the latch.");
        }

        // Peek-does-not-mutate contract for the Cli chip browser: chip.read
        // calls PeekByte by default, which must leave the latch in place;
        // only a live ReadByte of the low byte clears it.
        [Test]
        public void PeekByte_LowByte_DoesNotClearLatch_LiveReadStillDoes()
        {
            Sun2BusErrRegister chip = new Sun2BusErrRegister();
            chip.Value = 0x0084;

            Assert.That(chip.PeekByte(0x0D), Is.EqualTo((byte)0x84), "peek sees the cause byte");
            Assert.That(chip.PeekByte(0x0D), Is.EqualTo((byte)0x84), "a second peek still sees it -- peek must not clear");
            Assert.That(chip.Value, Is.EqualTo(0x0084));

            Assert.That(chip.ReadByte(0x0D), Is.EqualTo((byte)0x84), "live read returns the cause byte");
            Assert.That(chip.PeekByte(0x0D), Is.EqualTo((byte)0), "the live read DID clear the latch");
        }

        [Test]
        public void Reset_ClearsValue()
        {
            Sun2BusErrRegister chip = new Sun2BusErrRegister();
            chip.Value = 0xFFFF;
            chip.Reset();
            Assert.That(chip.Value, Is.EqualTo(0));
        }
    }
}
