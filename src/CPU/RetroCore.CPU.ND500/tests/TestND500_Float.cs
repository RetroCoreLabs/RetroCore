//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.CPU.ND500;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Unit tests for ND500Float and ND500Double structs
    ///
    /// ND-500 Floating Point Format (per Reference Manual 7.2.5/7.2.6):
    ///
    /// Single Precision (32 bits):
    ///   | Bit 31 | Bits 30-22 | Bits 21-0 |
    ///   | Sign   | Exponent   | Mantissa  |
    ///   | 1 bit  | 9 bits     | 22 bits   |
    ///
    /// Double Precision (64 bits):
    ///   | Bit 63 | Bits 62-54 | Bits 53-0 |
    ///   | Sign   | Exponent   | Mantissa  |
    ///   | 1 bit  | 9 bits     | 54 bits   |
    ///
    /// Exponent bias: 256 (not 127/1023 like IEEE 754)
    /// Mantissa range: [0.5, 1.0) with implicit 0.1 binary prefix
    /// Zero detection: exponent = 0 means exactly zero
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Float")]
    public class TestND500_Float
    {
        // Expected mask values per ND-500 Reference Manual 7.2.5
        private const uint EXPECTED_SINGLE_SIGN_MASK = 0x80000000u;      // Bit 31
        private const uint EXPECTED_SINGLE_EXPONENT_MASK = 0x7FC00000u;  // Bits 30-22 (9 bits)
        private const uint EXPECTED_SINGLE_MANTISSA_MASK = 0x003FFFFFu;  // Bits 21-0 (22 bits)

        // Expected mask values per ND-500 Reference Manual 7.2.6
        private const ulong EXPECTED_DOUBLE_SIGN_MASK = 0x8000000000000000UL;      // Bit 63
        private const ulong EXPECTED_DOUBLE_EXPONENT_MASK = 0x7FC0000000000000UL;  // Bits 62-54 (9 bits)
        private const ulong EXPECTED_DOUBLE_MANTISSA_MASK = 0x003FFFFFFFFFFFFFUL; // Bits 53-0 (54 bits)

        #region Bit Mask Validation Tests

        /// <summary>
        /// Verify that single precision masks cover all 32 bits exactly once
        /// </summary>
        [Test]
        public void Test_SinglePrecision_MasksCoverAllBits()
        {
            uint allMasks = EXPECTED_SINGLE_SIGN_MASK | EXPECTED_SINGLE_EXPONENT_MASK | EXPECTED_SINGLE_MANTISSA_MASK;
            Assert.That(allMasks, Is.EqualTo(0xFFFFFFFFu), "All single precision masks combined should cover all 32 bits");
        }

        /// <summary>
        /// Verify that single precision masks don't overlap
        /// </summary>
        [Test]
        public void Test_SinglePrecision_MasksNoOverlap()
        {
            Assert.That(EXPECTED_SINGLE_SIGN_MASK & EXPECTED_SINGLE_EXPONENT_MASK, Is.EqualTo(0u), "Sign and exponent masks should not overlap");
            Assert.That(EXPECTED_SINGLE_EXPONENT_MASK & EXPECTED_SINGLE_MANTISSA_MASK, Is.EqualTo(0u), "Exponent and mantissa masks should not overlap");
            Assert.That(EXPECTED_SINGLE_SIGN_MASK & EXPECTED_SINGLE_MANTISSA_MASK, Is.EqualTo(0u), "Sign and mantissa masks should not overlap");
        }

        /// <summary>
        /// Verify that double precision masks cover all 64 bits exactly once
        /// </summary>
        [Test]
        public void Test_DoublePrecision_MasksCoverAllBits()
        {
            ulong allMasks = EXPECTED_DOUBLE_SIGN_MASK | EXPECTED_DOUBLE_EXPONENT_MASK | EXPECTED_DOUBLE_MANTISSA_MASK;
            Assert.That(allMasks, Is.EqualTo(0xFFFFFFFFFFFFFFFFUL), "All double precision masks combined should cover all 64 bits");
        }

        /// <summary>
        /// Verify that double precision masks don't overlap
        /// </summary>
        [Test]
        public void Test_DoublePrecision_MasksNoOverlap()
        {
            Assert.That(EXPECTED_DOUBLE_SIGN_MASK & EXPECTED_DOUBLE_EXPONENT_MASK, Is.EqualTo(0UL), "Sign and exponent masks should not overlap");
            Assert.That(EXPECTED_DOUBLE_EXPONENT_MASK & EXPECTED_DOUBLE_MANTISSA_MASK, Is.EqualTo(0UL), "Exponent and mantissa masks should not overlap");
            Assert.That(EXPECTED_DOUBLE_SIGN_MASK & EXPECTED_DOUBLE_MANTISSA_MASK, Is.EqualTo(0UL), "Sign and mantissa masks should not overlap");
        }

        /// <summary>
        /// Verify single exponent is exactly 9 bits
        /// </summary>
        [Test]
        public void Test_SinglePrecision_ExponentIs9Bits()
        {
            int bitCount = CountBits(EXPECTED_SINGLE_EXPONENT_MASK);
            Assert.That(bitCount, Is.EqualTo(9), "Single precision exponent should be 9 bits");
        }

        /// <summary>
        /// Verify single mantissa is exactly 22 bits
        /// </summary>
        [Test]
        public void Test_SinglePrecision_MantissaIs22Bits()
        {
            int bitCount = CountBits(EXPECTED_SINGLE_MANTISSA_MASK);
            Assert.That(bitCount, Is.EqualTo(22), "Single precision mantissa should be 22 bits");
        }

        /// <summary>
        /// Verify double exponent is exactly 9 bits
        /// </summary>
        [Test]
        public void Test_DoublePrecision_ExponentIs9Bits()
        {
            int bitCount = CountBits(EXPECTED_DOUBLE_EXPONENT_MASK);
            Assert.That(bitCount, Is.EqualTo(9), "Double precision exponent should be 9 bits");
        }

        /// <summary>
        /// Verify double mantissa is exactly 54 bits
        /// </summary>
        [Test]
        public void Test_DoublePrecision_MantissaIs54Bits()
        {
            int bitCount = CountBits(EXPECTED_DOUBLE_MANTISSA_MASK);
            Assert.That(bitCount, Is.EqualTo(54), "Double precision mantissa should be 54 bits");
        }

        #endregion

        #region Zero Detection Tests

        /// <summary>
        /// Zero should be represented by bits = 0 (exponent = 0)
        /// </summary>
        [Test]
        public void Test_SinglePrecision_ZeroDetection()
        {
            var zero = new ND500Float(0);
            Assert.That(zero.IsZero, Is.True, "ND500Float(0) should be zero");
            Assert.That(zero.Bits, Is.EqualTo(0u), "Zero should have all bits = 0");
        }

        /// <summary>
        /// Zero should be represented by bits = 0 (exponent = 0)
        /// </summary>
        [Test]
        public void Test_DoublePrecision_ZeroDetection()
        {
            var zero = new ND500Double(0);
            Assert.That(zero.IsZero, Is.True, "ND500Double(0) should be zero");
            Assert.That(zero.Bits, Is.EqualTo(0UL), "Zero should have all bits = 0");
        }

        #endregion

        #region Integer Conversion Tests

        /// <summary>
        /// Test conversion from integer to ND500Float and back
        /// </summary>
        [Test]
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(-1)]
        [TestCase(100)]
        [TestCase(-100)]
        [TestCase(1000000)]
        [TestCase(-1000000)]
        public void Test_SinglePrecision_IntegerRoundTrip(int value)
        {
            var nd500f = ND500Float.FromInt32(value);
            int result = nd500f.ToInt32();
            Assert.That(result, Is.EqualTo(value), $"Integer {value} should round-trip through ND500Float");
        }

        /// <summary>
        /// Test conversion from integer to ND500Double and back
        /// </summary>
        [Test]
        [TestCase(0L)]
        [TestCase(1L)]
        [TestCase(-1L)]
        [TestCase(100L)]
        [TestCase(-100L)]
        [TestCase(1000000000000L)]
        [TestCase(-1000000000000L)]
        public void Test_DoublePrecision_IntegerRoundTrip(long value)
        {
            var nd500d = ND500Double.FromInt64(value);
            long result = nd500d.ToInt64();
            Assert.That(result, Is.EqualTo(value), $"Integer {value} should round-trip through ND500Double");
        }

        #endregion

        #region Sign Bit Tests

        /// <summary>
        /// Negative numbers should have sign bit set
        /// </summary>
        [Test]
        public void Test_SinglePrecision_NegativeHasSignBit()
        {
            var negative = ND500Float.FromInt32(-1);
            Assert.That(negative.IsNegative, Is.True, "Negative float should have IsNegative = true");
            Assert.That(negative.Bits & EXPECTED_SINGLE_SIGN_MASK, Is.Not.EqualTo(0u), "Negative float should have sign bit set");
        }

        /// <summary>
        /// Positive numbers should not have sign bit set
        /// </summary>
        [Test]
        public void Test_SinglePrecision_PositiveNoSignBit()
        {
            var positive = ND500Float.FromInt32(1);
            Assert.That(positive.IsNegative, Is.False, "Positive float should have IsNegative = false");
            Assert.That(positive.Bits & EXPECTED_SINGLE_SIGN_MASK, Is.EqualTo(0u), "Positive float should not have sign bit set");
        }

        /// <summary>
        /// Negative numbers should have sign bit set
        /// </summary>
        [Test]
        public void Test_DoublePrecision_NegativeHasSignBit()
        {
            var negative = ND500Double.FromInt64(-1);
            Assert.That(negative.IsNegative, Is.True, "Negative double should have IsNegative = true");
            Assert.That(negative.Bits & EXPECTED_DOUBLE_SIGN_MASK, Is.Not.EqualTo(0UL), "Negative double should have sign bit set");
        }

        /// <summary>
        /// Positive numbers should not have sign bit set
        /// </summary>
        [Test]
        public void Test_DoublePrecision_PositiveNoSignBit()
        {
            var positive = ND500Double.FromInt64(1);
            Assert.That(positive.IsNegative, Is.False, "Positive double should have IsNegative = false");
            Assert.That(positive.Bits & EXPECTED_DOUBLE_SIGN_MASK, Is.EqualTo(0UL), "Positive double should not have sign bit set");
        }

        #endregion

        #region Bit Position Boundary Tests

        /// <summary>
        /// Test that bit 22 is the lowest bit of exponent (not mantissa) for single precision
        /// This is the critical test for the mask boundary fix
        /// Format: bits 30-22 = exponent, bits 21-0 = mantissa
        /// </summary>
        [Test]
        public void Test_SinglePrecision_Bit22IsExponent()
        {
            // Bit 22 is the lowest bit of exponent (boundary between exponent and mantissa)
            uint bit22 = 1u << 22;
            Assert.That(bit22 & EXPECTED_SINGLE_EXPONENT_MASK, Is.Not.EqualTo(0u), "Bit 22 should be part of exponent");
            Assert.That(bit22 & EXPECTED_SINGLE_MANTISSA_MASK, Is.EqualTo(0u), "Bit 22 should NOT be part of mantissa");
        }

        /// <summary>
        /// Test that bit 21 is part of mantissa for single precision
        /// </summary>
        [Test]
        public void Test_SinglePrecision_Bit21IsMantissa()
        {
            uint bit21 = 1u << 21;
            Assert.That(bit21 & EXPECTED_SINGLE_MANTISSA_MASK, Is.Not.EqualTo(0u), "Bit 21 should be part of mantissa");
            Assert.That(bit21 & EXPECTED_SINGLE_EXPONENT_MASK, Is.EqualTo(0u), "Bit 21 should NOT be part of exponent");
        }

        /// <summary>
        /// Test that bit 54 is the lowest bit of exponent (not mantissa) for double precision
        /// This is the critical test for the mask boundary fix
        /// Format: bits 62-54 = exponent, bits 53-0 = mantissa
        /// </summary>
        [Test]
        public void Test_DoublePrecision_Bit54IsExponent()
        {
            // Bit 54 is the lowest bit of exponent (boundary between exponent and mantissa)
            ulong bit54 = 1UL << 54;
            Assert.That(bit54 & EXPECTED_DOUBLE_EXPONENT_MASK, Is.Not.EqualTo(0UL), "Bit 54 should be part of exponent");
            Assert.That(bit54 & EXPECTED_DOUBLE_MANTISSA_MASK, Is.EqualTo(0UL), "Bit 54 should NOT be part of mantissa");
        }

        /// <summary>
        /// Test that bit 53 is part of mantissa for double precision
        /// </summary>
        [Test]
        public void Test_DoublePrecision_Bit53IsMantissa()
        {
            ulong bit53 = 1UL << 53;
            Assert.That(bit53 & EXPECTED_DOUBLE_MANTISSA_MASK, Is.Not.EqualTo(0UL), "Bit 53 should be part of mantissa");
            Assert.That(bit53 & EXPECTED_DOUBLE_EXPONENT_MASK, Is.EqualTo(0UL), "Bit 53 should NOT be part of exponent");
        }

        #endregion

        #region Single/Double Conversion Tests (F <-> D)

        /// <summary>
        /// F -> D -> F must be bit-exact: both formats share the 9-bit bias-256
        /// exponent, and widening only zero-fills the low 32 mantissa bits.
        /// Regression for the 2026-07-09 bug where the conversion went through
        /// int64/int32 and destroyed all fractional precision (2.5 D->F gave 2.0).
        /// </summary>
        [Test]
        public void Test_FloatToDoubleToFloat_IsBitExact()
        {
            // Representative single-precision bit patterns: zero, 1.0, -1.0, 2.5,
            // 0.5, smallest/largest exponents, all-ones mantissa, random-ish values
            uint[] patterns =
            {
                0x00000000u,                       // exactly zero (exponent 0)
                ND500Float.FromInt32(1).Bits,      // 1.0
                ND500Float.FromInt32(-1).Bits,     // -1.0
                ND500Float.FromInt32(12345678).Bits,
                0x40500000u,                       // 1.25 (exp=257, M=0.625)
                0x00400000u,                       // smallest non-zero exponent (1)
                0x7FFFFFFFu,                       // max exponent, all-ones mantissa
                0xFFFFFFFFu,                       // negative, max exponent, all-ones mantissa
                0x403FFFFFu,                       // full 22-bit mantissa
                0x9A2B3C4Du,                       // arbitrary negative value
            };

            for (int i = 0; i < patterns.Length; i++)
            {
                ND500Float f = new ND500Float(patterns[i]);
                ND500Double d = ND500Double.FromSingle(f);
                ND500Float back = d.ToSingle();
                Assert.That(back.Bits, Is.EqualTo(f.Bits),
                    $"F->D->F not bit-exact for 0x{patterns[i]:X8} (got 0x{back.Bits:X8})");
            }
        }

        /// <summary>
        /// Widening keeps sign + exponent unchanged and zero-fills the low 32
        /// mantissa bits (exponent field is at bits 30-22 in F, 62-54 in D).
        /// </summary>
        [Test]
        public void Test_FloatToDouble_PreservesSignExponentMantissa()
        {
            // 2.5 as ND-500 single: sign=0, exp=258, mantissa=0b01_0000... (0.101 binary = 0.625, 0.625*4=2.5)
            uint fBits = 0x40900000u; // exp=0x102=258, mantissa bits 21-0 = 0x100000
            ND500Double d = ND500Double.FromSingle(new ND500Float(fBits));

            ulong expected = ((ulong)(fBits >> 22) << 54)               // sign + exponent
                           | ((ulong)(fBits & 0x003FFFFFu) << 32);      // mantissa zero-filled
            Assert.That(d.Bits, Is.EqualTo(expected));
        }

        /// <summary>
        /// Narrowing truncates the low 32 mantissa bits and keeps sign + exponent.
        /// A double with non-zero low mantissa bits must NOT round up.
        /// </summary>
        [Test]
        public void Test_DoubleToSingle_TruncatesLowMantissaBits()
        {
            // Build a double: sign=1, exp=300, mantissa = pattern with low bits set
            ulong mantissa54 = (0x2ABCDEUL << 32) | 0xFFFFFFFFUL; // top 22 bits = 0x2ABCDE, low 32 all ones
            ulong dBits = 0x8000000000000000UL | ((ulong)300 << 54) | mantissa54;

            ND500Float f = new ND500Double(dBits).ToSingle();

            uint expected = 0x80000000u | ((uint)300 << 22) | 0x2ABCDEu;
            Assert.That(f.Bits, Is.EqualTo(expected),
                "D->F must truncate (not round) the low 32 mantissa bits and keep sign+exponent");
        }

        /// <summary>
        /// Exponent 0 is exactly zero in both formats and must convert to exactly
        /// zero in both directions, regardless of stray mantissa/sign bits.
        /// </summary>
        [Test]
        public void Test_Conversion_ExponentZero_StaysExactlyZero()
        {
            // D -> F: exponent 0 with garbage mantissa/sign
            Assert.That(new ND500Double(0x80000000FFFFFFFFUL & ~0x7FC0000000000000UL).ToSingle().Bits, Is.EqualTo(0u));
            // F -> D: exponent 0 with garbage mantissa/sign
            Assert.That(ND500Double.FromSingle(new ND500Float(0x803FFFFFu)).Bits, Is.EqualTo(0UL));
        }

        /// <summary>
        /// The ND500 2.5 regression: D value 2.5 narrowed to F must still be 2.5
        /// (the old int-based path gave 2.0).
        /// </summary>
        [Test]
        public void Test_DoubleToSingle_TwoPointFive_KeepsFraction()
        {
            // Build 2.5 as a double via IEEE bridge, then narrow
            ND500Double d = ND500Double.FromIeee754Double(2.5);
            ND500Float f = d.ToSingle();
            Assert.That(f.ToIeee754Single(), Is.EqualTo(2.5f),
                "2.5 D->F must keep the fractional part (int-path bug gave 2.0)");
        }

        #endregion

        #region Helper Methods

        private int CountBits(uint value)
        {
            int count = 0;
            while (value != 0)
            {
                count += (int)(value & 1);
                value >>= 1;
            }
            return count;
        }

        private int CountBits(ulong value)
        {
            int count = 0;
            while (value != 0)
            {
                count += (int)(value & 1);
                value >>= 1;
            }
            return count;
        }

        #endregion
    }
}
