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
    /// <see cref="Float500.ToInt32"/> (EX,CTI, single form) must report overflow instead of
    /// wrapping.
    /// </summary>
    /// <remarks>
    /// <para><b>The defect these tests pin</b></para>
    /// The conversion builds a 23-bit significand and, for an exponent at or above 23, shifts it
    /// LEFT in 32-bit arithmetic. The guard on that arm allowed an exponent up to 54, so every
    /// value from about 2^31 to 2^54 wrapped silently and left <c>overflow</c> FALSE - a wrong
    /// number reported as a good one. A value of 2^33 came back as <c>0</c> with no overflow.
    /// <para><b>Why the golden corpus cannot catch it</b></para>
    /// The corpus has no EX,CTI vector in that range, so the differential sweep runs clean either
    /// way. That is exactly why this is a unit test and not a sweep entry.
    /// <para><b>Why the bound is 32 and not 31</b></para>
    /// Below the bound the raw-bits behaviour is deliberate and separately pinned: the shift port
    /// delivers 32 raw bits without signed saturation, exactly 2^31 wraps to <c>int.MinValue</c>,
    /// and the unsigned consumers (UDIV's 001415B EX,CTI) read those bits back as unsigned. A
    /// saturation at 2^31 would break them, so the tests below assert that the wrap at 2^31
    /// SURVIVES.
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
        /// Exactly 2^31 still delivers the raw bits as <c>int.MinValue</c>. This is the deliberate
        /// behaviour the unsigned EX,CTI consumers depend on, and it must not become a saturation.
        /// </summary>
        [Test]
        public void ExactlyTwoToThe31_StillWrapsToIntMin_AndIsNotSaturated()
        {
            int v = Float500.ToInt32(SingleBits(32), out bool overflow);
            Assert.That(v, Is.EqualTo(int.MinValue),
                "the shift port delivers 32 raw bits; 2^31 reads back as INT_MIN");
            Assert.That(v, Is.Not.EqualTo(0x7FFFFFFF), "this case must NOT saturate");
            Assert.That(overflow, Is.False, "the raw-bits path does not call this an overflow");
        }

        /// <summary>
        /// 2^32 is past the representable range: it must saturate and say so. Before the fix it
        /// wrapped to 0 with <c>overflow</c> false.
        /// </summary>
        [Test]
        public void TwoToThe32_SaturatesAndReportsOverflow()
        {
            int v = Float500.ToInt32(SingleBits(33), out bool overflow);
            Assert.That(overflow, Is.True, "2^32 does not fit a signed 32-bit integer");
            Assert.That(v, Is.EqualTo(0x7FFFFFFF), "saturates to the positive magnitude");
        }

        /// <summary>
        /// 2^33 is the value that used to come back as zero with no overflow reported - the exact
        /// shape of the defect.
        /// </summary>
        [Test]
        public void TwoToThe33_SaturatesInsteadOfReturningZero()
        {
            int v = Float500.ToInt32(SingleBits(34), out bool overflow);
            Assert.That(overflow, Is.True, "2^33 does not fit");
            Assert.That(v, Is.Not.Zero,
                "the defect returned 0 here: significand << 11 overflowed the 32-bit shift");
            Assert.That(v, Is.EqualTo(0x7FFFFFFF), "saturates to the positive magnitude");
        }

        /// <summary>
        /// The whole wrapping band reports overflow, at every exponent the old guard allowed, and
        /// on both signs.
        /// </summary>
        [Test]
        public void EveryExponentAbove32_ReportsOverflow_BothSigns()
        {
            for (int actualExp = 33; actualExp <= 54; actualExp++)
            {
                uint bits = SingleBits(actualExp);

                int pos = Float500.ToInt32(bits, out bool overflowPos);
                Assert.That(overflowPos, Is.True, $"exponent {actualExp} must report overflow");
                Assert.That(pos, Is.EqualTo(0x7FFFFFFF), $"exponent {actualExp} saturates positive");

                int neg = Float500.ToInt32(bits | Float500.Sign, out bool overflowNeg);
                Assert.That(overflowNeg, Is.True, $"exponent {actualExp} negative must report overflow");
                Assert.That(neg, Is.EqualTo(-0x7FFFFFFF), $"exponent {actualExp} saturates negative");
            }
        }

        /// <summary>
        /// Nothing at or below the bound started reporting overflow, so the fix did not widen into
        /// the raw-bits range the unsigned consumers use.
        /// </summary>
        [Test]
        public void NothingAtOrBelowTheBound_StartedReportingOverflow()
        {
            for (int actualExp = -8; actualExp <= 32; actualExp++)
            {
                Float500.ToInt32(SingleBits(actualExp), out bool overflow);
                Assert.That(overflow, Is.False,
                    $"exponent {actualExp} is inside the raw-bits range and must not report overflow");
            }
        }
    }
}
