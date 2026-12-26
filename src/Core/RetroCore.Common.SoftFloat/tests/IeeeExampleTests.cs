//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Hand-worked cases from IEEE 754-2008 and the RISC-V unprivileged specification
// ("F" chapter: NaN generation and propagation, conversions to integer).
//

using NUnit.Framework;

namespace RetroCore.Common.SoftFloat.Tests
{
    /// <summary>
    /// Single cases worked out by hand from the standard, beside the TestFloat vectors: plain
    /// arithmetic, the five flags, the RISC-V canonical NaN and the sign of an exact zero.
    /// </summary>
    [TestFixture]
    public class IeeeExampleTests
    {
        private const uint F32One = 0x3F800000;
        private const uint F32Two = 0x40000000;
        private const uint F32MinusOne = 0xBF800000;
        private const uint F32PlusInf = 0x7F800000;
        private const uint F32MinusInf = 0xFF800000;
        private const uint F32CanonicalNaN = 0x7FC00000;
        private const uint F32SignalingNaN = 0x7F800001;
        private const uint F32QuietNaNWithPayload = 0x7FC00001;
        private const ulong F64One = 0x3FF0000000000000;
        private const ulong F64MinusOne = 0xBFF0000000000000;
        private const ulong F64CanonicalNaN = 0x7FF8000000000000;
        private const ushort F16One = 0x3C00;
        private const ushort F16Two = 0x4000;
        private const ushort F16MaxFinite = 0x7BFF;
        private const ushort F16PlusInf = 0x7C00;
        private const ushort F16CanonicalNaN = 0x7E00;
        private const ushort F16SignalingNaN = 0x7C01;

