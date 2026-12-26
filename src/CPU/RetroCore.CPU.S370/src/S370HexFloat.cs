//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// A hexadecimal floating-point number taken apart: sign, characteristic and fraction.
    /// </summary>
    /// <remarks>
    /// The characteristic is held as a plain integer so a result can be carried outside 0-127
    /// until the caller decides what an exponent overflow or underflow does with it. The fraction
    /// holds the digits right-aligned: 6 digits (short), 14 (long) or 28 (extended); 28 digits
    /// are 112 bits, and the working width with a guard digit and a carry is 120 bits, so
    /// <see cref="UInt128"/> holds every intermediate value of add, subtract and halve exactly.
    /// </remarks>
    public struct S370HexFloatValue
    {
        /// <summary>True for a minus sign (sign bit one).</summary>
        public bool Negative;

        /// <summary>The characteristic (excess-64 exponent); may be outside 0-127 in a result.</summary>
        public int Characteristic;

        /// <summary>The fraction digits, right-aligned.</summary>
        public UInt128 Fraction;
    }

    /// <summary>
    /// What an arithmetic step found about its result, before the program mask is applied.
    /// </summary>
    public enum S370HexFloatStatus : byte
    {
        /// <summary>The result is in range.</summary>
        None = 0,

        /// <summary>The characteristic exceeds 127 and the fraction is not zero.</summary>
        ExponentOverflow = 1,

        /// <summary>The characteristic is below zero and the fraction is not zero.</summary>
        ExponentUnderflow = 2,

        /// <summary>
        /// Add or subtract produced a zero intermediate fraction. The value holds the
        /// intermediate characteristic, a zero fraction and a plus sign.
        /// </summary>
        Significance = 3,
    }

    /// <summary>
    /// System/360 and System/370 hexadecimal floating-point arithmetic, digit for digit as the
    /// Principles of Operation define it. No host floating-point type is used anywhere: a host
    /// <c>double</c> has a 53-bit binary significand and cannot hold a 56-bit hexadecimal fraction.
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> GA22-7000-4 "Floating-Point Instructions", pages 157-170; the
    /// System/360 rules are the same (GA22-6821-8, floating-point chapter: one guard digit in
    /// add, subtract, compare, halve and multiply; truncation, never rounding, except in
    /// LOAD ROUNDED, which the System/360 manual does not have).</para>
    /// <para><b>The manual defines these results exactly.</b> Every rule below is the manual's:
    /// the operand with the smaller characteristic is shifted right keeping ONE guard digit
    /// (digits beyond it are lost, not remembered); a carry shifts the sum right one digit;
    /// normalization shifts left with the guard digit taking part; the result is then truncated.
    /// Multiply keeps "the exact fraction product truncated" with one guard digit for a single
    /// normalizing shift; divide keeps the exact quotient truncated. These are the architected
    /// results every model must give, so computing them exactly is the hardware behaviour, not a
    /// shortcut around it.</para>
    /// <para>This class is pure arithmetic with no CPU state, so it can be reused by any tool
    /// that needs IBM hexadecimal floating point (a debugger display, a converter).</para>
    /// </remarks>
    public static class S370HexFloat
    {
        /// <summary>Fraction digits in the short format.</summary>
        public const int ShortDigits = 6;

        /// <summary>Fraction digits in the long format.</summary>
        public const int LongDigits = 14;

        /// <summary>Fraction digits in the extended format.</summary>
        public const int ExtendedDigits = 28;

        // ------------------------------------------------------------------ pack and unpack

        /// <summary>Unpack a short number from the left 32 bits of a register.</summary>
        /// <param name="register">The 64-bit register contents.</param>
        /// <returns>The number.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static S370HexFloatValue UnpackShort(ulong register) => UnpackShortWord((uint)(register >> 32));

        /// <summary>Unpack a short number from a 32-bit word.</summary>
        /// <param name="word">The word.</param>
        /// <returns>The number.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static S370HexFloatValue UnpackShortWord(uint word)
        {
            S370HexFloatValue v;
            v.Negative = (word & 0x80000000u) != 0;
            v.Characteristic = (int)(word >> 24) & 0x7F;
            v.Fraction = word & 0x00FFFFFFu;
            return v;
        }

        /// <summary>Unpack a long number.</summary>
        /// <param name="register">The 64-bit register or doubleword.</param>
        /// <returns>The number.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static S370HexFloatValue UnpackLong(ulong register)
        {
            S370HexFloatValue v;
            v.Negative = (register & 0x8000000000000000ul) != 0;
            v.Characteristic = (int)(register >> 56) & 0x7F;
            v.Fraction = register & 0x00FFFFFFFFFFFFFFul;
            return v;
        }

        /// <summary>
        /// Unpack an extended number. The low part's sign and characteristic are ignored
        /// (page 158): only its 14 fraction digits are used.
        /// </summary>
        /// <param name="high">The high-order part.</param>
        /// <param name="low">The low-order part.</param>
        /// <returns>The number.</returns>
        public static S370HexFloatValue UnpackExtended(ulong high, ulong low)
        {
            S370HexFloatValue v = UnpackLong(high);
            v.Fraction = (v.Fraction << 56) | (low & 0x00FFFFFFFFFFFFFFul);
            return v;
        }

        /// <summary>
        /// Pack a short result into the left half of a register; the right half is kept
        /// (page 158: "the rightmost 32 bit positions of the register remain unchanged").
        /// </summary>
        /// <param name="v">The result; its characteristic is stored modulo 128.</param>
        /// <param name="register">The old register contents.</param>
        /// <returns>The new register contents.</returns>
        public static ulong PackShort(in S370HexFloatValue v, ulong register)
        {
            return ((ulong)PackShortWord(v) << 32) | (register & 0xFFFFFFFFul);
        }

        /// <summary>Pack a short result into a 32-bit word.</summary>
        /// <param name="v">The result; its characteristic is stored modulo 128.</param>
        /// <returns>The word.</returns>
        public static uint PackShortWord(in S370HexFloatValue v)
        {
            return (v.Negative ? 0x80000000u : 0) | ((uint)(v.Characteristic & 0x7F) << 24) | ((uint)v.Fraction & 0x00FFFFFFu);
        }

        /// <summary>Pack a long result.</summary>
        /// <param name="v">The result; its characteristic is stored modulo 128.</param>
        /// <returns>The doubleword.</returns>
        public static ulong PackLong(in S370HexFloatValue v)
        {
            return (v.Negative ? 0x8000000000000000ul : 0) | ((ulong)(uint)(v.Characteristic & 0x7F) << 56) | ((ulong)v.Fraction & 0x00FFFFFFFFFFFFFFul);
        }

        /// <summary>
        /// Pack an extended result into its two parts (page 158): the low part gets the same
        /// sign and a characteristic 14 less (plus 128 when that goes below zero); a true zero
        /// makes both parts true zero.
        /// </summary>
        /// <param name="v">The result; its characteristic is stored modulo 128.</param>
        /// <param name="high">The high-order part.</param>
        /// <param name="low">The low-order part.</param>
        public static void PackExtended(in S370HexFloatValue v, out ulong high, out ulong low)
        {
            if (IsTrueZero(v))
            {
                high = 0;
                low = 0;
                return;
            }

            PackExtendedParts(v, out high, out low);
        }

        /// <summary>
        /// Pack an extended value into its two parts with no true-zero rule: both parts get the
        /// sign, the high part the characteristic modulo 128, the low part the characteristic
        /// 14 less modulo 128 (SA22-7832-13 page 18-21: "Wrap-around of the characteristic is
        /// independent of whether the result fraction is zero", MULTIPLY (AND ADD) UNNORMALIZED).
        /// </summary>
        /// <param name="v">The value; its characteristic is stored modulo 128.</param>
        /// <param name="high">The high-order part.</param>
        /// <param name="low">The low-order part.</param>
        public static void PackExtendedParts(in S370HexFloatValue v, out ulong high, out ulong low)
        {
            ulong sign = v.Negative ? 0x8000000000000000ul : 0;
            high = sign | ((ulong)(uint)(v.Characteristic & 0x7F) << 56) | ((ulong)(v.Fraction >> 56) & 0x00FFFFFFFFFFFFFFul);
            low = sign | ((ulong)(uint)((v.Characteristic - 14) & 0x7F) << 56) | ((ulong)v.Fraction & 0x00FFFFFFFFFFFFFFul);
        }

        /// <summary>A true zero: plus sign, zero characteristic, zero fraction.</summary>
        /// <returns>The value.</returns>
        public static S370HexFloatValue TrueZero() => default;

        /// <summary>True for a plus sign, zero characteristic and zero fraction.</summary>
        /// <param name="v">The value.</param>
        /// <returns>True for a true zero.</returns>
        public static bool IsTrueZero(in S370HexFloatValue v) => !v.Negative && v.Characteristic == 0 && v.Fraction == 0;

        // ------------------------------------------------------------------ add, subtract, compare

        /// <summary>
        /// ADD NORMALIZED / ADD UNNORMALIZED (pages 160-162), and SUBTRACT with the second
        /// operand's sign inverted by the caller.
        /// </summary>
        /// <param name="a">First operand.</param>
        /// <param name="b">Second operand.</param>
        /// <param name="digits">Fraction digits: 6, 14 or 28.</param>
        /// <param name="normalize">True for the normalized instructions.</param>
        /// <param name="result">The result (characteristic not yet reduced modulo 128).</param>
        /// <returns>What was found about the result.</returns>
        public static S370HexFloatStatus Add(in S370HexFloatValue a, in S370HexFloatValue b, int digits, bool normalize, out S370HexFloatValue result)
        {
            UInt128 sum = Intermediate(a, b, digits, out bool negative, out int characteristic);
            UInt128 one = Pow16(digits + 1);
            if (sum >= one)
            {
                // A carry: shift right one digit; the low digit falls off.
                sum >>= 4;
                characteristic++;
            }

            result.Characteristic = characteristic;
            if (normalize)
            {
                // Significance: the intermediate fraction INCLUDING the guard digit is zero.
                if (sum == 0) return Significance(characteristic, out result);
                UInt128 top = Pow16(digits);
                while (sum < top)
                {
                    sum <<= 4;
                    characteristic--;
                }

                result.Characteristic = characteristic;
                result.Fraction = sum >> 4;
                result.Negative = negative;
                return RangeCheck(result, true);
            }

            // Unnormalized: truncate the guard digit; it does NOT take part in the significance test.
            UInt128 fraction = sum >> 4;
            if (fraction == 0) return Significance(characteristic, out result);
            result.Fraction = fraction;
            result.Negative = negative;
            return characteristic > 127 ? S370HexFloatStatus.ExponentOverflow : S370HexFloatStatus.None;
        }

        /// <summary>
        /// COMPARE (page 163): equality by the rules of normalized subtraction, including the
        /// guard digit. Fractions of zero compare equal whatever the sign or characteristic.
        /// </summary>
        /// <param name="a">First operand.</param>
        /// <param name="b">Second operand.</param>
        /// <param name="digits">Fraction digits.</param>
        /// <returns>0 equal, 1 first low, 2 first high.</returns>
        public static int Compare(in S370HexFloatValue a, in S370HexFloatValue b, int digits)
        {
            S370HexFloatValue negB = b;
            negB.Negative = !b.Negative;
            UInt128 diff = Intermediate(a, negB, digits, out bool negative, out _);
            if (diff == 0) return 0;
            return negative ? 1 : 2;
        }

        // ------------------------------------------------------------------ multiply, divide, halve

        /// <summary>
        /// MULTIPLY (pages 167-168): prenormalize both operands, characteristic c1 + c2 - 64,
        /// exact fraction product, one guard digit for a single normalizing left shift, then
        /// truncate to the product length. A zero fraction in either operand gives a true zero
        /// and no exception.
        /// </summary>
        /// <param name="a">Multiplicand.</param>
        /// <param name="b">Multiplier.</param>
        /// <param name="digits">Operand fraction digits: 6, 14 or 28.</param>
        /// <param name="resultDigits">Product fraction digits: 14 (short and long) or 28.</param>
        /// <param name="result">The product.</param>
        /// <returns>What was found about the result.</returns>
        public static S370HexFloatStatus Multiply(in S370HexFloatValue a, in S370HexFloatValue b, int digits, int resultDigits, out S370HexFloatValue result)
        {
            if (a.Fraction == 0 || b.Fraction == 0)
            {
                result = TrueZero();
                return S370HexFloatStatus.None;
            }

            S370HexFloatValue x = Prenormalize(a, digits);
            S370HexFloatValue y = Prenormalize(b, digits);
            int characteristic = x.Characteristic + y.Characteristic - 64;

            // The top (resultDigits + 1) digits of the 2*digits-digit exact product.
            int shift = 4 * ((2 * digits) - (resultDigits + 1));
            UInt128 top;
            if (digits <= LongDigits)
            {
                UInt128 product = x.Fraction * y.Fraction;
                top = shift >= 0 ? product >> shift : product << -shift;
            }
            else
            {
                Multiply128(x.Fraction, y.Fraction, out UInt128 hi, out UInt128 lo);
                top = ShiftRight256(hi, lo, shift);
            }

            if (top < Pow16(resultDigits))
            {
                // One leading zero digit: shift left, bringing in the guard digit.
                top <<= 4;
                characteristic--;
            }

            result.Negative = x.Negative != y.Negative;
            result.Characteristic = characteristic;
            result.Fraction = top >> 4;
            return RangeCheck(result, true);
        }

        /// <summary>
        /// DIVIDE (pages 163-164): prenormalize, characteristic c1 - c2 + 64, the exact quotient
        /// truncated, with a right shift of one digit when the dividend fraction is not below
        /// the divisor fraction. The caller handles a zero divisor (floating-point divide
        /// exception, suppressed); a zero dividend gives a true zero and no exception.
        /// </summary>
        /// <param name="a">Dividend.</param>
        /// <param name="b">Divisor; its fraction must not be zero.</param>
        /// <param name="digits">Fraction digits: 6 or 14.</param>
        /// <param name="result">The quotient.</param>
        /// <returns>What was found about the result.</returns>
        public static S370HexFloatStatus Divide(in S370HexFloatValue a, in S370HexFloatValue b, int digits, out S370HexFloatValue result)
        {
            if (a.Fraction == 0)
            {
                result = TrueZero();
                return S370HexFloatStatus.None;
            }

            S370HexFloatValue x = Prenormalize(a, digits);
            S370HexFloatValue y = Prenormalize(b, digits);
            int characteristic = x.Characteristic - y.Characteristic + 64;
            UInt128 q;
            if (x.Fraction >= y.Fraction)
            {
                characteristic++;
                q = (x.Fraction << (4 * (digits - 1))) / y.Fraction;
            }
            else
            {
                q = (x.Fraction << (4 * digits)) / y.Fraction;
            }

            result.Negative = x.Negative != y.Negative;
            result.Characteristic = characteristic;
            result.Fraction = q;
            return RangeCheck(result, true);
        }

        /// <summary>
        /// HALVE (page 164): shift the fraction right one bit into the guard digit, normalize
        /// with the guard digit, truncate. A zero fraction gives a true zero.
        /// </summary>
        /// <param name="a">The operand.</param>
        /// <param name="digits">Fraction digits: 6 or 14.</param>
        /// <param name="result">The half.</param>
        /// <returns>What was found about the result.</returns>
        public static S370HexFloatStatus Halve(in S370HexFloatValue a, int digits, out S370HexFloatValue result)
        {
            if (a.Fraction == 0)
            {
                result = TrueZero();
                return S370HexFloatStatus.None;
            }

            UInt128 x = (a.Fraction << 4) >> 1;
            int characteristic = a.Characteristic;
            UInt128 top = Pow16(digits);
            while (x < top)
            {
                x <<= 4;
                characteristic--;
            }

            result.Negative = a.Negative;
            result.Characteristic = characteristic;
            result.Fraction = x >> 4;
            return RangeCheck(result, true);
        }

        /// <summary>
        /// LOAD ROUNDED (pages 166-167): add one in the first bit after the shorter format's
        /// fraction, ignoring the sign; a carry out of the fraction shifts it right one digit and
        /// adds one to the characteristic. No normalization.
        /// </summary>
        /// <param name="a">The longer operand.</param>
        /// <param name="digits">The longer format's digits: 14 or 28.</param>
        /// <param name="resultDigits">The shorter format's digits: 6 or 14.</param>
        /// <param name="result">The rounded number.</param>
        /// <returns><see cref="S370HexFloatStatus.ExponentOverflow"/> or none.</returns>
        public static S370HexFloatStatus Round(in S370HexFloatValue a, int digits, int resultDigits, out S370HexFloatValue result)
        {
            int drop = 4 * (digits - resultDigits);
            UInt128 f = (a.Fraction + ((UInt128)1 << (drop - 1))) >> drop;
            int characteristic = a.Characteristic;
            if (f >= Pow16(resultDigits))
            {
                f >>= 4;
                characteristic++;
            }

            result.Negative = a.Negative;
            result.Characteristic = characteristic;
            result.Fraction = f;
            return characteristic > 127 ? S370HexFloatStatus.ExponentOverflow : S370HexFloatStatus.None;
        }

        // ------------------------------------------------------------------ HFP extensions (SA22-7832-13 chapter 18)

        /// <summary>
        /// MULTIPLY AND ADD / MULTIPLY AND SUBTRACT (SA22-7832-13 pages 18-19, 18-20):
        /// op3 times op2, then op1 added (or subtracted); "the exponent and fraction of the
        /// intermediate product and intermediate result are maintained exactly"; a nonzero
        /// intermediate result is normalized and truncated to the operand format. A zero
        /// intermediate result is a positive true zero; there is no significance exception.
        /// </summary>
        /// <remarks>
        /// The exact sum is formed in a 60-digit window with the term whose top digit is higher
        /// placed at the top. The other term is exact unless it reaches below the window; the
        /// digits that fall off are then kept as one "sticky" bit. That term is then at least four
        /// digits below the lowest digit of the top term, so the result's top digit is at least
        /// digit 30 of the window and the 15 digits the truncation looks at are exact; the sticky
        /// bit decides only whether a subtraction borrows, which is the exact answer.
        /// </remarks>
        /// <param name="op1">The first operand (the addend).</param>
        /// <param name="op2">The second operand.</param>
        /// <param name="op3">The third operand.</param>
        /// <param name="digits">Fraction digits: 6 (short) or 14 (long).</param>
        /// <param name="subtract">True for MULTIPLY AND SUBTRACT (op1 is subtracted).</param>
        /// <param name="result">The result (characteristic not yet reduced modulo 128).</param>
        /// <returns>What was found about the result (overflow or underflow, never significance).</returns>
        public static S370HexFloatStatus MultiplyAdd(in S370HexFloatValue op1, in S370HexFloatValue op2, in S370HexFloatValue op3, int digits, bool subtract, out S370HexFloatValue result)
        {
            const int Window = 60;

            // Product: exact, value = fP * 16^pLow; addend: value = fA * 16^aLow.
            UInt128 fP = op2.Fraction * op3.Fraction;
            int pLow = op2.Characteristic + op3.Characteristic - 128 - (2 * digits);
            bool pNeg = op2.Negative != op3.Negative;
            UInt128 fA = op1.Fraction;
            int aLow = op1.Characteristic - 64 - digits;
            bool aNeg = op1.Negative != subtract;

            // The window's lowest digit: the higher nominal top (low + digit count) sits at the top.
            int top = Math.Max(pLow + (2 * digits), aLow + digits);
            int windowLow = top - Window;
            Wide p = Place(fP, pLow - windowLow);
            Wide a = Place(fA, aLow - windowLow);

            Wide sum;
            bool negative;
            if (pNeg == aNeg)
            {
                sum = WideAdd(p, a);
                negative = pNeg;
            }
            else if (WideCompare(p, a) >= 0)
            {
                sum = WideSubtract(p, a);
                negative = pNeg;
            }
            else
            {
                sum = WideSubtract(a, p);
                negative = aNeg;
            }

            if (WideIsZero(sum))
            {
                result = TrueZero();
                return S370HexFloatStatus.None;
            }

            // Normalize: the top nonzero digit becomes the first fraction digit; truncate.
            int t = WideTopDigit(sum);
            int lowDigit = t - digits + 1;
            UInt128 fraction = lowDigit >= 0 ? WideShiftRight(sum, 4 * lowDigit).Lo : sum.Lo << (4 * -lowDigit);
            result.Negative = negative;
            result.Characteristic = windowLow + t + 1 + 64;
            result.Fraction = fraction & (Pow16(digits) - 1);
            return RangeCheck(result, true);
        }

        /// <summary>
        /// MULTIPLY UNNORMALIZED (SA22-7832-13 page 18-22): the exact 28-digit product of two
        /// 14-digit fractions, not inspected for leading zeros and not shifted; characteristic
        /// c2 + c3 - 64 kept as it is (the caller stores it modulo 128); sign the exclusive or
        /// of the operand signs, also for a zero fraction. No exception is possible.
        /// </summary>
        /// <param name="op2">The second operand (long).</param>
        /// <param name="op3">The third operand (long).</param>
        /// <returns>The intermediate extended result.</returns>
        public static S370HexFloatValue MultiplyUnnormalized(in S370HexFloatValue op2, in S370HexFloatValue op3)
        {
            S370HexFloatValue r;
            r.Negative = op2.Negative != op3.Negative;
            r.Characteristic = op2.Characteristic + op3.Characteristic - 64;
            r.Fraction = op2.Fraction * op3.Fraction;
            return r;
        }

        /// <summary>
        /// MULTIPLY AND ADD UNNORMALIZED (SA22-7832-13 pages 18-20, 18-21): the unnormalized
        /// product of op2 and op3 (see <see cref="MultiplyUnnormalized"/>), then the 14-digit
        /// addend op1 aligned to it by shifting left or right with every digit shifted out kept,
        /// added algebraically and exactly. Only the 28 digits aligned with the product's 28
        /// digits are kept (truncated on the left and on the right). The sign follows algebra,
        /// except a plus sign when the whole intermediate sum is zero. The characteristic is
        /// the product's. No exception is possible.
        /// </summary>
        /// <remarks>
        /// The window is the product's 28 digits plus 16 digits below them. An addend reaching
        /// further down keeps the lost digits as one sticky bit, which can only decide a borrow
        /// and the "whole sum is zero" test - both exactly right. An addend whose lowest digit is
        /// 29 or more digits above the product's lowest digit has no digit inside the 28 kept,
        /// so it is placed at 29: the kept digits, the sign and the zero test come out the same.
        /// </remarks>
        /// <param name="op1">The addend (long).</param>
        /// <param name="op2">The second operand (long).</param>
        /// <param name="op3">The third operand (long).</param>
        /// <returns>The intermediate extended result (characteristic not reduced modulo 128).</returns>
        public static S370HexFloatValue MultiplyAddUnnormalized(in S370HexFloatValue op1, in S370HexFloatValue op2, in S370HexFloatValue op3)
        {
            const int Below = 16;
            S370HexFloatValue product = MultiplyUnnormalized(op2, op3);

            // Addend shift in digits relative to the product's lowest digit:
            // (c1 - 64 - 14) - (cp - 64 - 28) = c1 - cp + 14.
            int shift = op1.Characteristic - product.Characteristic + LongDigits;
            if (shift > 29) shift = 29;
            Wide p = Place(product.Fraction, Below);
            Wide a = Place(op1.Fraction, shift + Below);

            Wide sum;
            bool negative;
            if (product.Negative == op1.Negative)
            {
                sum = WideAdd(p, a);
                negative = product.Negative;
            }
            else if (WideCompare(p, a) >= 0)
            {
                sum = WideSubtract(p, a);
                negative = product.Negative;
            }
            else
            {
                sum = WideSubtract(a, p);
                negative = op1.Negative;
            }

            S370HexFloatValue r;
            r.Negative = negative && !WideIsZero(sum);
            r.Characteristic = product.Characteristic;
            r.Fraction = WideShiftRight(sum, 4 * Below).Lo & (Pow16(ExtendedDigits) - 1);
            return r;
        }

        /// <summary>
        /// SQUARE ROOT (SA22-7832-13 page 18-23). A zero fraction gives a positive true zero
        /// whatever the sign and characteristic. A minus sign with a nonzero fraction is the
        /// square-root exception (the caller suppresses the instruction). Otherwise the operand
        /// is normalized; the result characteristic is (c + 64) / 2 for an even c, (c + 65) / 2
        /// for an odd c, when the fraction is first shifted right one digit into the guard digit;
        /// the intermediate fraction is the first digits + 1 digits of the exact square root,
        /// not rounded; a one is added to the leftmost bit of the guard digit and the guard digit
        /// is dropped. The sign is plus.
        /// </summary>
        /// <remarks>
        /// The square root is taken digit by digit with the restoring method, two bits of the
        /// radicand per result bit, over the whole radicand: for an even characteristic the
        /// radicand is F * 16^(digits + 2), for an odd one F * 16^(digits + 1), so its integer
        /// root is exactly the digits + 1 leading digits of the root of the (shifted) fraction.
        /// </remarks>
        /// <param name="a">The operand.</param>
        /// <param name="digits">Fraction digits: 6, 14 or 28.</param>
        /// <param name="result">The root (a true zero for a zero fraction).</param>
        /// <returns>False for the square-root exception (minus sign, nonzero fraction).</returns>
        public static bool SquareRoot(in S370HexFloatValue a, int digits, out S370HexFloatValue result)
        {
            if (a.Fraction == 0)
            {
                result = TrueZero();
                return true;
            }

            if (a.Negative)
            {
                result = default;
                return false;
            }

            S370HexFloatValue n = Prenormalize(a, digits);
            bool odd = (n.Characteristic & 1) != 0;
            Wide radicand = Place(n.Fraction, odd ? digits + 1 : digits + 2);
            UInt128 root = WideSquareRoot(radicand);

            result.Negative = false;
            result.Characteristic = (n.Characteristic + (odd ? 65 : 64)) >> 1;
            result.Fraction = (root + 8) >> 4;
            return true;
        }

        /// <summary>
        /// LOAD FP INTEGER (SA22-7832-13 page 18-15): the operand truncated (rounded toward
        /// zero) to an integer value in the same format and normalized; a zero result is a
        /// positive true zero. No exception is possible: normalizing only lowers the
        /// characteristic, and an integer value of one or more cannot underflow.
        /// </summary>
        /// <param name="a">The operand.</param>
        /// <param name="digits">Fraction digits: 6, 14 or 28.</param>
        /// <param name="result">The integer value.</param>
        public static void LoadInteger(in S370HexFloatValue a, int digits, out S370HexFloatValue result)
        {
            if (a.Fraction == 0)
            {
                result = TrueZero();
                return;
            }

            S370HexFloatValue n = Prenormalize(a, digits);
            int whole = n.Characteristic - 64;
            if (whole <= 0)
            {
                result = TrueZero();
                return;
            }

            if (whole < digits)
            {
                int drop = 4 * (digits - whole);
                n.Fraction = (n.Fraction >> drop) << drop;
            }

            result = n;
        }

        /// <summary>
        /// CONVERT FROM FIXED (SA22-7832-13 page 18-11): a signed binary integer to a
        /// normalized HFP number, truncated to the result length; zero gives a positive true zero.
        /// </summary>
        /// <param name="value">The integer (a 32-bit operand sign-extended).</param>
        /// <param name="digits">Result fraction digits: 6, 14 or 28.</param>
        /// <param name="result">The number.</param>
        public static void ConvertFromFixed(long value, int digits, out S370HexFloatValue result)
        {
            if (value == 0)
            {
                result = TrueZero();
                return;
            }

            // The magnitude as a 16-digit fraction with characteristic 64 + 16, then normalized.
            S370HexFloatValue v;
            v.Negative = value < 0;
            v.Characteristic = 64 + 16;
            v.Fraction = value < 0 ? (ulong)(-(value + 1)) + 1ul : (ulong)value;
            v = Prenormalize(v, 16);
            v.Fraction = digits < 16 ? v.Fraction >> (4 * (16 - digits)) : v.Fraction << (4 * (digits - 16));
            result = v;
        }

        /// <summary>
        /// CONVERT TO FIXED (SA22-7832-13 page 18-11): the operand rounded to an integer by the
        /// M3 method, then made a signed binary integer. A result out of range gives the largest
        /// number of the operand's sign and condition code 3. No exception is possible.
        /// </summary>
        /// <param name="a">The operand.</param>
        /// <param name="digits">Fraction digits: 6, 14 or 28.</param>
        /// <param name="mode">A valid M3 modifier: 0 or 5 toward 0, 1 nearest with ties away from 0, 4 nearest with ties to even, 6 toward plus, 7 toward minus.</param>
        /// <param name="bits">Result width: 32 or 64.</param>
        /// <param name="result">The integer.</param>
        /// <returns>The condition code: 0 zero operand, 1 less than zero, 2 greater than zero, 3 out of range.</returns>
        public static int ConvertToFixed(in S370HexFloatValue a, int digits, int mode, int bits, out long result)
        {
            result = 0;
            if (a.Fraction == 0) return 0;

            S370HexFloatValue n = Prenormalize(a, digits);
            bool negative = a.Negative;
            int whole = n.Characteristic - 64;
            UInt128 integer;
            int round; // 0 exact, 1 below one half, 2 exactly one half, 3 above one half
            if (whole > 16)
            {
                // At least 16^16 = 2^64: out of range for both widths.
                result = Largest(negative, bits);
                return 3;
            }

            if (whole >= digits)
            {
                integer = n.Fraction << (4 * (whole - digits));
                round = 0;
            }
            else if (whole > 0)
            {
                int drop = 4 * (digits - whole);
                integer = n.Fraction >> drop;
                round = Remainder(n.Fraction & (((UInt128)1 << drop) - 1), drop);
            }
            else if (whole == 0)
            {
                integer = 0;
                round = Remainder(n.Fraction, 4 * digits);
            }
            else
            {
                // Below 1/16: nonzero and below one half.
                integer = 0;
                round = 1;
            }

            bool up = round != 0 && (mode switch
            {
                1 => round >= 2,
                4 => round == 3 || (round == 2 && (integer & 1) != 0),
                6 => !negative,
                7 => negative,
                _ => false,
            });
            if (up) integer++;

            UInt128 limit = negative ? (UInt128)1 << (bits - 1) : ((UInt128)1 << (bits - 1)) - 1;
            if (integer > limit)
            {
                result = Largest(negative, bits);
                return 3;
            }

            result = negative ? -(long)(ulong)integer : (long)(ulong)integer;
            return negative ? 1 : 2;
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>
        /// Align and add (or subtract) two fractions with one guard digit (pages 160 and 163):
        /// both fractions get one extra low-order digit; the one with the smaller characteristic
        /// is shifted right, keeping the leftmost digit shifted out as the guard digit.
        /// </summary>
        /// <param name="a">First operand.</param>
        /// <param name="b">Second operand (sign already set for subtraction).</param>
        /// <param name="digits">Fraction digits.</param>
        /// <param name="negative">The sign of the intermediate sum; plus when it is zero.</param>
        /// <param name="characteristic">The larger characteristic.</param>
        /// <returns>The intermediate magnitude: digits + 1 digits and a possible carry.</returns>
        private static UInt128 Intermediate(in S370HexFloatValue a, in S370HexFloatValue b, int digits, out bool negative, out int characteristic)
        {
            UInt128 fa = a.Fraction << 4;
            UInt128 fb = b.Fraction << 4;
            int d = a.Characteristic - b.Characteristic;
            if (d >= 0)
            {
                characteristic = a.Characteristic;
                fb = d > digits + 1 ? 0 : fb >> (4 * d);
            }
            else
            {
                characteristic = b.Characteristic;
                fa = -d > digits + 1 ? 0 : fa >> (4 * -d);
            }

            UInt128 sum;
            if (a.Negative == b.Negative)
            {
                sum = fa + fb;
                negative = a.Negative;
            }
            else if (fa >= fb)
            {
                sum = fa - fb;
                negative = a.Negative;
            }
            else
            {
                sum = fb - fa;
                negative = b.Negative;
            }

            if (sum == 0) negative = false;
            return sum;
        }

        /// <summary>The significance result: zero fraction, plus sign, characteristic kept.</summary>
        /// <param name="characteristic">The intermediate characteristic.</param>
        /// <param name="result">The result.</param>
        /// <returns><see cref="S370HexFloatStatus.Significance"/>.</returns>
        private static S370HexFloatStatus Significance(int characteristic, out S370HexFloatValue result)
        {
            result.Negative = false;
            result.Characteristic = characteristic;
            result.Fraction = 0;
            return S370HexFloatStatus.Significance;
        }

        /// <summary>Overflow and underflow of a normalized, nonzero result.</summary>
        /// <param name="r">The result.</param>
        /// <param name="underflowPossible">False where underflow cannot occur.</param>
        /// <returns>The status.</returns>
        private static S370HexFloatStatus RangeCheck(in S370HexFloatValue r, bool underflowPossible)
        {
            if (r.Characteristic > 127) return S370HexFloatStatus.ExponentOverflow;
            if (underflowPossible && r.Characteristic < 0) return S370HexFloatStatus.ExponentUnderflow;
            return S370HexFloatStatus.None;
        }

        /// <summary>Shift a nonzero fraction left until its high digit is not zero.</summary>
        /// <param name="v">The operand.</param>
        /// <param name="digits">Fraction digits.</param>
        /// <returns>The normalized operand; the characteristic may go below zero.</returns>
        private static S370HexFloatValue Prenormalize(in S370HexFloatValue v, int digits)
        {
            S370HexFloatValue r = v;
            UInt128 top = Pow16(digits - 1);
            while (r.Fraction < top)
            {
                r.Fraction <<= 4;
                r.Characteristic--;
            }

            return r;
        }

        /// <summary>16 to the power n.</summary>
        /// <param name="n">Exponent, 0-31.</param>
        /// <returns>The power.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static UInt128 Pow16(int n) => (UInt128)1 << (4 * n);

        /// <summary>The full 256-bit product of two 128-bit values.</summary>
        /// <param name="a">First factor.</param>
        /// <param name="b">Second factor.</param>
        /// <param name="hi">High 128 bits.</param>
        /// <param name="lo">Low 128 bits.</param>
        private static void Multiply128(UInt128 a, UInt128 b, out UInt128 hi, out UInt128 lo)
        {
            ulong a0 = (ulong)a;
            ulong a1 = (ulong)(a >> 64);
            ulong b0 = (ulong)b;
            ulong b1 = (ulong)(b >> 64);
            UInt128 p00 = (UInt128)a0 * b0;
            UInt128 p01 = (UInt128)a0 * b1;
            UInt128 p10 = (UInt128)a1 * b0;
            UInt128 p11 = (UInt128)a1 * b1;
            UInt128 mid = (p00 >> 64) + (ulong)p01 + (ulong)p10;
            lo = (mid << 64) | (ulong)p00;
            hi = p11 + (p01 >> 64) + (p10 >> 64) + (mid >> 64);
        }

        /// <summary>Shift a 256-bit value right by 1-127 bits; the caller knows the result fits in 128.</summary>
        /// <param name="hi">High 128 bits.</param>
        /// <param name="lo">Low 128 bits.</param>
        /// <param name="shift">Bits, 1-127.</param>
        /// <returns>The low 128 bits of the shifted value.</returns>
        private static UInt128 ShiftRight256(UInt128 hi, UInt128 lo, int shift) => (lo >> shift) | (hi << (128 - shift));

        /// <summary>The largest integer of a sign for CONVERT TO FIXED out of range.</summary>
        /// <param name="negative">The operand sign.</param>
        /// <param name="bits">32 or 64.</param>
        /// <returns>-2^(bits-1) or 2^(bits-1) - 1.</returns>
        private static long Largest(bool negative, int bits)
        {
            if (bits == 64) return negative ? long.MinValue : long.MaxValue;
            return negative ? int.MinValue : int.MaxValue;
        }

        /// <summary>Classify the dropped part of a number being rounded to an integer.</summary>
        /// <param name="remainder">The dropped bits.</param>
        /// <param name="width">How many bits were dropped (1-127).</param>
        /// <returns>0 zero, 1 below one half, 2 exactly one half, 3 above one half.</returns>
        private static int Remainder(UInt128 remainder, int width)
        {
            if (remainder == 0) return 0;
            UInt128 half = (UInt128)1 << (width - 1);
            return remainder < half ? 1 : remainder == half ? 2 : 3;
        }

        /// <summary>
        /// Put a fraction into a 256-bit window, shifted left by <paramref name="shiftDigits"/>
        /// hexadecimal digits (right when negative). Digits shifted out on the right are kept
        /// as one sticky bit in bit 0, so a nonzero value never becomes zero.
        /// </summary>
        /// <param name="fraction">The fraction (at most 112 bits).</param>
        /// <param name="shiftDigits">Digits to shift; the caller keeps the result inside 256 bits.</param>
        /// <returns>The placed value.</returns>
        private static Wide Place(UInt128 fraction, int shiftDigits)
        {
            Wide w;
            w.Hi = 0;
            w.Lo = fraction;
            if (shiftDigits >= 0) return WideShiftLeft(w, 4 * shiftDigits);
            int bits = -4 * shiftDigits;
            if (bits >= 128) return fraction == 0 ? w : new Wide { Hi = 0, Lo = 1 };
            UInt128 lost = fraction & (((UInt128)1 << bits) - 1);
            w.Lo = (fraction >> bits) | (lost != 0 ? (UInt128)1 : 0);
            return w;
        }

        /// <summary>Shift left by 0-255 bits.</summary>
        /// <param name="v">The value.</param>
        /// <param name="bits">The shift.</param>
        /// <returns>The shifted value.</returns>
        private static Wide WideShiftLeft(Wide v, int bits)
        {
            if (bits == 0) return v;
            Wide r;
            if (bits >= 128)
            {
                r.Hi = v.Lo << (bits - 128);
                r.Lo = 0;
                return r;
            }

            r.Hi = (v.Hi << bits) | (v.Lo >> (128 - bits));
            r.Lo = v.Lo << bits;
            return r;
        }

        /// <summary>Shift right by 0-255 bits (bits shifted out are lost).</summary>
        /// <param name="v">The value.</param>
        /// <param name="bits">The shift.</param>
        /// <returns>The shifted value.</returns>
        private static Wide WideShiftRight(Wide v, int bits)
        {
            if (bits == 0) return v;
            Wide r;
            if (bits >= 128)
            {
                r.Lo = v.Hi >> (bits - 128);
                r.Hi = 0;
                return r;
            }

            r.Lo = (v.Lo >> bits) | (v.Hi << (128 - bits));
            r.Hi = v.Hi >> bits;
            return r;
        }

        /// <summary>a + b; the callers keep the sum below 2^256.</summary>
        /// <param name="a">First value.</param>
        /// <param name="b">Second value.</param>
        /// <returns>The sum.</returns>
        private static Wide WideAdd(Wide a, Wide b)
        {
            Wide r;
            r.Lo = a.Lo + b.Lo;
            r.Hi = a.Hi + b.Hi + (r.Lo < a.Lo ? (UInt128)1 : 0);
            return r;
        }

        /// <summary>a - b for a not below b.</summary>
        /// <param name="a">The larger value.</param>
        /// <param name="b">The smaller value.</param>
        /// <returns>The difference.</returns>
        private static Wide WideSubtract(Wide a, Wide b)
        {
            Wide r;
            r.Lo = a.Lo - b.Lo;
            r.Hi = a.Hi - b.Hi - (a.Lo < b.Lo ? (UInt128)1 : 0);
            return r;
        }

        /// <summary>Unsigned compare.</summary>
        /// <param name="a">First value.</param>
        /// <param name="b">Second value.</param>
        /// <returns>Negative, zero or positive.</returns>
        private static int WideCompare(Wide a, Wide b)
        {
            if (a.Hi != b.Hi) return a.Hi < b.Hi ? -1 : 1;
            if (a.Lo != b.Lo) return a.Lo < b.Lo ? -1 : 1;
            return 0;
        }

        /// <summary>True when all 256 bits are zero.</summary>
        /// <param name="v">The value.</param>
        /// <returns>True for zero.</returns>
        private static bool WideIsZero(Wide v) => v.Hi == 0 && v.Lo == 0;

        /// <summary>The index (0 = lowest) of the highest nonzero hexadecimal digit of a nonzero value.</summary>
        /// <param name="v">The value; must not be zero.</param>
        /// <returns>The digit index, 0-63.</returns>
        private static int WideTopDigit(Wide v)
        {
            int bit = v.Hi != 0 ? 255 - (int)UInt128.LeadingZeroCount(v.Hi) : 127 - (int)UInt128.LeadingZeroCount(v.Lo);
            return bit >> 2;
        }

        /// <summary>
        /// The integer square root of a 256-bit value, by the restoring digit-by-digit method:
        /// bring down two bits of the radicand, try (root * 4 + 1) against the partial
        /// remainder, and append a one or a zero to the root.
        /// </summary>
        /// <param name="v">The radicand.</param>
        /// <returns>The largest integer whose square does not exceed the radicand.</returns>
        /// <remarks>The partial remainder stays below 2 * root + 1, so it fits 128 bits for every
        /// radicand below 2^240; the largest one here is 232 bits (an extended fraction times 16^30).</remarks>
        private static UInt128 WideSquareRoot(Wide v)
        {
            UInt128 root = 0;
            UInt128 remainder = 0;
            for (int pair = 127; pair >= 0; pair--)
            {
                int bit = 2 * pair;
                UInt128 two = bit >= 128 ? (v.Hi >> (bit - 128)) & 3 : (v.Lo >> bit) & 3;
                remainder = (remainder << 2) | two;
                UInt128 trial = (root << 2) | 1;
                if (remainder >= trial)
                {
                    remainder -= trial;
                    root = (root << 1) | 1;
                }
                else
                {
                    root <<= 1;
                }
            }

            return root;
        }

        /// <summary>A 256-bit unsigned working value for the exact sums and the square root.</summary>
        private struct Wide
        {
            /// <summary>High 128 bits.</summary>
            public UInt128 Hi;

            /// <summary>Low 128 bits.</summary>
            public UInt128 Lo;
        }
    }
}
