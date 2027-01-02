//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Segment number ZERO in a logical address is NOT "segment 0" - it means
    /// "use the current segment register". These tests pin that, so nobody
    /// "fixes" it into a real defect later.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this file exists.</b> 2026-08-21: cpu-stat's <c>MON 422B GSWSP</c>
    /// was measured returning segment number <b>0</b>, and every frame then landed in
    /// "segment 0" and the walker reported a protect violation. The obvious suspicion was
    /// that our MMU model rejects segment 0 - segment 0 being the scratch segment, that
    /// would be a real bug. It does not, and these tests hold the line.</para>
    ///
    /// <para><b>The rule, from the manual, quoted.</b> NEC-01 "ND-500 course" §3.17.8.13,
    /// line 3099: <i>"if AD31-27 are all zero, SEG4-0 came from the segment register,
    /// bits 4-0. If AD31-27 are not all zero, SEG4-0 came from AD31-27 (the five most
    /// significant bits of the logical address)."</i></para>
    ///
    /// <para>So a logical address whose top five bits are zero is resolved through CSEG
    /// (ICSEG for the instruction channel, DCSEG for the data channel). GSWSP returning
    /// 0 is therefore a perfectly ordinary answer - it says "your scratch segment is the
    /// one your segment register already names".</para>
    ///
    /// <para><b>What this means for a reader chasing a segment-0 bug:</b> the defect is
    /// NOT here. Look at what CSEG actually holds, and at whether a capability/TSB entry
    /// exists for it. See
    /// ND500UC\docs\MON422-RETURN-PATH-MEASURED-2026-08-20.md §3h.</para>
    /// </remarks>
    [TestFixture]
    public sealed class SegmentZeroSemanticsTests
    {
        private const uint Page = 0x1234;       // arbitrary physical page for the TSB entry
        private const uint Offset = 0x0056;     // byte offset inside the page

        /// <summary>
        /// Builds a data channel with paging ON and CSEG set, then maps <paramref name="la"/>
        /// exactly the way the real TSB walker does.
        /// </summary>
        /// <remarks>
        /// CAUTION for anyone extending these tests: <c>Present(la)</c> does NOT compute the
        /// slot or the tag - it only latches LADDR (see its summary). Seeding the TSB from
        /// <c>PresentedIndex</c>/<c>PresentedTag</c> after a bare <c>Present</c> reads both as
        /// ZERO, and a test written that way silently compares 0 to 0 and "passes" while
        /// measuring nothing. The first draft of this file did exactly that.
        ///
        /// The real sequence, which this mirrors: the first <c>Translate</c> misses and FAULTS,
        /// which latches the presented slot and tag; <c>TsbWrite</c> then installs the entry at
        /// that slot with that tag and UNLOCKS the channel (NEC-01 3.17.8.2, "Locked bits are
        /// unlocked when ... the TSB is written into"); the second <c>Translate</c> hits.
        /// </remarks>
        private static MmsChannel MappedChannel(uint la, uint cseg)
        {
            MmsChannel ch = new MmsChannel(false);
            ch.Reset();
            ch.Con1Write(0xF8);                 // 370B, as 000645B at the start
            ch.Procc = MmsChannel.ProccPon;     // paging ON
            ch.Domr = 0;
            ch.Cseg = cseg;                     // bits 7/6 clear => write + parameter permitted

            MmsResult first = ch.Translate(la, false, false, out _);
            Assert.That(first, Is.EqualTo(MmsResult.Fault),
                "an empty TSB must fault first - that fault is what latches the slot and tag");

            ch.Con1Write(0xF8);
            ch.TsbWrite(Page);                  // installs at the presented slot, unlocks
            return ch;
        }

        /// <summary>Slot and tag that a logical address resolves to, obtained the only
        /// way the channel exposes them: by faulting on it.</summary>
        private static void SlotAndTag(uint la, uint cseg, out int slot, out uint tag)
        {
            MmsChannel ch = new MmsChannel(false);
            ch.Reset();
            ch.Con1Write(0xF8);                 // 370B, as 000645B at the start
            ch.Procc = MmsChannel.ProccPon;
            ch.Domr = 0;
            ch.Cseg = cseg;
            ch.Translate(la, false, false, out _);
            slot = ch.PresentedIndex;
            tag = ch.PresentedTag;
            Assert.That(tag, Is.Not.EqualTo(0u),
                "a faulted translate must latch a non-zero tag - a zero tag means the " +
                "measurement did not happen and any comparison against it is meaningless");
        }

        /// <summary>
        /// A logical address with SEGMENT FIELD ZERO must resolve through CSEG: it must land
        /// on the SAME slot with the SAME tag as an address that names that segment outright.
        /// That equivalence is the whole content of the manual rule.
        /// </summary>
        [Test]
        public void SegmentFieldZero_ResolvesThroughCseg_SameSlotAsNamingItExplicitly()
        {
            const uint cseg = 5;
            const uint laZeroSeg = (0u << 27) | (7u << 11) | Offset;   // top 5 bits ZERO
            const uint laNamed = (cseg << 27) | (7u << 11) | Offset;   // names segment 5

            SlotAndTag(laZeroSeg, cseg, out int slotZero, out uint tagZero);
            SlotAndTag(laNamed, cseg, out int slotNamed, out uint tagNamed);

            Assert.That(tagZero, Is.EqualTo(tagNamed),
                "segment field 0 must hash with SEG4-0 taken from CSEG (NEC-01 3.17.8.13 line 3099), " +
                "so it must produce the same tag as naming that segment explicitly");
            Assert.That(slotZero, Is.EqualTo(slotNamed), "and therefore the same TSB slot");
        }

        /// <summary>
        /// The positive case a "segment 0 is invalid" guard would break: a segment-field-zero
        /// address must TRANSLATE once its entry is mapped. GSWSP handing back 0 must be usable.
        /// </summary>
        [Test]
        public void SegmentFieldZero_TranslatesSuccessfully_NotRejected()
        {
            const uint la = (0u << 27) | (7u << 11) | Offset;
            MmsChannel ch = MappedChannel(la, 5);

            MmsResult r = ch.Translate(la, false, false, out uint physical);

            Assert.That(r, Is.EqualTo(MmsResult.Hit),
                "a segment-field-zero address with a valid TSB entry must translate - " +
                "segment 0 is the scratch segment and MUST work");
            Assert.That(physical, Is.EqualTo((Page << 11) | Offset), "physical = page << 11 | offset");
        }

        /// <summary>
        /// A WRITE through a segment-field-zero mapping must be permitted when CSEG says so -
        /// the case that matters for cpu-stat, whose stack frames are written, not just read.
        /// </summary>
        [Test]
        public void SegmentFieldZero_WriteIsPermitted_WhenCsegAllowsIt()
        {
            const uint la = (0u << 27) | (7u << 11) | Offset;
            MmsChannel ch = MappedChannel(la, 5);        // CSEG bit 7 clear => write permitted

            MmsResult r = ch.Translate(la, true, false, out uint physical);

            Assert.That(r, Is.EqualTo(MmsResult.Hit),
                "writing a segment-field-zero address must be allowed when CSEG permits writes");
            Assert.That(physical, Is.EqualTo((Page << 11) | Offset));
        }

        /// <summary>
        /// The mirror arm: a NON-zero segment field is used as-is and CSEG must not
        /// participate. Pins both arms so neither can be simplified away.
        /// </summary>
        [Test]
        public void NonZeroSegmentField_IsUsedAsIs_NotReplacedByCseg()
        {
            const uint laSeg9 = (9u << 27) | (7u << 11) | Offset;

            SlotAndTag(laSeg9, 3, out int slotA, out uint tagA);
            SlotAndTag(laSeg9, 17, out int slotB, out uint tagB);

            Assert.That(tagA, Is.EqualTo(tagB), "with a non-zero segment field, CSEG must NOT affect the tag");
            Assert.That(slotA, Is.EqualTo(slotB), "nor the slot");

            const uint laSegZero = (0u << 27) | (7u << 11) | Offset;
            SlotAndTag(laSegZero, 3, out _, out uint tagZeroCseg3);

            Assert.That(tagZeroCseg3, Is.Not.EqualTo(tagA),
                "segment field 0 (-> CSEG 3) and segment field 9 must not collide");
        }

        /// <summary>
        /// Segment field 0 follows CSEG when CSEG CHANGES - the resolution is dynamic, not a
        /// constant folded in at reset.
        /// </summary>
        [Test]
        public void SegmentFieldZero_FollowsCsegWhenItChanges()
        {
            const uint la = (0u << 27) | (7u << 11) | Offset;

            SlotAndTag(la, 2, out _, out uint tagCseg2);
            SlotAndTag(la, 11, out _, out uint tagCseg11);

            Assert.That(tagCseg11, Is.Not.EqualTo(tagCseg2),
                "the same segment-field-zero address must resolve differently when CSEG changes");
        }
    }
}
