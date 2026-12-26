//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Hand-worked cases for the 80-bit extended format (the x87 register format) and SoftFloat's
// 8086 specialization: IEEE 754-2008 for the arithmetic, the Intel x87 rules for NaNs ("real
// indefinite" 0xFFFF:C000000000000000, quieting by setting bit 62, the larger significand wins)
// and for invalid conversions to an integer ("integer indefinite", the smallest integer).
//
// Format: SignExp holds the sign in bit 15 and the exponent biased by 0x3FFF; the 64-bit
// significand has its integer bit in bit 63. So 1.0 is 0x3FFF:8000000000000000 and 2.0 is
// 0x4000:8000000000000000.
//

using NUnit.Framework;

namespace RetroCore.Common.SoftFloat.Tests
{
    /// <summary>
    /// Single cases worked out by hand for <see cref="ExtF80"/>: the arithmetic at the three
    /// rounding precisions, conversions, the 8086 NaN rules, underflow with tininess after
    /// rounding, and our <see cref="SoftFloatState.RoundedUp"/> addition.
    /// </summary>
    [TestFixture]
    public class ExtF80ExampleTests
    {
        private static readonly Float80 One = new Float80(0x3FFF, 0x8000000000000000);
        private static readonly Float80 Two = new Float80(0x4000, 0x8000000000000000);
        private static readonly Float80 Three = new Float80(0x4000, 0xC000000000000000);
        private static readonly Float80 Zero = new Float80(0x0000, 0);
        private static readonly Float80 PlusInf = new Float80(0x7FFF, 0x8000000000000000);
        private static readonly Float80 DefaultNaN = new Float80(0xFFFF, 0xC000000000000000);

        // 2.5 = binary 10.1 = 1.01 x 2^1: exponent 0x3FFF + 1, significand 1010... = 0xA000...
        private static readonly Float80 TwoAndAHalf = new Float80(0x4000, 0xA000000000000000);
        private static readonly Float80 MinusTwoAndAHalf = new Float80(0xC000, 0xA000000000000000);

