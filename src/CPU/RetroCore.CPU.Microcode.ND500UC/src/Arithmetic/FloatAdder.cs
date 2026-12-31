//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Numerics;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The adder of the floating point unit: the smaller number goes through the right shifter, the two are added or subtracted, a priority
    /// encoder and a left shifter normalise the result, and it is rounded.
    /// </summary>
    /// <remarks>
    /// The steps are those of NEC-01 page 69 and the rounding is that of ND-05.009.4, 7.2.7: up when G is 1 and St or L is 1. Everything is
    /// whole numbers of the machine's own width, 54 + 1 bits. A PC's <c>double</c> has 52 + 1 and loses the last two.
    /// </remarks>
    public static class FloatAdder
    {
        private const int FractionBits = 54;

        // Below the last bit: G, one more that becomes G when the result is moved one place to the left, and St.
        private const int ExtraBits = 3;
        private const int Leading = FractionBits + ExtraBits;
        private const int LargestExponent = 511;

        /// <summary>
        /// Adds or subtracts two numbers. A 32-bit number is given with 0 as its least significant half.
        /// </summary>
        /// <param name="aMost">The first operand, most significant half.</param>
        /// <param name="aLeast">The first operand, least significant half.</param>
        /// <param name="bMost">The second operand, most significant half.</param>
        /// <param name="bLeast">The second operand, least significant half.</param>
        /// <param name="subtract">True for the first minus the second.</param>
        /// <param name="single">True to round to 32 bits.</param>
        /// <returns>The result and its status.</returns>
        public static FloatResult Add(uint aMost, uint aLeast, uint bMost, uint bLeast, bool subtract, bool single)
        {
            Unpack(aMost, aLeast, out bool aSign, out int aExponent, out ulong a);
            Unpack(bMost, bLeast, out bool bSign, out int bExponent, out ulong b);
            bSign ^= subtract;

            // The magnitudes are compared, so that the smaller one is shifted and the difference is never negative. An operand that is 0
            // has exponent 0 and no bits, so it is always the smaller.
            if (bExponent > aExponent || (bExponent == aExponent && b > a))
            {
                (aSign, bSign) = (bSign, aSign);
                (aExponent, bExponent) = (bExponent, aExponent);
                (a, b) = (b, a);
            }

            b = ShiftRight(b, aExponent - bExponent);
            ulong sum = aSign == bSign ? a + b : a - b;
            if (sum == 0)
            {
                return new FloatResult(0, 0, true, false, false, false);
            }

            int exponent = aExponent + BitOperations.Log2(sum) - Leading;
            sum = exponent > aExponent ? ShiftRight(sum, exponent - aExponent) : sum << (aExponent - exponent);
            return Round(aSign, exponent, sum, single);
        }

        // Exponent 0 is exactly zero whatever the sign and the mantissa are (ND-05.009.4, 7.2.5).
        private static void Unpack(uint most, uint least, out bool sign, out int exponent, out ulong mantissa)
        {
            exponent = (int)((most & Float500.Exp) >> 22);
            sign = exponent != 0 && (most & Float500.Sign) != 0;
            mantissa = exponent == 0 ? 0 : ((1UL << FractionBits) | ((ulong)(most & Float500.Mant) << 32) | least) << ExtraBits;
        }

        // The last bit of the result is the OR of everything that is shifted out (St).
        private static ulong ShiftRight(ulong value, int count)
        {
            if (count > Leading)
            {
                return value != 0 ? 1UL : 0UL;
            }

            ulong shifted = value >> count;
            return shifted << count == value ? shifted : shifted | 1;
        }

        private static FloatResult Round(bool sign, int exponent, ulong mantissa, bool single)
        {
            uint signBit = sign ? Float500.Sign : 0u;
            int below = single ? ExtraBits + 32 : ExtraBits;            // the bits to the right of L
            ulong last = 1UL << below;
            ulong guard = last >> 1;
            bool up = (mantissa & guard) != 0 && (mantissa & (last | (guard - 1))) != 0;
            mantissa = (mantissa & ~(last - 1)) + (up ? last : 0);
            if (mantissa >> (Leading + 1) != 0)
            {
                mantissa >>= 1;
                exponent++;
            }

            if (exponent > LargestExponent)
            {
                return new FloatResult(signBit | Float500.Exp | Float500.Mant, single ? 0 : uint.MaxValue, false, sign, true, false);
            }

            if (exponent < 1)
            {
                // The only -0 there is comes from an underflow (7.2.5).
                return new FloatResult(signBit, 0, true, sign, false, true);
            }

            ulong fraction = mantissa >> ExtraBits;
            return new FloatResult(signBit | ((uint)exponent << 22) | ((uint)(fraction >> 32) & Float500.Mant), (uint)fraction, false, sign, false, false);
        }
    }

    /// <summary>A result of the floating point unit.</summary>
    /// <param name="Most">The most significant half, or the whole 32-bit number.</param>
    /// <param name="Least">The least significant half.</param>
    /// <param name="Zero">The result is 0.</param>
    /// <param name="Negative">The result is negative; after an underflow, what it would have been.</param>
    /// <param name="Overflow">It was too large; the largest number is given.</param>
    /// <param name="Underflow">It was too small; 0 with the sign is given.</param>
    public readonly record struct FloatResult(uint Most, uint Least, bool Zero, bool Negative, bool Overflow, bool Underflow);
}
