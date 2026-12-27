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
    /// Validates the field partition and the 144-bit extraction helpers.
    /// </summary>
    [TestFixture]
    public class MicroFieldPartitionTests
    {
        /// <summary>
        /// The partition must cover bits 143 down to 32 exactly once each - the same
        /// property the round-trip-proven ND500Fields.cs partition holds. Bits 31-0
        /// are the argument area (LARG / CSA_ADDRESS / SHORT_ARGUMENT overlays) and
        /// are deliberately NOT in the partition.
        /// </summary>
        [Test]
        public void Partition_Covers_Bits143To32_ExactlyOnce()
        {
            int[] coverage = new int[144];
            for (int i = 0; i < MicroFields.Partition.Length; i++)
            {
                MicroField field = MicroFields.Partition[i];
                Assert.That(field.LowBit, Is.GreaterThanOrEqualTo(32), field.Name);
                Assert.That(field.HighBit, Is.LessThan(144), field.Name);
                Assert.That(field.HighBit, Is.GreaterThanOrEqualTo(field.LowBit), field.Name);
                for (int bit = field.LowBit; bit <= field.HighBit; bit++)
                {
                    coverage[bit]++;
                }
            }
            for (int bit = 32; bit < 144; bit++)
            {
                Assert.That(coverage[bit], Is.EqualTo(1), $"bit {bit} coverage");
            }
            for (int bit = 0; bit < 32; bit++)
            {
                Assert.That(coverage[bit], Is.EqualTo(0), $"argument-area bit {bit} must not be in the partition");
            }
        }

        /// <summary>
        /// Spot-checks field positions against the ND500Fields.cs anchors.
        /// </summary>
        [Test]
        public void Partition_KnownAnchors_MatchReference()
        {
            Assert.That(MicroFields.Parity.HighBit, Is.EqualTo(143));
            Assert.That(MicroFields.AluTrue.HighBit, Is.EqualTo(141));
            Assert.That(MicroFields.AluTrue.LowBit, Is.EqualTo(137));
            Assert.That(MicroFields.ASel.HighBit, Is.EqualTo(134));
            Assert.That(MicroFields.ASel.LowBit, Is.EqualTo(125));
            Assert.That(MicroFields.DSel.LowBit, Is.EqualTo(106));
            Assert.That(MicroFields.Cond.HighBit, Is.EqualTo(88));
            Assert.That(MicroFields.Cond.LowBit, Is.EqualTo(84));
            Assert.That(MicroFields.SeqTrue.HighBit, Is.EqualTo(83), "SEQ_TRUE straddles the CS5/CS4 part boundary");
            Assert.That(MicroFields.SeqTrue.LowBit, Is.EqualTo(76));
            Assert.That(MicroFields.SeqFalse.HighBit, Is.EqualTo(73));
            Assert.That(MicroFields.SeqFalse.LowBit, Is.EqualTo(66), "SEQ_FALSE straddles the 64-bit storage boundary");
            Assert.That(MicroFields.ExFunc.LowBit, Is.EqualTo(32));
            Assert.That(MicroFields.CsaAddress.HighBit, Is.EqualTo(29));
            Assert.That(MicroFields.CsaAddress.LowBit, Is.EqualTo(16));
            Assert.That(MicroFields.Ea1Inh.HighBit, Is.EqualTo(30), "EA1INH = bit 30 (appendix-corrected; the chart reading was swapped)");
            Assert.That(MicroFields.Ea2Inh.HighBit, Is.EqualTo(31));
        }

        /// <summary>
        /// Insert followed by Extract round-trips across both storage boundaries
        /// (127/80 for Hi/Mid, 15/16 for Mid/Arg).
        /// </summary>
        [Test]
        public void Bits144_InsertExtract_RoundTrips_AcrossBoundaries()
        {
            ulong hi = 0;
            ulong mid = 0;
            ushort arg = 0;

            // ASEL (134-125) straddles the Hi field internally; SEQ_FALSE (73-66)
            // straddles Mid; LARG (31-0) straddles Mid/Arg.
            Bits144.Insert(ref hi, ref mid, ref arg, 134, 125, 0x2A5);
            Bits144.Insert(ref hi, ref mid, ref arg, 73, 66, 0xC7);
            Bits144.Insert(ref hi, ref mid, ref arg, 31, 0, 0xC0400000);

            Assert.That(Bits144.Extract(hi, mid, arg, in MicroFields.ASel), Is.EqualTo(0x2A5));
            Assert.That(Bits144.Extract(hi, mid, arg, in MicroFields.SeqFalse), Is.EqualTo(0xC7));
            Assert.That(Bits144.Extract(hi, mid, arg, in MicroFields.Larg), Is.EqualTo(0xC0400000));
            Assert.That(Bits144.Extract(hi, mid, arg, in MicroFields.CsaAddress), Is.EqualTo(0xC040 & 0x3FFF));
            Assert.That(arg, Is.EqualTo(0));
        }
    }
}
