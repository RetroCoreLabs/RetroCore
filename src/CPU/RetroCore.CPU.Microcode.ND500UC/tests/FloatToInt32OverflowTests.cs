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
    /// <see cref="Float500.ToInt32"/> (EX,CTI, single form): what comes out of a number that does not fit, and when overflow is reported.
    /// </summary>
    /// <remarks>
    /// The bus takes bits 0 to 31 of the adder, which has 64, so the result is the low 32 bits of the whole number and is never held at the largest
    /// integer. There is overflow when bits 31 to 63 are not all 0, or for a negative number not all 1 (5014 sheet 2, 17G with 25G, 26B, 25B and 22C).
    /// </remarks>
    [TestFixture]
    public sealed class FloatToInt32OverflowTests
    {
        /// <summary>
        /// Builds ND single-precision bits for the value <c>0.5 * 2^actualExp</c>, which is
        /// <c>2^(actualExp-1)</c>, with a zero mantissa.
        /// </summary>
        /// <param name="actualExp">
        /// The unbiased exponent.
        /// </param>
        /// <returns>
        /// The ND single bit pattern.
        /// </returns>
        private static uint SingleBits(int actualExp)
        {
            // ExpBias is 256 and the exponent field sits at bit 22 (mask 0x7FC00000).
            uint eField = (uint)(actualExp + 256);
            return eField << 22;
        }

        /// <summary>
        /// The exponent arithmetic in <see cref="SingleBits"/> is itself checked, so a failure
        /// below cannot be my own format error masquerading as a conversion defect.
        /// </summary>
        [Test]
        public void SingleBits_ProducesTheValueTheOtherTestsAssume()
        {
            Assert.That(Float500.ToDouble(SingleBits(4)), Is.EqualTo(8.0), "0.5 * 2^4 = 8");
            Assert.That(Float500.ToDouble(SingleBits(32)), Is.EqualTo(2147483648.0), "0.5 * 2^32 = 2^31");
            Assert.That(Float500.ToDouble(SingleBits(33)), Is.EqualTo(4294967296.0), "0.5 * 2^33 = 2^32");
            Assert.That(Float500.ToDouble(SingleBits(34)), Is.EqualTo(8589934592.0), "0.5 * 2^34 = 2^33");
        }

        /// <summary>
        /// A value that fits converts exactly and reports no overflow.
        /// </summary>
        [Test]
        public void InRange_ConvertsExactly_NoOverflow()
        {
            int v = Float500.ToInt32(SingleBits(4), out bool overflow);
            Assert.That(v, Is.EqualTo(8), "0.5 * 2^4 = 8");
            Assert.That(overflow, Is.False, "8 is representable");
        }

        /// <summary>
        /// Exactly 2^31 gives the bits of <c>int.MinValue</c>, and is one too large for a signed word. The negative number is the lowest integer and fits.
        /// </summary>
        [Test]
        public void ExactlyTwoToThe31_OverflowsOnlyWhenPositive()
        {
            int v = Float500.ToInt32(SingleBits(32), out bool overflow);
            Assert.That((v, overflow), Is.EqualTo((int.MinValue, true)));
            v = Float500.ToInt32(SingleBits(32) | Float500.Sign, out overflow);
            Assert.That((v, overflow), Is.EqualTo((int.MinValue, false)));
        }

        /// <summary>
        /// From 2^32 on the low 32 bits are 0, and overflow is reported for both signs. From an exponent of 63 the number is not shifted any more, and its
        /// leading 1 stays in bit 62.
        /// </summary>
        [Test]
        public void EveryExponentAbove32_ReportsOverflow_BothSigns()
        {
            for (int actualExp = 33; actualExp <= 255; actualExp++)
            {
                uint bits = SingleBits(actualExp);
                int positive = Float500.ToInt32(bits, out bool overflowPositive);
                int negative = Float500.ToInt32(bits | Float500.Sign, out bool overflowNegative);
                Assert.That((positive, overflowPositive, negative, overflowNegative), Is.EqualTo((0, true, 0, true)), $"exponent {actualExp}");
            }
        }

        /// <summary>
        /// Every power of two below 2^31 fits.
        /// </summary>
        [Test]
        public void BelowTwoToThe31_ThereIsNoOverflow()
        {
            for (int actualExp = -8; actualExp < 32; actualExp++)
            {
                int v = Float500.ToInt32(SingleBits(actualExp), out bool overflow);
                Assert.That((v, overflow), Is.EqualTo((actualExp > 0 ? 1 << (actualExp - 1) : 0, false)), $"exponent {actualExp}");
            }
        }
    }
}
