//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// <see cref="MicroSparcCacheArrays"/> checked against the TI TMS390S10 microSPARC Reference Guide,
    /// chapters 5 and 6 and Table 11.1.
    /// </summary>
    [TestFixture]
    public class MicroSparcCacheArraysSpecTests
    {
        [Test]
        public void DataTag_KeepsPaTag26To11AndValid_PickedByVa10To4()
        {
            // Figure 5.2: bits 31:27 and 10:1 are not implemented and read as 0. 5.0.4: VA[10:4] picks the tag.
            MicroSparcCacheArrays caches = new MicroSparcCacheArrays();
            caches.WriteDataTag(0x7F0u, 0xFFFF_FFFFu);
            Assert.That(caches.ReadDataTag(0x7F0u), Is.EqualTo(0x07FF_F801u));
            Assert.That(caches.ReadDataTag(0x7FFu | 0xFFFF_F800u), Is.EqualTo(0x07FF_F801u), "only VA[10:4] is used");
            Assert.That(caches.ReadDataTag(0x7E0u), Is.EqualTo(0u), "the line before is another tag");
        }

        [Test]
        public void InstructionTag_KeepsPaTag26To12AndValid_PickedByVa11To5()
        {
            // Figure 6.2: bits 31:27 and 11:1 are not implemented. 6.0.4: VA[11:5] picks the tag.
            MicroSparcCacheArrays caches = new MicroSparcCacheArrays();
            caches.WriteInstructionTag(0xFE0u, 0xFFFF_FFFFu);
            Assert.That(caches.ReadInstructionTag(0xFE0u), Is.EqualTo(0x07FF_F001u));
            Assert.That(caches.ReadInstructionTag(0xFC0u), Is.EqualTo(0u));
        }

        [Test]
        public void DataArray_Is2KBytes_AndInstructionArray_Is4KBytes()
        {
            // 5.0.2: VA[10:0] addresses the data cache. 6.0.2: VA[11:2] addresses the instruction cache.
            MicroSparcCacheArrays caches = new MicroSparcCacheArrays();
            caches.WriteDataByte(0x7FFu, 0xA5);
            caches.WriteInstructionWord(0xFFCu, 0x1234_5678u);
            Assert.That(caches.ReadDataByte(0x0FFFu), Is.EqualTo(0xA5), "VA bit 11 is ignored");
            Assert.That(caches.ReadDataByte(0x3FFu), Is.EqualTo(0), "0x3FF is a different byte: the array is 2 KB, not 1 KB");
            Assert.That(caches.ReadInstructionWord(0x1FFCu), Is.EqualTo(0x1234_5678u), "VA bit 12 is ignored");
        }

        [Test]
        public void FlashClear_ResetsOnlyTheValidBitsOfItsOwnCache()
        {
            // Table 11.1, ASI 0x36 / 0x37: all valid bits of one cache are reset.
            MicroSparcCacheArrays caches = new MicroSparcCacheArrays();
            caches.WriteDataTag(0u, 0x0000_0801u);
            caches.WriteInstructionTag(0u, 0x0000_1001u);

            caches.FlashClearData();

            Assert.That(caches.ReadDataTag(0u), Is.EqualTo(0x0000_0800u), "the tag stays, the valid bit goes");
            Assert.That(caches.ReadInstructionTag(0u), Is.EqualTo(0x0000_1001u), "the instruction cache is untouched");

            caches.FlashClearInstruction();
            Assert.That(caches.ReadInstructionTag(0u), Is.EqualTo(0x0000_1000u));
        }
    }
}