        [Test]
        public void OnePlusOne_IsTwo_Exactly()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Add(One, One, ref s), Two);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
            Assert.That(s.RoundedUp, Is.False);
        }

        // 1/3 x 2^66 = 0x15555555555555555 remainder 1, so 1/3 = 1.0101... x 2^-2: exponent
        // 0x3FFF - 2 = 0x3FFD, significand bits 1010 1010 ... = 0xAAAAAAAAAAAAAAAA, and the bits
        // after the 64th are 1010... (more than half), so at 80-bit precision it rounds up to
        // 0x...AB.
        [Test]
        public void OneThird_Precision80_RoundsUpInTheLastBit()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Div(One, Three, ref s), new Float80(0x3FFD, 0xAAAAAAAAAAAAAAAB));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Inexact));
            Assert.That(s.RoundedUp, Is.True);
        }

        // Precision 64 keeps the top 53 significand bits (the bottom 11 bits are cleared).
        // The 11 bits dropped from 0xAAAAAAAAAAAAAAAA are 0x2AA, binary 010 1010 1010: below
        // half (0x400), so it rounds down to 0xAAAAAAAAAAAAA800 - the binary64 1/3,
        // 0x3FD5555555555555, which also rounds down.
        [Test]
        public void OneThird_Precision64_RoundsDown()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            s.ExtF80RoundingPrecision = 64;
            AssertBits(ExtF80.Div(One, Three, ref s), new Float80(0x3FFD, 0xAAAAAAAAAAAAA800));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Inexact));
            Assert.That(s.RoundedUp, Is.False);
        }

        // Precision 32 keeps the top 24 bits (the bottom 40 are cleared). The 40 bits dropped are
        // 0xAAAAAAAAAA, above half (0x8000000000), so the kept 0xAAAAAA goes up to 0xAAAAAB -
        // the binary32 1/3, 0x3EAAAAAB, also rounds up.
        [Test]
        public void OneThird_Precision32_RoundsUp()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            s.ExtF80RoundingPrecision = 32;
            AssertBits(ExtF80.Div(One, Three, ref s), new Float80(0x3FFD, 0xAAAAAB0000000000));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Inexact));
            Assert.That(s.RoundedUp, Is.True);
        }

        // The default state (all fields zero) is precision 80, the same as setting 80.
        [Test]
        public void DefaultState_IsPrecision80()
        {
            SoftFloatState s = default;
            Float80 z0 = ExtF80.Div(One, Three, ref s);
            SoftFloatState s80 = new SoftFloatState(RoundingMode.NearEven);
            s80.ExtF80RoundingPrecision = 80;
            AssertBits(ExtF80.Div(One, Three, ref s80), z0);
            AssertBits(z0, new Float80(0x3FFD, 0xAAAAAAAAAAAAAAAB));
        }

        // sqrt(2) = 0x1.6A09E667F3BCC908B2FB... As a 64-bit significand with the integer bit
        // that is 0xB504F333F9DE6484 followed by the bits 0101 1001..., whose first bit is 0, so
        // it rounds down. Exponent 0x3FFF (1 <= sqrt(2) < 2).
        [Test]
        public void SqrtOfTwo_RoundsDown()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Sqrt(Two, ref s), new Float80(0x3FFF, 0xB504F333F9DE6484));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Inexact));
            Assert.That(s.RoundedUp, Is.False);
        }

        [Test]
        public void SqrtOfFour_IsTwo_Exactly()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Sqrt(new Float80(0x4001, 0x8000000000000000), ref s), Two);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
        }

        // binary64 0.1 is 0x3FB999999999999A: exponent 0x3FB, fraction 0x999999999999A. In the
        // 80-bit format the exponent is 0x3FB - 0x3FF + 0x3FFF = 0x3FFB and the significand is
        // 0x1999999999999A (implicit bit made explicit) shifted left by 11: 0xCCCCCCCCCCCCD000.
        // Both conversions are exact.
        [Test]
        public void PointOne_F64_ToExtF80_AndBack_IsExact()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Float80 x = ExtF80.FromF64(0x3FB999999999999A, ref s);
            AssertBits(x, new Float80(0x3FFB, 0xCCCCCCCCCCCCD000));
            Assert.That(ExtF80.ToF64(x, ref s), Is.EqualTo(0x3FB999999999999AUL));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
            Assert.That(s.RoundedUp, Is.False);
        }

        // binary32 1.0 is 0x3F800000: exponent 0x7F maps to 0x7F - 0x7F + 0x3FFF = 0x3FFF.
        [Test]
        public void One_F32_ToExtF80_AndBack_IsExact()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Float80 x = ExtF80.FromF32(0x3F800000, ref s);
            AssertBits(x, One);
            Assert.That(ExtF80.ToF32(x, ref s), Is.EqualTo(0x3F800000u));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
        }

        // The largest finite 80-bit value (2^16384 x (1 - 2^-64)) is far above the largest
        // binary32 (about 2^128). To nearest it overflows to infinity 0x7F800000 (rounded up);
        // toward zero it gives the largest finite binary32 0x7F7FFFFF (not rounded up). Both
        // raise overflow and inexact.
        [Test]
        public void HugeValue_ToF32_Overflows()
        {
            Float80 huge = new Float80(0x7FFE, 0xFFFFFFFFFFFFFFFF);

            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(ExtF80.ToF32(huge, ref s), Is.EqualTo(0x7F800000u));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Overflow | ExceptionFlags.Inexact));
            Assert.That(s.RoundedUp, Is.True);

            s = new SoftFloatState(RoundingMode.MinMag);
            Assert.That(ExtF80.ToF32(huge, ref s), Is.EqualTo(0x7F7FFFFFu));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Overflow | ExceptionFlags.Inexact));
            Assert.That(s.RoundedUp, Is.False);
        }

        // The smallest 80-bit denormal is 0x0000:0000000000000001 = 2^-16445. 0.75 of it rounds
        // to nearest up to 2^-16445 itself; 0.25 of it rounds down to zero. Both are tiny and
        // inexact, so both raise underflow and inexact.
        [Test]
        public void SmallestDenormal_TimesThreeQuartersAndOneQuarter_Underflow()
        {
            Float80 smallest = new Float80(0x0000, 0x0000000000000001);
            Float80 threeQuarters = new Float80(0x3FFE, 0xC000000000000000);
            Float80 oneQuarter = new Float80(0x3FFD, 0x8000000000000000);

            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Mul(smallest, threeQuarters, ref s), smallest);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Underflow | ExceptionFlags.Inexact));
            Assert.That(s.RoundedUp, Is.True);

            s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Mul(smallest, oneQuarter, ref s), Zero);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Underflow | ExceptionFlags.Inexact));
            Assert.That(s.RoundedUp, Is.False);
        }

        // 0x0001:FFFFFFFFFFFFFFFF x 0.5 is exactly 2^-16382 x (1 - 2^-64), just below the
        // smallest normal 2^-16382 (0x0001:8000000000000000).
        //
        // At precision 64 (53 bits), rounding that with an unbounded exponent gives 2^-16382
        // exactly, which is not tiny: with tininess detected AFTER rounding there is no underflow,
        // only inexact. (Detected before rounding it would be tiny.)
        //
        // At precision 80 the exact value, (2^64 - 1) x 2^-16446, needs no rounding with an
        // unbounded exponent, so it is tiny; as a denormal it is (2^63 - 0.5) units of 2^-16445,
        // a tie between 2^63 - 1 (odd) and 2^63 (even), which goes to 2^63 = the smallest normal.
        // So: the same result, but underflow and inexact.
        [Test]
        public void JustBelowSmallestNormal_TininessAfterRounding()
        {
            Float80 a = new Float80(0x0001, 0xFFFFFFFFFFFFFFFF);
            Float80 half = new Float80(0x3FFE, 0x8000000000000000);
            Float80 smallestNormal = new Float80(0x0001, 0x8000000000000000);

            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            s.ExtF80RoundingPrecision = 64;
            AssertBits(ExtF80.Mul(a, half, ref s), smallestNormal);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Inexact));
            Assert.That(s.RoundedUp, Is.True);

            s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Mul(a, half, ref s), smallestNormal);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Underflow | ExceptionFlags.Inexact));
            Assert.That(s.RoundedUp, Is.True);
        }

        // A signaling NaN has bit 62 (the quiet bit) clear and some lower bit set; 8086 quiets
        // it by setting bit 62 and keeps the payload and sign: 0x7FFF:A000000000000000 becomes
        // 0x7FFF:E000000000000000, with invalid.
        [Test]
        public void SignalingNaNOperand_IsQuieted_KeepsPayload_Invalid()
        {
            Float80 sNaN = new Float80(0x7FFF, 0xA000000000000000);
            Assert.That(ExtF80.IsSignalingNaN(sNaN), Is.True);

            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Float80 z = ExtF80.Add(sNaN, One, ref s);
            AssertBits(z, new Float80(0x7FFF, 0xE000000000000000));
            Assert.That(ExtF80.IsSignalingNaN(z), Is.False);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Sqrt(sNaN, ref s), new Float80(0x7FFF, 0xE000000000000000));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));
        }

        // A quiet NaN operand passes through unchanged and raises nothing.
        [Test]
        public void QuietNaNOperand_PassesThrough_NoFlag()
        {
            Float80 qNaN = new Float80(0xFFFF, 0xC000000000001234);
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Mul(Two, qNaN, ref s), qNaN);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
        }

        // 0/0 and inf - inf have no useful result: the default NaN ("real indefinite"),
        // negative and quiet, 0xFFFF:C000000000000000, with invalid. inf x 0 too.
        [Test]
        public void ZeroOverZero_InfMinusInf_InfTimesZero_AreDefaultNaN_Invalid()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Div(Zero, Zero, ref s), DefaultNaN);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Sub(PlusInf, PlusInf, ref s), DefaultNaN);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Mul(PlusInf, Zero, ref s), DefaultNaN);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Sqrt(new Float80(0xBFFF, 0x8000000000000000), ref s), DefaultNaN);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));
        }

        // 1/0 is infinity with the divide-by-zero flag (softfloat_flag_infinite); -1/0 is
        // minus infinity.
        [Test]
        public void OneOverZero_IsInfinity_DivideByZero()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Div(One, Zero, ref s), PlusInf);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Infinite));

            s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Div(new Float80(0xBFFF, 0x8000000000000000), Zero, ref s), new Float80(0xFFFF, 0x8000000000000000));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Infinite));
        }

        // 3,000,000,000 = 0xB2D05E00 lies between 2^31 and 2^32: exponent 0x3FFF + 31 = 0x401E,
        // significand 0xB2D05E00 shifted to the top, 0xB2D05E0000000000. It does not fit in an
        // int, so the result is the 8086 "integer indefinite" 0x80000000 with invalid, and the
        // same for a NaN. It does fit in a long.
        [Test]
        public void ToI32_NaNAndThreeBillion_AreIntegerIndefinite_Invalid()
        {
            Float80 threeBillion = new Float80(0x401E, 0xB2D05E0000000000);
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.FromI64(3000000000), threeBillion);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));

            Assert.That(ExtF80.ToI32(threeBillion, RoundingMode.NearEven, true, ref s), Is.EqualTo(int.MinValue));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(ExtF80.ToI32(DefaultNaN, RoundingMode.NearEven, true, ref s), Is.EqualTo(int.MinValue));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(ExtF80.ToI32(new Float80(0x7FFF, 0xC000000000000000), RoundingMode.NearEven, true, ref s), Is.EqualTo(int.MinValue));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(ExtF80.ToI64(threeBillion, RoundingMode.NearEven, true, ref s), Is.EqualTo(3000000000L));
            Assert.That(ExtF80.ToI64(DefaultNaN, RoundingMode.NearEven, true, ref s), Is.EqualTo(long.MinValue));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));
        }

        // 2.5 and -2.5 to an integer in the four x87 rounding modes: to nearest even 2 and -2,
        // toward zero 2 and -2, down 2 and -3, up 3 and -2. All inexact when asked to be.
        // 3.0 = 0x4000:C000000000000000, -3.0 = 0xC000:C000000000000000.
        [Test]
        public void RoundToInt_TwoAndAHalf_InTheFourX87Modes()
        {
            Float80 minusTwo = new Float80(0xC000, 0x8000000000000000);
            Float80 minusThree = new Float80(0xC000, 0xC000000000000000);

            CheckRoundToInt(TwoAndAHalf, RoundingMode.NearEven, Two);
            CheckRoundToInt(MinusTwoAndAHalf, RoundingMode.NearEven, minusTwo);
            CheckRoundToInt(TwoAndAHalf, RoundingMode.MinMag, Two);
            CheckRoundToInt(MinusTwoAndAHalf, RoundingMode.MinMag, minusTwo);
            CheckRoundToInt(TwoAndAHalf, RoundingMode.Min, Two);
            CheckRoundToInt(MinusTwoAndAHalf, RoundingMode.Min, minusThree);
            CheckRoundToInt(TwoAndAHalf, RoundingMode.Max, Three);
            CheckRoundToInt(MinusTwoAndAHalf, RoundingMode.Max, minusTwo);

            // Without exact, the same results raise nothing.
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.RoundToInt(TwoAndAHalf, RoundingMode.Max, false, ref s), Three);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));
        }

        // 8086 rule: with two quiet NaNs, the one with the larger significand wins, whatever the
        // order and the sign. With a signaling NaN and a quiet NaN, the quiet one wins (and
        // invalid is raised). With two signaling NaNs the larger significand wins, quieted.
        [Test]
        public void TwoNaNs_LargerSignificandWins()
        {
            Float80 qSmall = new Float80(0x7FFF, 0xC000000000000001);
            Float80 qLarge = new Float80(0xFFFF, 0xC000000000000002);

            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Add(qSmall, qLarge, ref s), qLarge);
            AssertBits(ExtF80.Add(qLarge, qSmall, ref s), qLarge);
            AssertBits(ExtF80.Mul(qSmall, qLarge, ref s), qLarge);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));

            // Signaling 0x7FFF:BFFF... has the larger significand but the quiet one still wins.
            Float80 sLarge = new Float80(0x7FFF, 0xBFFFFFFFFFFFFFFF);
            s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Add(sLarge, qSmall, ref s), qSmall);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            // Two signaling NaNs: 0xA000... loses to 0xBFFF..., which comes back as 0xFFFF...
            Float80 sSmall = new Float80(0xFFFF, 0xA000000000000000);
            s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Div(sSmall, sLarge, ref s), new Float80(0x7FFF, 0xFFFFFFFFFFFFFFFF));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));
        }

        // A NaN converted to binary32 and binary64 keeps its sign and the top of its payload.
        // Binary64 keeps significand bits 62 to 11, binary32 bits 62 to 40. The payload of
        // 0xFFFF:C000000000000234 sits below bit 11, so it is lost in both, giving the negative
        // quiet NaNs 0xFFC00000 and 0xFFF8000000000000 (the 8086 default NaNs). Bit 11 of
        // 0x7FFF:C000000000000800 becomes bit 0 of 0x7FF8000000000001.
        // A binary32 signaling NaN 0x7F800001 comes in as 0x7FFF:C000010000000000 with invalid:
        // fraction bit 0 goes to significand bit 40, and bits 63 and 62 are set.
        [Test]
        public void NaNConversions_KeepSignAndPayload()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Float80 qNaN = new Float80(0xFFFF, 0xC000000000000234);
            Assert.That(ExtF80.ToF32(qNaN, ref s), Is.EqualTo(0xFFC00000u));
            Assert.That(ExtF80.ToF64(qNaN, ref s), Is.EqualTo(0xFFF8000000000000UL));
            Assert.That(ExtF80.ToF64(new Float80(0x7FFF, 0xC000000000000800), ref s), Is.EqualTo(0x7FF8000000000001UL));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));

            AssertBits(ExtF80.FromF32(0x7F800001, ref s), new Float80(0x7FFF, 0xC000010000000000));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));
        }

        // Equal values compare equal across the two zeros; any NaN makes Lt and Le raise invalid,
        // while the quiet forms raise it only for a signaling NaN.
        [Test]
        public void Comparisons()
        {
            Float80 minusZero = new Float80(0x8000, 0);
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(ExtF80.Eq(Zero, minusZero, ref s), Is.True);
            Assert.That(ExtF80.Lt(One, Two, ref s), Is.True);
            Assert.That(ExtF80.Lt(Two, One, ref s), Is.False);
            Assert.That(ExtF80.Le(One, One, ref s), Is.True);
            Assert.That(ExtF80.Lt(new Float80(0xC000, 0x8000000000000000), One, ref s), Is.True);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));

            Assert.That(ExtF80.LtQuiet(DefaultNaN, One, ref s), Is.False);
            Assert.That(ExtF80.LeQuiet(DefaultNaN, One, ref s), Is.False);
            Assert.That(ExtF80.Eq(DefaultNaN, DefaultNaN, ref s), Is.False);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.None));

            Assert.That(ExtF80.Lt(DefaultNaN, One, ref s), Is.False);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(ExtF80.EqSignaling(DefaultNaN, One, ref s), Is.False);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Invalid));
        }

        // Integers in: -1 is 0xBFFF:8000000000000000, int.MinValue is -2^31 = 0xC01E:8000...,
        // long.MinValue is -2^63 = 0xC03E:8000..., zero is all zero.
        [Test]
        public void FromIntegers()
        {
            AssertBits(ExtF80.FromI32(-1), new Float80(0xBFFF, 0x8000000000000000));
            AssertBits(ExtF80.FromI32(int.MinValue), new Float80(0xC01E, 0x8000000000000000));
            AssertBits(ExtF80.FromI32(0), Zero);
            AssertBits(ExtF80.FromI64(long.MinValue), new Float80(0xC03E, 0x8000000000000000));
            AssertBits(ExtF80.FromI64(3), Three);
        }

        // RoundedUp is set only when the magnitude went up. 2/3 is 1.0101... x 2^-1, the same
        // significand bits as 1/3, so it rounds up at precision 80. Converting 1/3 (rounded up
        // in 80 bits) to binary64 rounds down to 0x3FD5555555555555 (the 11 bits dropped from
        // 0xAAAAAAAAAAAAAAAB are 0x2AB, below half); to binary32 it rounds up to 0x3EAAAAAB.
        [Test]
        public void RoundedUp_TrueOnlyWhenTheMagnitudeWentUp()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.Div(Two, Three, ref s), new Float80(0x3FFE, 0xAAAAAAAAAAAAAAAB));
            Assert.That(s.RoundedUp, Is.True);

            // Toward zero never rounds up.
            s = new SoftFloatState(RoundingMode.MinMag);
            AssertBits(ExtF80.Div(Two, Three, ref s), new Float80(0x3FFE, 0xAAAAAAAAAAAAAAAA));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Inexact));
            Assert.That(s.RoundedUp, Is.False);

            // Rounding down (toward minus infinity) of a negative value increases its magnitude.
            s = new SoftFloatState(RoundingMode.Min);
            AssertBits(ExtF80.Div(new Float80(0xC000, 0x8000000000000000), Three, ref s), new Float80(0xBFFE, 0xAAAAAAAAAAAAAAAB));
            Assert.That(s.RoundedUp, Is.True);

            Float80 oneThird = new Float80(0x3FFD, 0xAAAAAAAAAAAAAAAB);
            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(ExtF80.ToF64(oneThird, ref s), Is.EqualTo(0x3FD5555555555555UL));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Inexact));
            Assert.That(s.RoundedUp, Is.False);

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(ExtF80.ToF32(oneThird, ref s), Is.EqualTo(0x3EAAAAABu));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Inexact));
            Assert.That(s.RoundedUp, Is.True);
        }

        // The binary32 and binary64 rounding also sets RoundedUp, without changing their
        // results or flags: 1/3 in binary32 rounds up (0x3EAAAAAB), in binary64 down
        // (0x3FD5555555555555).
        [Test]
        public void RoundedUp_AlsoFromBinary32AndBinary64Rounding()
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F32.Div(0x3F800000, 0x40400000, ref s), Is.EqualTo(0x3EAAAAABu));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Inexact));
            Assert.That(s.RoundedUp, Is.True);

            s = new SoftFloatState(RoundingMode.NearEven);
            Assert.That(F64.Div(0x3FF0000000000000, 0x4008000000000000, ref s), Is.EqualTo(0x3FD5555555555555UL));
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Inexact));
            Assert.That(s.RoundedUp, Is.False);
        }

        private static void CheckRoundToInt(Float80 a, RoundingMode mode, Float80 expected)
        {
            SoftFloatState s = new SoftFloatState(RoundingMode.NearEven);
            AssertBits(ExtF80.RoundToInt(a, mode, true, ref s), expected);
            Assert.That(s.ExceptionFlags, Is.EqualTo(ExceptionFlags.Inexact), mode.ToString());
        }

        private static void AssertBits(Float80 actual, Float80 expected)
        {
            Assert.That(
                actual.SignExp.ToString("X4") + ":" + actual.Significand.ToString("X16"),
                Is.EqualTo(expected.SignExp.ToString("X4") + ":" + expected.Significand.ToString("X16")));
        }
    }
}
