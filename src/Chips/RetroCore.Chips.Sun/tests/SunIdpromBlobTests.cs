//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    [TestFixture]
    public class SunIdpromBlobTests
    {
        [Test]
        public void Format_ProducesThirtyTwoByteBlob()
        {
            byte[] blob = SunIdpromBlob.Format(machineType: 0x55);
            Assert.That(blob.Length, Is.EqualTo(SunIdpromBlob.Length));
            Assert.That(blob.Length, Is.EqualTo(32));
        }

        [Test]
        public void Format_VersionByteIsAlwaysOne()
        {
            byte[] blob = SunIdpromBlob.Format(machineType: 0x55);
            Assert.That(blob[0], Is.EqualTo((byte)0x01));
        }

        [Test]
        public void Format_MachineTypeByteStoredAtByteOne()
        {
            byte[] blob = SunIdpromBlob.Format(machineType: 0x71);
            Assert.That(blob[1], Is.EqualTo((byte)0x71));
        }

        [Test]
        public void Format_EthernetPrefixIsSunOui()
        {
            byte[] blob = SunIdpromBlob.Format(machineType: 0x55);
            Assert.That(blob[2], Is.EqualTo((byte)0x08));
            Assert.That(blob[3], Is.EqualTo((byte)0x00));
            Assert.That(blob[4], Is.EqualTo((byte)0x20));
        }

        [Test]
        public void Format_HostIdSuffixApplied()
        {
            byte[] blob = SunIdpromBlob.Format(
                machineType: 0x55,
                hostIdSuffix: new byte[] { 0xCA, 0xFE, 0xBA });

            Assert.That(blob[5], Is.EqualTo((byte)0xCA));
            Assert.That(blob[6], Is.EqualTo((byte)0xFE));
            Assert.That(blob[7], Is.EqualTo((byte)0xBA));
            // The 3-byte serial (bytes 12..14) is the suffix too, so the host ID matches the MAC.
            Assert.That(blob[12], Is.EqualTo((byte)0xCA));
            Assert.That(blob[13], Is.EqualTo((byte)0xFE));
            Assert.That(blob[14], Is.EqualTo((byte)0xBA));
        }

        [Test]
        public void Format_DateOfManufactureIsBcd()
        {
            byte[] blob = SunIdpromBlob.Format(
                machineType: 0x55,
                manufactureYear: 95,
                manufactureMonth: 12,
                manufactureDay: 31);

            Assert.That(blob[8], Is.EqualTo((byte)0x19), "Century");
            Assert.That(blob[9], Is.EqualTo((byte)0x95), "Year BCD");
            Assert.That(blob[10], Is.EqualTo((byte)0x12), "Month BCD");
            Assert.That(blob[11], Is.EqualTo((byte)0x31), "Day BCD");
        }

        [Test]
        public void Format_ChecksumIsXorOfBytesZeroToFourteen_InByteFifteen()
        {
            // The SS1+ PROM's IDPROM check: XOR of bytes 0..14 == byte 15. The old layout (byte 14
            // = XOR of 0..13) made it print "The IDPROM checksum is incorrect."
            byte[] blob = SunIdpromBlob.Format(machineType: 0x55);
            byte expected = 0;
            for (int i = 0; i < 15; i++) expected ^= blob[i];
            Assert.That(blob[15], Is.EqualTo(expected));
        }

        [Test]
        public void VerifyChecksum_AcceptsWellFormedBlob()
        {
            byte[] blob = SunIdpromBlob.Format(machineType: 0x72);
            Assert.That(SunIdpromBlob.VerifyChecksum(blob), Is.True);
        }

        [Test]
        public void VerifyChecksum_RejectsCorruptedBlob()
        {
            byte[] blob = SunIdpromBlob.Format(machineType: 0x55);
            blob[1] ^= 0xFF; // corrupt the machine-type byte without updating the checksum
            Assert.That(SunIdpromBlob.VerifyChecksum(blob), Is.False);
        }

        [Test]
        public void Format_WrongLengthHostIdSuffix_Throws()
        {
            Assert.Throws<ArgumentException>(() =>
                SunIdpromBlob.Format(machineType: 0x55, hostIdSuffix: new byte[] { 0x01, 0x02 }));
        }

        [Test]
        public void Format_ReservedBytesAreZero()
        {
            byte[] blob = SunIdpromBlob.Format(machineType: 0x55);
            for (int i = 16; i < 32; i++)
            {
                Assert.That(blob[i], Is.EqualTo((byte)0), $"Reserved byte {i} must be zero");
            }
        }

        [Test]
        public void DefaultHostIdSuffix_StableAcrossCalls()
        {
            byte[] a = SunIdpromBlob.Format(machineType: 0x55);
            byte[] b = SunIdpromBlob.Format(machineType: 0x55);
            // Bytes 5..7 are the host-id suffix.
            for (int i = 5; i <= 7; i++)
            {
                Assert.That(a[i], Is.EqualTo(b[i]),
                    "Default suffix must be stable so repeated emulator boots produce the same MAC.");
            }
        }
    }
}
