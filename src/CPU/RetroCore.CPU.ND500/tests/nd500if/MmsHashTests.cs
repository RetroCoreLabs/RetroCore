//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Microcode.ND500UC;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.nd500if
{
    /// <summary>
    /// The TSB hashing algorithm of NEC-01 §3.17.8.13, pinned group by group.
    /// </summary>
    /// <remarks>
    /// <para>WHY THIS EXISTS (2026-08-22). The engine's hash was written from a
    /// guess, with a comment claiming the manual's table was "OCR-garbled" and
    /// that the exact spread was "behaviorally invisible because the same
    /// function fills and looks up". Both claims were wrong:</para>
    /// <list type="number">
    /// <item>the table is perfectly legible in NEC-01 §3.17.8.13;</item>
    /// <item>a wrong hash IS invisible for a single lookup, but it decides
    /// COLLISION behaviour - and two addresses that collide in the hashed
    /// section evict each other forever, which is exactly how a real boot
    /// strands itself.</item>
    /// </list>
    /// <para>The printed table, bit 7 on the left down to bit 0:</para>
    /// <code>
    /// A | AD22 AD11 AD16 AD15 AD14 AD13 AD12 AD11
    /// B | AD20 AD21 SEG4 SEG3 SEG2 SEG1 SEG0 AD17
    /// C | AD23 AD14 AD20 AD19 AD18 PRCC2 PRCC1 PRCC0
    /// D | AD15 AD16 DOM0 DOM1 DOM2 DOM3 DOM4 DOM5
    /// </code>
    /// <para>The oddities are REAL and each has its own test below so nobody
    /// "tidies" them into contiguous slices again: A uses AD11 TWICE, B lists
    /// AD20 before AD21, C repeats AD20/AD14 from other groups, and D holds the
    /// domain bits in REVERSE order with its address bits at the TOP.</para>
    /// <para>The index is reached through the real <see cref="MmsChannel.Translate"/>
    /// path (a miss latches the slot in <see cref="MmsChannel.PresentedIndex"/>),
    /// so these tests pin the behaviour the engine actually uses - not a
    /// test-only accessor that could drift away from it.</para>
    /// </remarks>
    [TestFixture]
    public class MmsHashTests
    {
        /// <summary>Paging on, so Translate hashes instead of bypassing.</summary>
        private const uint Pon = 1u << 3;

        /// <summary>
        /// The value the microprogram gives control register 1 at the start (000644B, 000645B) and when it leaves the walk (011341B, 011342B): bit 3 ends the
        /// blocking of the channel, bit 4 lets a fault trap.
        /// </summary>
        private const uint FreeAndTrapOn = 0xF8;            // 370B

        /// <summary>Builds a data channel with paging on and the given registers.</summary>
        private static MmsChannel Channel(uint procc = 0, uint domr = 0, uint cseg = 0)
        {
            MmsChannel ch = new MmsChannel(false);
            ch.Con1Write(FreeAndTrapOn);
            ch.Procc = Pon | procc;
            ch.Domr = domr;
            ch.Cseg = cseg;
            return ch;
        }

        /// <summary>
        /// Drives one logical address through the channel and returns the hashed
        /// slot the hardware selected. An empty TSB always misses, and a miss
        /// latches the presented slot.
        /// </summary>
        private static int SlotOf(MmsChannel ch, uint la)
        {
            MmsResult r = ch.Translate(la, false, false, out _);
            Assert.That(r, Is.EqualTo(MmsResult.Fault), "an empty TSB must miss");
            int slot = ch.PresentedIndex;
            // End the blocking, so that the next call in a test hashes again, and empty the buffer.
            ch.Con1Write(FreeAndTrapOn);
            ch.McntrWrite(1u << 4);
            return slot;
        }

        // ── Group A: AD22 AD11 AD16 AD15 AD14 AD13 AD12 AD11 ──

        [Test]
        public void GroupA_Ad22_LandsOnBit7()
        {
            // AD22 alone: A = 0x80, B = C = D = 0.
            Assert.That(SlotOf(Channel(), 1u << 22), Is.EqualTo(0x80));
        }

        [Test]
        public void GroupA_Ad12_LandsOnBit1()
        {
            Assert.That(SlotOf(Channel(), 1u << 12), Is.EqualTo(0x02));
        }

        [Test]
        public void GroupA_Ad11_AppearsTwice_Bits6And0()
        {
            // THE ODDITY: AD11 is listed at BOTH bit 6 and bit 0 of group A, so a
            // lone AD11 contributes 0x40 | 0x01 = 0x41. A contiguous AD18-11
            // slice would give 0x01. Do not "fix" this.
            Assert.That(SlotOf(Channel(), 1u << 11), Is.EqualTo(0x41));
        }

        // ── Group B: AD20 AD21 SEG4 SEG3 SEG2 SEG1 SEG0 AD17 ──

        [Test]
        public void GroupB_Ad21AndAd20_AreSwapped()
        {
            // THE ODDITY: the table lists AD20 at bit 7 and AD21 at bit 6 - the
            // higher address bit takes the LOWER hash bit.
            // AD20 also appears in group C at bit 5, so a lone AD20 gives
            // 0x80 ^ 0x20 = 0xA0. AD21 appears only here: 0x40.
            Assert.That(SlotOf(Channel(), 1u << 20), Is.EqualTo(0xA0), "AD20: B bit7 ^ C bit5");
            Assert.That(SlotOf(Channel(), 1u << 21), Is.EqualTo(0x40), "AD21: B bit6 only");
        }

        [Test]
        public void GroupB_SegmentFromLogicalAddress_LandsOnBits5To1()
        {
            // AD31-27 non-zero -> SEG4-0 comes from the logical address itself.
            // Segment 1 -> SEG0 -> bit 1.
            Assert.That(SlotOf(Channel(), 1u << 27), Is.EqualTo(0x02));
            // Segment 16 (SEG4) -> bit 5.
            Assert.That(SlotOf(Channel(), 16u << 27), Is.EqualTo(0x20));
        }

        [Test]
        public void GroupB_SegmentZero_TakesTheSegmentRegisterInstead()
        {
            // AD31-27 all zero -> SEG4-0 comes from CSEG bits 4-0 (§3.17.8.13).
            // CSEG = 0x21: protect bit 5 set (ignored) + segment 1 -> bit 1.
            Assert.That(SlotOf(Channel(cseg: 0x21), 0u), Is.EqualTo(0x02));
            // And CSEG's high protect bits must NOT leak into the hash.
            Assert.That(SlotOf(Channel(cseg: 0xE0), 0u), Is.EqualTo(0x00));
        }

        // ── Group C: AD23 AD14 AD20 AD19 AD18 PRCC2 PRCC1 PRCC0 ──

        [Test]
        public void GroupC_Ad23_LandsOnBit7()
        {
            Assert.That(SlotOf(Channel(), 1u << 23), Is.EqualTo(0x80));
        }

        [Test]
        public void GroupC_Ad14_AppearsInBothAAndC()
        {
            // AD14 is at group A bit 3 (0x08) and group C bit 6 (0x40).
            Assert.That(SlotOf(Channel(), 1u << 14), Is.EqualTo(0x48));
        }

        [Test]
        public void GroupC_ProcessNumber_LandsOnBits2To0()
        {
            Assert.That(SlotOf(Channel(procc: 1), 0u), Is.EqualTo(0x01));
            Assert.That(SlotOf(Channel(procc: 4), 0u), Is.EqualTo(0x04));
            Assert.That(SlotOf(Channel(procc: 7), 0u), Is.EqualTo(0x07));
        }

        // ── Group D: AD15 AD16 DOM0 DOM1 DOM2 DOM3 DOM4 DOM5 ──

        [Test]
        public void GroupD_DomainBits_AreReversed()
        {
            // THE ODDITY: DOM0 sits at bit 5 and DOM5 at bit 0 - the domain is
            // bit-reversed into the group.
            Assert.That(SlotOf(Channel(domr: 1), 0u), Is.EqualTo(0x20), "DOM0 -> bit 5");
            Assert.That(SlotOf(Channel(domr: 2), 0u), Is.EqualTo(0x10), "DOM1 -> bit 4");
            Assert.That(SlotOf(Channel(domr: 32), 0u), Is.EqualTo(0x01), "DOM5 -> bit 0");
        }

        [Test]
        public void GroupD_DomainBits6And7_DoNotParticipate()
        {
            // The table names DOM0-DOM5 only; the register is 8 bits.
            Assert.That(SlotOf(Channel(domr: 64), 0u), Is.EqualTo(0x00));
            Assert.That(SlotOf(Channel(domr: 128), 0u), Is.EqualTo(0x00));
        }

        [Test]
        public void GroupD_Ad15AndAd16_SitAtTheTopAndAlsoAppearInGroupA()
        {
            // AD15: group A bit 4 (0x10) ^ group D bit 7 (0x80) = 0x90.
            Assert.That(SlotOf(Channel(), 1u << 15), Is.EqualTo(0x90));
            // AD16: group A bit 5 (0x20) ^ group D bit 6 (0x40) = 0x60.
            Assert.That(SlotOf(Channel(), 1u << 16), Is.EqualTo(0x60));
        }

        // ── The measured boot case ──

        [Test]
        public void TheTwoCpuStatAddresses_BothHashToSlot7()
        {
            // Measured in boot gate 5 (2026-08-22): cpu-stat livelocks because
            // these two logical addresses collide in the hashed TSB and evict
            // each other. With PROCC low bits = 7, DOMR = 0 and CSEG = 0x20
            // (protect bits only, segment field zero) BOTH land on slot 7 - and
            // they do so under the MANUAL's algorithm, not just ours. That is
            // why the collision is real on hardware too, and why the sequential
            // TSB section is the only thing that can resolve it.
            MmsChannel ch = Channel(procc: 7, cseg: 0x20);
            Assert.That(SlotOf(ch, 0x0800164Cu), Is.EqualTo(7), "cpu-stat's own segment");
            Assert.That(SlotOf(ch, 0x00000030u), Is.EqualTo(7), "segment 0 via CSEG");
        }

        // ── The model's own inconsistency ──

        /// <summary>PROCC bit 6 FAS2 - enables the sequential TSB.</summary>
        private const uint Fas2 = 1u << 6;

        [Test]
        public void CollisionRefill_GoesToTheSequentialSection_NotTheHashedSlot()
        {
            // NEC-01 §3.17.8.15: "Either the computed index for the hashed part
            // of TSB is read, or ISTSB/DSTSB. This depends upon the value of bit
            // 13 (FAS2A) ... If this bit is 1, ISNSB/DTSNB is read."
            //
            // FAS2A means the sequential section was searched and missed, which
            // only happens on a HASHED COLLISION - so the hardware routes a
            // collision's refill into the sequential section by itself, and the
            // microcode never says where the entry goes.
            //
            // Before this was modelled, both writes went to the hashed slot and
            // the two addresses evicted each other forever (measured: 45580 walks
            // stuck on one instruction in boot gate 5).
            MmsChannel ch = Channel(procc: 7 | Fas2, cseg: 0x20);

            // First address: no collision yet, so it takes the hashed slot.
            ch.Translate(0x0800164Cu, false, false, out _);
            Assert.That((ch.Sts & MmsChannel.StsFas2A), Is.Zero, "empty slot: no collision");
            ch.Con1Write(FreeAndTrapOn);
            ch.TsbWrite(0x0FF2);
            Assert.That(ch.LastWriteSlot, Is.EqualTo(7), "first entry takes the hashed slot");

            // Second address hashes to the same slot, which is now occupied by a
            // different tag -> the sequential section is searched and misses.
            MmsResult r = ch.Translate(0x00000030u, false, false, out _);
            Assert.That(r, Is.EqualTo(MmsResult.Fault));
            Assert.That((ch.Sts & MmsChannel.StsFas2A), Is.Not.Zero,
                "a hashed collision with FAS2 on must set FAS2A");

            // ...so its refill must NOT overwrite the hashed slot.
            ch.Con1Write(FreeAndTrapOn);
            ch.TsbWrite(0x01A6);
            Assert.That(ch.LastWriteSlot, Is.EqualTo(256), "sequential section, slot STSB=0");
            Assert.That(ch.PresentedIndex, Is.EqualTo(7), "the hashed index is still 7");
        }

        [Test]
        public void SequentialEntry_IsOnlyFoundOnceStsbIsRaisedPastIt()
        {
            // STSB is the SEARCH BOUND: "0 means that the sequential buffer is
            // empty ... must be set and updated by software (micro program)"
            // (§3.17.8.14). The microcode raises it at 012171B/012175B, on the
            // 012170B arm.
            //
            // So placing the entry correctly is NOT sufficient - with STSB still
            // 0 the search never looks at it. This test pins BOTH halves, and is
            // why modelling the write slot alone cannot clear the livelock.
            MmsChannel ch = Channel(procc: 7 | Fas2, cseg: 0x20);
            ch.Translate(0x0800164Cu, false, false, out _);
            ch.Con1Write(FreeAndTrapOn);
            ch.TsbWrite(0x0FF2);
            ch.Translate(0x00000030u, false, false, out _);
            ch.Con1Write(FreeAndTrapOn);
            ch.TsbWrite(0x01A6);

            // The retry below faults again and blocks the channel, so bit 3 of control
            // register 1 must end that before the next one. McntrWrite is not the way:
            // it would CLEAR the whole TSB and destroy the entries under test.
            ch.Con1Write(FreeAndTrapOn);

            // STSB is still 0: the entry exists but is out of bounds for the search.
            Assert.That(ch.Translate(0x00000030u, false, false, out _), Is.EqualTo(MmsResult.Fault),
                "STSB=0 leaves the sequential entry unreachable");
            Assert.That(ch.SequentialHits, Is.Zero);
            ch.Con1Write(FreeAndTrapOn);

            // Raise STSB past it, as 012175B does, and it becomes findable.
            ch.Stsb = 1;
            Assert.That(ch.Translate(0x00000030u, false, false, out _), Is.EqualTo(MmsResult.Hit),
                "STSB=1 brings sequential slot 0 into the search");
            Assert.That(ch.SequentialHits, Is.EqualTo(1));

            // And the first address still lives in the hashed slot - both are now
            // resident at once, which is the whole point of the sequential section.
            Assert.That(ch.Translate(0x0800164Cu, false, false, out _), Is.EqualTo(MmsResult.Hit),
                "the collision victim was never evicted");
        }
    }
}
