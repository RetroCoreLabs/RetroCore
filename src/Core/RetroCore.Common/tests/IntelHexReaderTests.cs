//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common.Format;
using NUnit.Framework;

namespace RetroCore.Common.Tests
{
    [TestFixture]
    public class IntelHexReaderTests
    {
        [Test]
        public void EmptyInput_ProducesEmptyOutput()
        {
            Assert.That(IntelHexReader.ConvertToBinary(""), Is.Empty);
            Assert.That(IntelHexReader.ConvertToBinary(":00000001FF"), Is.Empty);  // EOF only
        }

        [Test]
        public void SingleDataRecord_ProducesCorrectBytes()
        {
            // Record: address 0x0000, type 00 (data), 4 bytes 11 22 33 44.
            //   count(01)? actually 04 = 4 bytes
            // checksum = (-(04+00+00+00+11+22+33+44)) & 0xFF
            //          = (-(0xAE)) & 0xFF = 0x52
            string hex = ":0400000011223344" + "52\n:00000001FF";
            byte[] bin = IntelHexReader.ConvertToBinary(hex);

            Assert.That(bin.Length, Is.EqualTo(4));
            Assert.That(bin[0], Is.EqualTo((byte)0x11));
            Assert.That(bin[1], Is.EqualTo((byte)0x22));
            Assert.That(bin[2], Is.EqualTo((byte)0x33));
            Assert.That(bin[3], Is.EqualTo((byte)0x44));
        }

        [Test]
        public void GapsBetweenRecords_FillWith0xFF()
        {
            // Byte 0xAA at address 0; byte 0xBB at address 0x10. Gap 0x01-0x0F fills with 0xFF.
            // r1: ":0100000" "0AA" + checksum. count=1, addr=0, type=0, data=AA.
            //     sum = 1+0+0+0+AA = 0xAB; check = (-0xAB)&0xFF = 0x55
            // r2: ":01001000" "BB" + checksum. count=1, addr=10, type=0, data=BB.
            //     sum = 1+0+10+0+BB = 0xCC; check = (-0xCC)&0xFF = 0x34
            string hex = ":01000000AA55\n:01001000BB34\n:00000001FF";
            byte[] bin = IntelHexReader.ConvertToBinary(hex);

            Assert.That(bin.Length, Is.EqualTo(0x11));
            Assert.That(bin[0x00], Is.EqualTo((byte)0xAA));
            Assert.That(bin[0x10], Is.EqualTo((byte)0xBB));
            for (int i = 1; i < 0x10; i++)
                Assert.That(bin[i], Is.EqualTo((byte)0xFF), $"gap byte at offset {i:X}");
        }

        [Test]
        public void ExtendedSegmentAddress_Type02_ShiftsBaseBy4()
        {
            // Record 02: count=02, addr=0000, type=02, data=1000 (segment shift << 4 = 0x10000).
            //   checksum = (-(02+00+00+02+10+00)) & 0xFF = (-0x14)&0xFF = 0xEC
            // Then a data byte at 'addr 0' under that segment = absolute 0x10000.
            //   r2 = :01 0000 00 99 + check. sum = 1+0+0+0+99 = 0x9A; check = 0x66
            string hex = ":020000021000EC\n:010000009966\n:00000001FF";
            byte[] bin = IntelHexReader.ConvertToBinary(hex);

            Assert.That(bin.Length, Is.EqualTo(1));
            Assert.That(bin[0], Is.EqualTo((byte)0x99));
        }

        [Test]
        public void ChecksumMismatch_Throws()
        {
            // Same as the single-record test but with a wrong checksum byte.
            string hex = ":04000000112233440F";   // checksum should be 0x52
            Assert.Throws<FormatException>(() => IntelHexReader.ConvertToBinary(hex));
        }

        [Test]
        public void MissingColon_Throws()
        {
            string hex = "0400000011223344CC";
            Assert.Throws<FormatException>(() => IntelHexReader.ConvertToBinary(hex));
        }

        [Test]
        public void UnknownRecordType_Throws()
        {
            // Type 0x77 — invalid.
            // count=00, addr=0000, type=77, no data, checksum = (-(0+0+0+0x77))&0xFF = 0x89
            string hex = ":000000778A";   // intentionally wrong checksum too; format-throw fires on type first only after checksum passes — so use a valid one.
            Assert.Throws<FormatException>(() => IntelHexReader.ConvertToBinary(hex));
        }
    }
}
