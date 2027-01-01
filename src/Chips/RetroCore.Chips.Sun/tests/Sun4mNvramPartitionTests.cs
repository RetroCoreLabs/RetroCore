//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The bytes <see cref="Sun4mNvramLayout"/> writes, against the NVRAM format in the Linux on Power Architecture
    /// Reference (LoPAR), chapter "Non-Volatile Memory".
    /// </summary>
    [TestFixture]
    public sealed class Sun4mNvramPartitionTests
    {
        private const int PartitionsEnd = 0x1FD0;
        private const int Idprom = 0x1FD8;

        private static byte[] Seeded(params string[] settings)
        {
            byte[] nvram = new byte[0x2000];
            Array.Fill(nvram, (byte)0xEE);
            Sun4mNvramLayout.Seed(nvram, 0x80, null, settings);
            return nvram;
        }

        /// <summary>
        /// "Every system NVRAM must contain a System NVRAM partition with the NVRAM partition name = common", here the first in the memory.
        /// </summary>
        [Test]
        public void SettingsPartition_IsFirst_AndNamedCommon()
        {
            byte[] nvram = Seeded();
            Assert.That(nvram[0], Is.EqualTo(0x70));
            Assert.That(Encoding.ASCII.GetString(nvram, 4, 12), Is.EqualTo("common\0\0\0\0\0\0"));
        }

        /// <summary>
        /// The checksum worked out by hand. 70h + 01h + 00h + "common" (63 6F 6D 6D 6F 6E, together 289h) is 2FAh; the
        /// two carries added back give FCh.
        /// </summary>
        [Test]
        public void SettingsPartition_ChecksumAddsTheCarriesBack()
        {
            byte[] nvram = Seeded();
            Assert.That(nvram[2], Is.EqualTo(0x01), "length, high byte first: 100h blocks of 16 bytes");
            Assert.That(nvram[3], Is.EqualTo(0x00));
            Assert.That(nvram[1], Is.EqualTo(0xFC));
        }

        /// <summary>
        /// "All unused NVRAM space must be included in a signature = 0x7F Free Space NVRAM partition", named 77h twelve times.
        /// </summary>
        [Test]
        public void TheRest_IsOneFreePartition()
        {
            byte[] nvram = Seeded();
            int free = ((nvram[2] << 8) | nvram[3]) * 16;
            Assert.That(nvram[free], Is.EqualTo(0x7F));
            for (int i = 4; i < 16; i++) Assert.That(nvram[free + i], Is.EqualTo(0x77), "name, byte " + i);
            int blocks = (nvram[free + 2] << 8) | nvram[free + 3];
            Assert.That(free + blocks * 16, Is.EqualTo(PartitionsEnd));

            // 7Fh + 00h + FDh + 12 * 77h = 710h; 07h + 10h = 17h.
            Assert.That(blocks, Is.EqualTo(0xFD));
            Assert.That(nvram[free + 1], Is.EqualTo(0x17));
            for (int i = free + 16; i < PartitionsEnd; i++) Assert.That(nvram[i], Is.Zero, "free space at " + i);
        }

        /// <summary>
        /// "The data area must be terminated with at least two NULL characters."
        /// </summary>
        [Test]
        public void Settings_EndWithTwoZeros()
        {
            byte[] nvram = Seeded("auto-boot?=false", "input-device=ttya");
            const string expected = "auto-boot?=false\0input-device=ttya\0\0";
            Assert.That(Encoding.ASCII.GetString(nvram, 16, expected.Length), Is.EqualTo(expected));
        }

        /// <summary>
        /// The longest list that fits fills the partition up to its two zeros, and one byte more is refused.
        /// </summary>
        [Test]
        public void Settings_FillThePartitionAndNotMore()
        {
            const int data = 0x1000 - 16;
            string longest = "nvramrc=" + new string('x', data - 2 - 8);
            byte[] nvram = Seeded(longest);
            Assert.That(nvram[0x1000 - 3], Is.EqualTo((byte)'x'));
            Assert.That(nvram[0x1000 - 2], Is.Zero);
            Assert.That(nvram[0x1000 - 1], Is.Zero);
            Assert.That(nvram[0x1000], Is.EqualTo(0x7F), "the next header is whole");
            Assert.That(() => Seeded(longest + "x"), Throws.ArgumentException);
        }

        /// <summary>
        /// A name has 1 to 31 printable characters, no capitals and none of / \ : [ ] @; a value has no 00h and no FFh.
        /// </summary>
        /// <param name="setting">
        /// A setting the format does not allow.
        /// </param>
        [TestCase("no-equals-sign")]
        [TestCase("=value")]
        [TestCase("Input-device=ttya")]
        [TestCase("input device=ttya")]
        [TestCase("a/b=1")]
        [TestCase("a@b=1")]
        [TestCase("abcdefghijklmnopqrstuvwxyz-12345=1")]
        [TestCase("boot-file=a\0b")]
        [TestCase("boot-file=\u00FF")]
        public void Settings_InAWrongForm_AreRefused(string setting)
        {
            Assert.That(() => Seeded(setting), Throws.ArgumentException);
        }

        /// <summary>
        /// The longest name, signs a name may have, and a value with the signs only a name may not have.
        /// </summary>
        /// <param name="setting">
        /// A setting the format allows.
        /// </param>
        [TestCase("abcdefghijklmnopqrstuvwxyz-1234=1")]
        [TestCase("screen-#columns=80")]
        [TestCase("boot-device=/iommu/sbus:A[1]@2=3")]
        [TestCase("boot-file=")]
        public void Settings_InTheRightForm_AreWritten(string setting)
        {
            byte[] nvram = Seeded(setting);
            Assert.That(Encoding.ASCII.GetString(nvram, 16, setting.Length + 2), Is.EqualTo(setting + "\0\0"));
        }

        /// <summary>
        /// The address of the caller and the last three bytes of it as the serial number; the clock is left alone.
        /// </summary>
        [Test]
        public void Idprom_HasTheAddressOfTheCaller()
        {
            byte[] nvram = new byte[0x2000];
            Array.Fill(nvram, (byte)0xEE);
            byte[] mac = { 0x02, 0x03, 0x04, 0x05, 0x06, 0x07 };
            Sun4mNvramLayout.Seed(nvram, 0x72, mac);
            Assert.That(nvram.AsSpan(Idprom + 2, 6).ToArray(), Is.EqualTo(mac));
            Assert.That(nvram.AsSpan(Idprom + 12, 3).ToArray(), Is.EqualTo(new byte[] { 0x05, 0x06, 0x07 }));
            Assert.That(SunIdpromBlob.VerifyChecksum(nvram.AsSpan(Idprom, 32).ToArray()), Is.True);
            for (int i = 0x1FF8; i < 0x2000; i++) Assert.That(nvram[i], Is.EqualTo(0xEE));
        }

        /// <summary>
        /// A memory too small and an address of the wrong length are refused.
        /// </summary>
        [Test]
        public void WrongSizes_AreRefused()
        {
            Assert.That(() => Sun4mNvramLayout.Seed(new byte[0x1FF7], 0x80), Throws.ArgumentException);
            Assert.That(() => Sun4mNvramLayout.Seed(new byte[0x2000], 0x80, new byte[5]), Throws.ArgumentException);
        }
    }
}
