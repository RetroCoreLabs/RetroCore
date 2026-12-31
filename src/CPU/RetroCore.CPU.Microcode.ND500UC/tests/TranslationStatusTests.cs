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
    /// The status word of the memory management after a fault (NEC-01, 3.17.8.2). Drawing 5112 sheets 2 and 3 show how the later board makes the same bits.
    /// </summary>
    [TestFixture]
    public sealed class TranslationStatusTests
    {
        private const uint PagingOn = 1u << 3;
        private const uint SequentialOn = 1u << 6;
        private const uint NoParameterAccess = 1u << 6;
        private const uint NoWrite = 1u << 7;
        private const uint Page = 0x00002800;
        private const uint NotUsed = (uint)MmsStatus.Used | (1u << 28);
        private const uint Compared = NotUsed | (uint)(MmsStatus.Tsq0 | MmsStatus.Tsq1 | MmsStatus.Tsq2 | MmsStatus.Tsq3);

        /// <summary>
        /// A channel with the page in its buffer.
        /// </summary>
        private static MmsChannel Filled(uint segment)
        {
            MmsChannel channel = new MmsChannel(false) { Domr = 0, Adom = 0, Cseg = segment };
            channel.WriteProcc(PagingOn);
            channel.Translate(Page, false, false, out _);
            channel.TsbWrite(5);
            return channel;
        }

        /// <summary>
        /// The two protect violations come from two gates and are latched by the same clock pulse (5112 sheet 3, 4G and 3G), so one access can give both.
        /// </summary>
        /// <param name="protect">
        /// The protect bits of the segment.
        /// </param>
        /// <param name="write">
        /// True for a write.
        /// </param>
        /// <param name="alternative">
        /// True for an access in the alternative domain.
        /// </param>
        /// <param name="expected">
        /// The violations.
        /// </param>
        [TestCase(NoParameterAccess | NoWrite, true, true, MmsStatus.AltPv | MmsStatus.WrPv)]
        [TestCase(NoParameterAccess | NoWrite, true, false, MmsStatus.WrPv)]
        [TestCase(NoParameterAccess | NoWrite, false, true, MmsStatus.AltPv)]
        [TestCase(NoWrite, true, true, MmsStatus.WrPv)]
        [TestCase(NoParameterAccess, true, true, MmsStatus.AltPv)]
        public void ProtectViolations_AreIndependent(uint protect, bool write, bool alternative, MmsStatus expected)
        {
            MmsChannel channel = Filled(protect);
            Assert.That(channel.Translate(Page, write, alternative, out _), Is.EqualTo(MmsResult.Fault));
            Assert.That((MmsStatus)channel.Sts & (MmsStatus.AltPv | MmsStatus.WrPv | MmsStatus.Tsef), Is.EqualTo(expected));
            Assert.That(channel.Sts & Compared, Is.Zero, "the place is in use and all of it matches");
        }

        /// <summary>
        /// A place that has not been written since the buffer was cleared is not in use.
        /// </summary>
        [Test]
        public void EmptyPlace_IsNotUsed()
        {
            MmsChannel channel = Filled(0);
            channel.McntrWrite(1u << 4);
            channel.Translate(Page, false, false, out _);
            Assert.That(channel.Sts & NotUsed, Is.EqualTo(NotUsed));
        }

        /// <summary>
        /// The address was given to the same place as another one. The match bits tell which part of the two is different, 0 for a match.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <param name="domain">
        /// The domain.
        /// </param>
        /// <param name="differs">
        /// The parts that differ.
        /// </param>
        /// <param name="sequential">
        /// True to search the sequential part too.
        /// </param>
        [TestCase(Page ^ (1u << 24), 0u, MmsStatus.Tsq3, false)]                                    // address bits 24 to 26 are not in the hash
        [TestCase(Page, 1u << 6, MmsStatus.Tsq1, false)]                                            // nor are domain bits 6 and 7
        [TestCase(Page ^ (1u << 11) ^ (1u << 14) ^ (1u << 17) ^ (1u << 18), 0u, MmsStatus.Tsq2, false)]   // these four cancel each other in the hash
        [TestCase(Page ^ (1u << 24), 0u, MmsStatus.Tsq2 | MmsStatus.Tsq3, true)]                    // compared last with the place at the pointer, which holds 0
        public void PlaceInUse_MatchBitsTellWhatDiffers(uint address, uint domain, MmsStatus differs, bool sequential)
        {
            MmsChannel channel = Filled(0);
            int place = channel.PresentedIndex;
            channel.WriteProcc(PagingOn | (sequential ? SequentialOn : 0));
            channel.Domr = domain;
            Assert.That(channel.Translate(address, false, false, out _), Is.EqualTo(MmsResult.Fault));
            Assert.That(channel.PresentedIndex, Is.EqualTo(place), "the case needs two addresses with the same hash");
            Assert.That((MmsStatus)(channel.Sts & Compared), Is.EqualTo(differs));
        }
    }
}
