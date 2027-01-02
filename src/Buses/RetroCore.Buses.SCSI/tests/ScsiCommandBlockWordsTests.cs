//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests
{
    /// <summary>
    /// The SCSI command block in words, each case read against the SCSI-2 draft X3T9.2/375R
    /// revision 10L (X3.131-1994): the table named in each test gives the byte layout.
    /// </summary>
    [TestFixture]
    public sealed class ScsiCommandBlockWordsTests
    {
        /// <summary>
        /// Table 122 READ(6): byte 1 bits 7-5 the logical unit, bits 4-0 and bytes 2-3 the 21-bit block
        /// address.
        /// </summary>
        [Test]
        public void Read6_TakesTheTopFiveAddressBitsFromByteOne()
        {
            byte[] b = { 0x08, 0x3F, 0x01, 0x02, 0x03, 0x00 };
            Assert.That(ScsiCommandBlockWords.Describe(b, 6), Is.EqualTo("logical unit 1, block 2031874, 3 blocks [08 3F 01 02 03 00]"));
        }

        /// <summary>
        /// Section 7.2.4: in a one-byte transfer length 0 means 256 blocks.
        /// </summary>
        [Test]
        public void Write6_ALengthOfZero_Is256Blocks()
        {
            byte[] b = { 0x0A, 0x00, 0x00, 0x10, 0x00, 0x00 };
            Assert.That(ScsiCommandBlockWords.Describe(b, 6), Is.EqualTo("logical unit 0, block 16, 256 blocks [0A 00 00 10 00 00]"));
        }

        /// <summary>
        /// Table 123 READ(10): bytes 2-5 the block address, bytes 7-8 the length; 0 is no data (7.2.4).
        /// </summary>
        [Test]
        public void Read10_AddressAndLength_AndZeroIsNoData()
        {
            byte[] b = { 0x28, 0x40, 0x12, 0x34, 0x56, 0x78, 0x00, 0x01, 0x00, 0x00 };
            Assert.That(ScsiCommandBlockWords.Describe(b, 10), Is.EqualTo("logical unit 2, block 305419896, 256 blocks [28 40 12 34 56 78 00 01 00 00]"));
            byte[] z = { 0x28, 0x00, 0x00, 0x00, 0x00, 0x05, 0x00, 0x00, 0x00, 0x00 };
            Assert.That(ScsiCommandBlockWords.Describe(z, 10), Is.EqualTo("logical unit 0, block 5, 0 blocks (no data) [28 00 00 00 00 05 00 00 00 00]"));
        }

        /// <summary>
        /// Table 304 READ(12): bytes 6-9 the transfer length.
        /// </summary>
        [Test]
        public void Read12_HasAFourByteLength()
        {
            byte[] b = { 0xA8, 0x00, 0x00, 0x00, 0x00, 0x07, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00 };
            Assert.That(ScsiCommandBlockWords.Describe(b, 12), Is.EqualTo("logical unit 0, block 7, 65536 blocks [A8 00 00 00 00 07 00 01 00 00 00 00]"));
        }

        /// <summary>
        /// Table 44 INQUIRY: EVPD, the page code and the allocation length; table 25: control bit 0 Link,
        /// bit 1 Flag.
        /// </summary>
        [Test]
        public void Inquiry_AndALinkedCommand()
        {
            byte[] b = { 0x12, 0x01, 0x80, 0x00, 0x24, 0x03 };
            Assert.That(ScsiCommandBlockWords.Describe(b, 6), Is.EqualTo("logical unit 0, EVPD 1, page 80h, up to 36 bytes back, linked with flag [12 01 80 00 24 03]"));
        }

        /// <summary>
        /// Section 7.2.1: groups 6 and 7 are vendor-specific, so only the bytes are shown; a block shorter
        /// than its group shows only its bytes too.
        /// </summary>
        [Test]
        public void VendorAndShortBlocks_ShowOnlyTheirBytes()
        {
            byte[] v = { 0xC1, 0x02 };
            Assert.That(ScsiCommandBlockWords.Describe(v, 2), Is.EqualTo("vendor-specific group, bytes only [C1 02]"));
            byte[] s = { 0x28, 0x00, 0x00 };
            Assert.That(ScsiCommandBlockWords.Describe(s, 3), Is.EqualTo("3 bytes, not the 10 this group has [28 00 00]"));
        }
    }
}