        [Test]
        public void OnePlusOne_IsTwo_Exactly()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Add(F32One, F32One, ref s), Is.EqualTo(F32Two));
            Assert.That(F64.Add(F64One, F64One, ref s), Is.EqualTo(0x4000000000000000UL));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
        }

        // 0.1 + 0.2 in binary64 is 0.30000000000000004 (0x3FD3333333333334), not 0.3
        // (0x3FD3333333333333): both operands are already rounded, and so is the sum.
        [Test]
        public void PointOnePlusPointTwo_F64_RoundsTo0x3FD3333333333334_Inexact()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            ulong z = F64.Add(0x3FB999999999999A, 0x3FC999999999999A, ref s);
            Assert.That(z, Is.EqualTo(0x3FD3333333333334UL));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Inexact));
        }

        // In binary32: 0xCCCCCD at 2^-27 plus 0x199999A at 2^-27 is 0x2666667, 26 bits; dropping
        // the low two bits (binary 11, above half) rounds up to 0x99999A, so 0x3E99999A.
        [Test]
        public void PointOnePlusPointTwo_F32_RoundsTo0x3E99999A_Inexact()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            uint z = F32.Add(0x3DCCCCCD, 0x3E4CCCCD, ref s);
            Assert.That(z, Is.EqualTo(0x3E99999Au));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Inexact));
        }

        [Test]
        public void SqrtOfMinusOne_IsCanonicalNaN_Invalid()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Sqrt(F32MinusOne, ref s), Is.EqualTo(F32CanonicalNaN));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F64.Sqrt(F64MinusOne, ref s), Is.EqualTo(F64CanonicalNaN));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));
        }

        // IEEE 754-2008 section 5.4.1: sqrt(-0) is -0, no flag.
        [Test]
        public void SqrtOfMinusZero_IsMinusZero_NoFlag()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Sqrt(0x80000000, ref s), Is.EqualTo(0x80000000u));
            Assert.That(F64.Sqrt(0x8000000000000000, ref s), Is.EqualTo(0x8000000000000000UL));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
        }

        [Test]
        public void SqrtOfFour_IsTwo_Exactly()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Sqrt(0x40800000, ref s), Is.EqualTo(F32Two));
            Assert.That(F64.Sqrt(0x4010000000000000, ref s), Is.EqualTo(0x4000000000000000UL));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
        }

        // IEEE 754-2008 section 7.3: a finite non-zero value divided by zero is an exactly
        // signed infinity with the divide-by-zero flag.
        [Test]
        public void OneDividedByZero_IsInfinity_DivideByZero()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Div(F32One, 0, ref s), Is.EqualTo(F32PlusInf));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Infinite));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Div(F32MinusOne, 0, ref s), Is.EqualTo(F32MinusInf));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Infinite));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F64.Div(F64One, 0, ref s), Is.EqualTo(0x7FF0000000000000UL));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Infinite));
        }

        // IEEE 754-2008 section 7.2: 0/0 and 0 times infinity are invalid.
        [Test]
        public void ZeroDividedByZero_AndZeroTimesInfinity_AreInvalid()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Div(0, 0, ref s), Is.EqualTo(F32CanonicalNaN));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Mul(0, F32PlusInf, ref s), Is.EqualTo(F32CanonicalNaN));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));
        }

        // RISC-V: a signaling NaN operand raises invalid, and the result is the canonical NaN.
        [Test]
        public void SignalingNaNOperand_RaisesInvalid_GivesCanonicalNaN()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Add(F32SignalingNaN, F32One, ref s), Is.EqualTo(F32CanonicalNaN));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F64.Mul(0x7FF0000000000001, F64One, ref s), Is.EqualTo(F64CanonicalNaN));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));
        }

        // RISC-V does not pass a NaN payload on: a quiet NaN in gives the canonical NaN out,
        // with no flag.
        [Test]
        public void QuietNaNOperand_GivesCanonicalNaN_NoFlag()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Add(F32QuietNaNWithPayload, F32One, ref s), Is.EqualTo(F32CanonicalNaN));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
        }

        [Test]
        public void SignalingNaN_ToF64_IsCanonicalNaN_Invalid()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.ToF64(F32SignalingNaN, ref s), Is.EqualTo(F64CanonicalNaN));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));
        }

        [Test]
        public void IsSignalingNaN_TellsTheTwoKindsApart()
        {
            Assert.That(F32.IsSignalingNaN(F32SignalingNaN), Is.True);
            Assert.That(F32.IsSignalingNaN(F32CanonicalNaN), Is.False);
            Assert.That(F32.IsSignalingNaN(F32PlusInf), Is.False);
            Assert.That(F64.IsSignalingNaN(0x7FF0000000000001), Is.True);
            Assert.That(F64.IsSignalingNaN(F64CanonicalNaN), Is.False);
        }

        // IEEE 754-2008 section 5.11: quiet comparisons raise invalid only for a signaling NaN,
        // signaling comparisons for any NaN.
        [Test]
        public void Comparisons_RaiseInvalid_AsTheStandardSays()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Eq(F32CanonicalNaN, F32CanonicalNaN, ref s), Is.False);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
            Assert.That(F32.Eq(F32SignalingNaN, F32One, ref s), Is.False);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Lt(F32CanonicalNaN, F32One, ref s), Is.False);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Eq(0x80000000, 0, ref s), Is.True);
            Assert.That(F32.Le(F32MinusOne, F32One, ref s), Is.True);
            Assert.That(F64.Lt(F64One, F64MinusOne, ref s), Is.False);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
        }

        // IEEE 754-2008 section 7.4: overflow to infinity in round-to-nearest, to the largest
        // finite value when rounding toward zero; both inexact.
        [Test]
        public void Overflow_DependsOnRoundingMode()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Mul(0x7F7FFFFF, F32Two, ref s), Is.EqualTo(F32PlusInf));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Overflow | ExceptionFlags.Inexact));

            s = new SoftFloatState(RoundingMode.MinMag);
            Assert.That(F32.Mul(0x7F7FFFFF, F32Two, ref s), Is.EqualTo(0x7F7FFFFFu));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Overflow | ExceptionFlags.Inexact));
        }

        // Halving the smallest normal gives an exact subnormal: tiny but exact, so no underflow
        // flag (IEEE 754-2008 section 7.5, default handling).
        [Test]
        public void ExactSubnormalResult_RaisesNoUnderflow()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Mul(0x00800000, 0x3F000000, ref s), Is.EqualTo(0x00400000u));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
        }

        // IEEE 754-2008 section 6.3: an exact zero sum of opposite-signed operands is +0, except
        // -0 when rounding toward negative infinity. The fused multiply-add follows the same rule.
        [Test]
        public void ExactZeroSum_SignFollowsRoundingMode()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Sub(F32One, F32One, ref s), Is.EqualTo(0u));
            Assert.That(F64.MulAdd(F64One, F64One, F64MinusOne, ref s), Is.EqualTo(0UL));

            s = new SoftFloatState(RoundingMode.Min);
            Assert.That(F32.Sub(F32One, F32One, ref s), Is.EqualTo(0x80000000u));
            Assert.That(F64.MulAdd(F64One, F64One, F64MinusOne, ref s), Is.EqualTo(0x8000000000000000UL));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
        }

        // RISC-V FCVT: NaN converts to the largest positive integer, a negative value that rounds
        // to a nonzero integer converts to 0 for an unsigned target; both invalid.
        [Test]
        public void ConversionsToInteger_GiveTheRiscVResultsWhenInvalid()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.ToI32(F32CanonicalNaN, RoundingMode.NearEven, true, ref s), Is.EqualTo(0x7FFFFFFF));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.ToUI32(0xBFC00000, RoundingMode.NearEven, true, ref s), Is.EqualTo(0u));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F64.ToI64(0xFFF0000000000000, RoundingMode.MinMag, true, ref s), Is.EqualTo(long.MinValue));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));
        }

        // 2.5 rounds to 2 with ties to even and to 3 with ties away; inexact only when asked for.
        [Test]
        public void ConversionsToInteger_RoundTiesAsTheModeSays()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.ToI32(0x40200000, RoundingMode.NearEven, false, ref s), Is.EqualTo(2));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
            Assert.That(F32.ToI32(0x40200000, RoundingMode.NearMaxMag, true, ref s), Is.EqualTo(3));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Inexact));
        }

        [Test]
        public void IntegerConversions_FromIntegers()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.FromI32(-1, ref s), Is.EqualTo(F32MinusOne));
            Assert.That(F64.FromUI32(1), Is.EqualTo(F64One));
            Assert.That(F64.FromI32(int.MinValue), Is.EqualTo(0xC1E0000000000000UL));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));

            // 2^24 + 1 needs 25 bits, one more than binary32 has: ties to even gives 2^24.
            Assert.That(F32.FromI32(0x01000001, ref s), Is.EqualTo(0x4B800000u));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Inexact));
        }

        // binary16: 1.0 is 0x3C00 (biased exponent 15), 2.0 is 0x4000.
        [Test]
        public void F16_OnePlusOne_IsTwo_Exactly()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F16.Add(F16One, F16One, ref s), Is.EqualTo(F16Two));
            Assert.That(F16.Mul(F16Two, F16One, ref s), Is.EqualTo(F16Two));
            Assert.That(F16.Div(F16Two, F16Two, ref s), Is.EqualTo(F16One));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
        }

        // The largest finite binary16 value is 0x7BFF: 1.1111111111 (binary) times 2^15, 65504.
        // It is an integer, so it converts both ways exactly.
        [Test]
        public void F16_LargestFinite_Is65504()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F16.FromUI32(65504, ref s), Is.EqualTo(F16MaxFinite));
            Assert.That(F16.ToI32(F16MaxFinite, RoundingMode.NearEven, true, ref s), Is.EqualTo(65504));
            Assert.That(F16.ToF32(F16MaxFinite, ref s), Is.EqualTo(0x477FE000u));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
        }

        // IEEE 754-2008 section 7.4: 65504 + 65504 overflows; infinity in round-to-nearest, the
        // largest finite value when rounding toward zero, both with overflow and inexact.
        // 65520 lies exactly halfway between 65504 and 2^16; ties to even goes up to 2^16, which
        // is past the largest finite value, so it overflows to infinity.
        [Test]
        public void F16_Overflow_DependsOnRoundingMode()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F16.Add(F16MaxFinite, F16MaxFinite, ref s), Is.EqualTo(F16PlusInf));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Overflow | ExceptionFlags.Inexact));

            s = new SoftFloatState(RoundingMode.MinMag);
            Assert.That(F16.Add(F16MaxFinite, F16MaxFinite, ref s), Is.EqualTo(F16MaxFinite));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Overflow | ExceptionFlags.Inexact));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.ToF16(0x477FF000, ref s), Is.EqualTo(F16PlusInf));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Overflow | ExceptionFlags.Inexact));
        }

        // The smallest subnormal binary16 value is 0x0001, 2^-24. The smallest normal (0x0400,
        // 2^-14) times 2^-10 (0x1400) lands on it exactly: tiny but exact, so no flag. Half of it
        // is a tie between 0 and 0x0001; ties to even gives 0, tiny and inexact, so underflow.
        [Test]
        public void F16_SmallestSubnormal_Is0x0001()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F16.Mul(0x0400, 0x1400, ref s), Is.EqualTo((ushort)0x0001));
            Assert.That(F16.ToF32(0x0001, ref s), Is.EqualTo(0x33800000u));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));

            Assert.That(F16.Mul(0x0001, 0x3800, ref s), Is.EqualTo((ushort)0x0000));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Underflow | ExceptionFlags.Inexact));
        }

        // RISC-V: a signaling NaN operand (0x7C01: fraction not zero, top fraction bit clear)
        // raises invalid and gives the canonical NaN 0x7E00; a quiet NaN gives it with no flag.
        [Test]
        public void F16_SignalingNaNOperand_RaisesInvalid_GivesCanonicalNaN()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F16.Add(F16SignalingNaN, F16One, ref s), Is.EqualTo(F16CanonicalNaN));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F16.Mul(0x7E01, F16One, ref s), Is.EqualTo(F16CanonicalNaN));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F16.ToF64(F16SignalingNaN, ref s), Is.EqualTo(F64CanonicalNaN));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            Assert.That(F16.IsSignalingNaN(F16SignalingNaN), Is.True);
            Assert.That(F16.IsSignalingNaN(F16CanonicalNaN), Is.False);
            Assert.That(F16.IsSignalingNaN(F16PlusInf), Is.False);
        }

        // sqrt(-1) is invalid; 1/0 is infinity with divide-by-zero; NaN to an integer gives the
        // largest positive integer with invalid.
        [Test]
        public void F16_InvalidAndDivideByZero()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F16.Sqrt(0xBC00, ref s), Is.EqualTo(F16CanonicalNaN));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F16.Div(F16One, 0, ref s), Is.EqualTo(F16PlusInf));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Infinite));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F16.ToI32(F16CanonicalNaN, RoundingMode.NearEven, true, ref s), Is.EqualTo(0x7FFFFFFF));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));
        }
    }
}
