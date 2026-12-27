//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Microcode.ND5000UC;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Validates the generated microword field partition and the 128-bit extraction helpers.
    /// </summary>
    [TestFixture]
    public class MicroFieldPartitionTests
    {
        /// <summary>
        /// The partition must cover every bit 0..127 exactly once - the property that makes
        /// decode-reencode lossless.
        /// </summary>
        [Test]
        public void Partition_CoversAll128Bits_ExactlyOnce()
        {
            int[] coverage = new int[128];
            for (int i = 0; i < MicroFields.Partition.Length; i++)
            {
                MicroField field = MicroFields.Partition[i];
                Assert.That(field.LowBit, Is.GreaterThanOrEqualTo(0), field.Name);
                Assert.That(field.HighBit, Is.LessThan(128), field.Name);
                Assert.That(field.HighBit, Is.GreaterThanOrEqualTo(field.LowBit), field.Name);
                for (int bit = field.LowBit; bit <= field.HighBit; bit++)
                {
                    coverage[bit]++;
                }
            }
            for (int bit = 0; bit < 128; bit++)
            {
                Assert.That(coverage[bit], Is.EqualTo(1), $"bit {bit} coverage");
            }
        }

        /// <summary>
        /// Spot-checks field positions against MICROCODE-FIELDS.md / ND5000Fields.cs anchors.
        /// </summary>
        [Test]
        public void Partition_KnownAnchors_MatchReference()
        {
            Assert.That(MicroFields.AluTrue.HighBit, Is.EqualTo(127));
            Assert.That(MicroFields.AluTrue.LowBit, Is.EqualTo(122));
            Assert.That(MicroFields.SeqFalse.HighBit, Is.EqualTo(64), "SEQ_FALSE straddles the 63/64 boundary");
            Assert.That(MicroFields.SeqFalse.LowBit, Is.EqualTo(61));
            Assert.That(MicroFields.MemBit3.HighBit, Is.EqualTo(41), "split MEMORY op code bit 3");
            Assert.That(MicroFields.MemBits20.HighBit, Is.EqualTo(34), "split MEMORY op code bits 2-0");
            Assert.That(MicroFields.MemBits20.LowBit, Is.EqualTo(32));
            Assert.That(MicroFields.AbsAddr.HighBit, Is.EqualTo(31));
            Assert.That(MicroFields.AbsAddr.LowBit, Is.EqualTo(16));
            Assert.That(MicroFields.Orcon.HighBit, Is.EqualTo(5));
            Assert.That(MicroFields.Orcon.LowBit, Is.EqualTo(0));
        }

        /// <summary>
        /// Extraction and insertion must round-trip across all three layouts, including a
        /// field straddling the 63/64 boundary (SEQ_FALSE, bits 64-61).
        /// </summary>
        [Test]
        public void Bits128_ExtractInsert_RoundTripsAllLayouts()
        {
            // Alternating pattern makes shift errors visible.
            ulong hi = 0xA5A5_A5A5_A5A5_A5A5UL;
            ulong lo = 0x5A5A_5A5A_5A5A_5A5AUL;

            for (int i = 0; i < MicroFields.Partition.Length; i++)
            {
                MicroField field = MicroFields.Partition[i];
                ulong value = Bits128.Extract(hi, lo, in field);
                Assert.That(value, Is.LessThanOrEqualTo(field.MaxValue), field.Name);

                ulong hi2 = 0;
                ulong lo2 = 0;
                Bits128.Insert(ref hi2, ref lo2, field.HighBit, field.LowBit, value);
                Assert.That(Bits128.Extract(hi2, lo2, in field), Is.EqualTo(value), field.Name);
            }

            // Explicit straddle check: bits 64-61 pull bit 64 from hi and bits 63-61 from lo.
            ulong straddle = Bits128.Extract(hi, lo, 64, 61);
            ulong expected = ((hi & 1UL) << 3) | (lo >> 61);
            Assert.That(straddle, Is.EqualTo(expected));
        }

        /// <summary>
        /// Mnemonic tables must resolve documented anchor values from ND-05.022.1.
        /// </summary>
        [Test]
        public void Mnemonics_KnownAnchors_Resolve()
        {
            Assert.That(MicroMnemonics.TryLookup("ALU_TRUE_ALU", 13, out string aluAdd), Is.True);
            Assert.That(aluAdd, Is.EqualTo("ALU,A+B"));

            Assert.That(MicroMnemonics.TryLookup("ALU_TRUE_CARRY", 1, out string cryOne), Is.True);
            Assert.That(cryOne, Is.EqualTo("CRY,ONE"));

            Assert.That(MicroMnemonics.TryLookup("ALU_TRUE_ALU", 999, out _), Is.False);
            Assert.That(MicroMnemonics.TryLookup("NO_SUCH_FIELD", 0, out _), Is.False);
        }
    }
}
