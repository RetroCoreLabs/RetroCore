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
    /// <summary>
    /// <see cref="MicroSparc2Caches"/> against chapters 6 and 7 and Table 55 of the microSPARC-II
    /// User's Manual (Rev 1.1, July 1994).
    /// </summary>
    [TestFixture]
    public sealed class MicroSparc2CachesSpecTests
    {
        [Test]
        public void DataTag_IsSelectedByVa12To4()
        {
            MicroSparc2Caches c = new MicroSparc2Caches();
            c.WriteDataTag(0x0000_0010u, 0xABCD_E0F1u & ~0x1000u);

            // Page 128: "Virtual address bits [12:4] will select one of the 512 tags".
            Assert.That(c.ReadDataTag(0xFFFF_E010u), Is.EqualTo(0xABCD_E0F1u & ~0x1000u));
            Assert.That(c.ReadDataTag(0x0000_0020u), Is.EqualTo(0u));
        }

        [Test]
        public void InstructionTag_IsSelectedByVa13To5()
        {
            MicroSparc2Caches c = new MicroSparc2Caches();
            c.WriteInstructionTag(0x0000_0020u, 0x1234_C001u);

            Assert.That(c.ReadInstructionTag(0xFFFF_C020u), Is.EqualTo(0x1234_C001u));
            Assert.That(c.ReadInstructionTag(0x0000_0010u), Is.EqualTo(0u), "VA bit 4 is inside the 32-byte line");
        }

        [Test]
        public void DataWord_IsBigEndianAtVa12To0()
        {
            MicroSparc2Caches c = new MicroSparc2Caches();
            c.WriteDataWord(0x0000_1FFCu, 0x0102_0304u);

            Assert.That(c.ReadDataWord(0x1234_3FFCu), Is.EqualTo(0x0102_0304u));
        }

        [Test]
        public void InstructionWord_IsSelectedByVa13To2()
        {
            MicroSparc2Caches c = new MicroSparc2Caches();
            c.WriteInstructionWord(0x0000_3FFCu, 0x8000_0001u);

            Assert.That(c.ReadInstructionWord(0xFFFF_FFFCu), Is.EqualTo(0x8000_0001u));
            Assert.That(c.ReadInstructionWord(0x0000_1FFCu), Is.EqualTo(0u));
        }

        [Test]
        public void ReservedTagBits_ReadBackAsWritten()
        {
            // ASSUMPTION, Ronny's decision of 2026-11-02: no document says what the R bits read
            // as; the SS5 PROM writes all ones and masks them off.
            MicroSparc2Caches c = new MicroSparc2Caches();
            c.WriteDataTag(0u, 0xFFFF_FFFFu);
            c.WriteInstructionTag(0u, 0xFFFF_FFFFu);

            Assert.That(c.ReadDataTag(0u), Is.EqualTo(0xFFFF_FFFFu));
            Assert.That(c.ReadInstructionTag(0u), Is.EqualTo(0xFFFF_FFFFu));
        }

        [Test]
        public void PageFlush_ClearsVInBothCaches_WhenVaAndContextMatch()
        {
            MicroSparc2Caches c = new MicroSparc2Caches();
            // Context 5, VA 0x00456000 page; data line index from VA 12:4, instruction from VA 13:5.
            uint va = 0x0045_6040u;
            c.WriteDataTag(va, (va & 0xFFFF_E000u) | (5u << 4) | 1u);
            c.WriteInstructionTag(va, (va & 0xFFFF_C000u) | (5u << 4) | 1u);

            c.FlushLine(MicroSparc2Caches.LineFlushType.Page, va, 5u);

            Assert.That(c.ReadDataTag(va) & 1u, Is.EqualTo(0u));
            Assert.That(c.ReadInstructionTag(va) & 1u, Is.EqualTo(0u));
            Assert.That(c.ReadDataTag(va) & 0xFFFF_E000u, Is.EqualTo(va & 0xFFFF_E000u), "the tag is kept");
        }

        [Test]
        public void PageFlush_OfAnotherPage_LeavesTheLine()
        {
            MicroSparc2Caches c = new MicroSparc2Caches();
            uint va = 0x0045_6040u;
            c.WriteDataTag(va, (va & 0xFFFF_E000u) | (5u << 4) | 1u);

            c.FlushLine(MicroSparc2Caches.LineFlushType.Page, va + 0x0010_0000u, 5u);

            Assert.That(c.ReadDataTag(va) & 1u, Is.EqualTo(1u));
        }

        // Table 55 (page 206), with S = the tag's ACC is 6 or 7 (SPARC V8 Table I-2, page 266,
        // "the supervisor tag bit", and page 250). The line is of context 5.
        [TestCase(MicroSparc2Caches.LineFlushType.Page, 5u, 5u, true)]
        [TestCase(MicroSparc2Caches.LineFlushType.Page, 5u, 6u, false)]
        [TestCase(MicroSparc2Caches.LineFlushType.Page, 6u, 6u, true)]
        [TestCase(MicroSparc2Caches.LineFlushType.Segment, 5u, 6u, false)]
        [TestCase(MicroSparc2Caches.LineFlushType.Segment, 7u, 6u, true)]
        [TestCase(MicroSparc2Caches.LineFlushType.Region, 5u, 6u, false)]
        [TestCase(MicroSparc2Caches.LineFlushType.Region, 7u, 6u, true)]
        [TestCase(MicroSparc2Caches.LineFlushType.Context, 5u, 5u, true)]
        [TestCase(MicroSparc2Caches.LineFlushType.Context, 5u, 6u, false)]
        [TestCase(MicroSparc2Caches.LineFlushType.Context, 6u, 5u, false)]
        [TestCase(MicroSparc2Caches.LineFlushType.User, 5u, 6u, true)]
        [TestCase(MicroSparc2Caches.LineFlushType.User, 6u, 5u, false)]
        public void Flush_FollowsTheSupervisorPagesAndTheContext(MicroSparc2Caches.LineFlushType type, uint acc, uint context, bool flushed)
        {
            MicroSparc2Caches c = new MicroSparc2Caches();
            uint va = 0x0045_6040u;
            c.WriteDataTag(va, (va & 0xFFFF_E000u) | (5u << 4) | (acc << 1) | 1u);
            c.WriteInstructionTag(va, (va & 0xFFFF_C000u) | (5u << 4) | (acc << 1) | 1u);

            c.FlushLine(type, va, context);

            Assert.That(c.ReadDataTag(va) & 1u, Is.EqualTo(flushed ? 0u : 1u), "data cache");
            Assert.That(c.ReadInstructionTag(va) & 1u, Is.EqualTo(flushed ? 0u : 1u), "instruction cache");
        }

        [Test]
        public void Flush_OfAnInvalidLine_DoesNothing()
        {
            MicroSparc2Caches c = new MicroSparc2Caches();

            Assert.DoesNotThrow(() => c.FlushLine(MicroSparc2Caches.LineFlushType.User, 0x40u, 0u));
        }
    }
}
