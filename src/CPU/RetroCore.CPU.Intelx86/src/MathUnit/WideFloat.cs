//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Intelx86.MathUnit
{
    /// <summary>
    /// A binary floating-point number with a 128-bit significand and an unbounded exponent, made
    /// only of integer arithmetic. The math unit's transcendental instructions (FSIN, FCOS,
    /// FSINCOS, FPTAN, FPATAN, F2XM1, FYL2X, FYL2XP1) compute in it and round the answer to the
    /// 80-bit format once at the end.
    /// </summary>
    /// <remarks>
    /// <para>The value is <c>(-1)^Negative * Significand * 2^(Exponent - 127)</c>. A non-zero
    /// value is kept normalized: bit 127 of <see cref="Significand"/> is set. Zero has a
    /// significand of 0. There are no infinities or NaNs: the instructions sort those out before
    /// they compute.</para>
    /// <para>Every operation truncates toward zero at 128 bits, so a result carries about 126 good
    /// bits; the 80-bit result keeps 64, which leaves some 60 guard bits for the series and the
    /// argument reductions. No host <c>float</c>, <c>double</c> or <c>Math</c> function is used: a
    /// host double holds 53 bits, fewer than the 64 the result needs.</para>
    /// <para>Why this exists: Intel does not publish how the 486 computes its transcendental
    /// instructions, only how far the result may be from the exact value. This type gives a
    /// result close to the exact value (see Nuget/BUGS.md, "Intel x87 transcendental
    /// instructions do not run Intel's algorithm").</para>
    /// </remarks>
    internal readonly struct WideFloat
    {
        /// <summary>
        /// True when the number is below zero.
        /// </summary>
        public readonly bool Negative;

        /// <summary>
        /// The binary exponent: the value of bit 127 of the significand is 2 to this power.
        /// </summary>
        public readonly int Exponent;

        /// <summary>
        /// The significand, normalized so bit 127 is set; 0 for zero.
        /// </summary>
        public readonly UInt128 Significand;

        /// <summary>
        /// The bit at the top of a normalized significand.
        /// </summary>
        private static readonly UInt128 TopBit = UInt128.One << 127;

        /// <summary>
        /// Initializes a new instance of the <see cref="WideFloat"/> struct and normalizes it.
        /// </summary>
        /// <param name="negative">
        /// True for a value below zero.
        /// </param>
        /// <param name="exponent">
        /// The power of two of bit 127 of <paramref name="significand"/>.
        /// </param>
        /// <param name="significand">
        /// The significand; it need not be normalized.
        /// </param>
        public WideFloat(bool negative, int exponent, UInt128 significand)
        {
            if (significand == UInt128.Zero)
            {
                Negative = negative;
                Exponent = 0;
                Significand = UInt128.Zero;
                return;
            }
            int shift = (int)UInt128.LeadingZeroCount(significand);
            Negative = negative;
            Exponent = exponent - shift;
            Significand = significand << shift;
        }

        /// <summary>
        /// Gets a value indicating whether the number is zero.
        /// </summary>
        public bool IsZero => Significand == UInt128.Zero;

        /// <summary>
        /// The number zero.
        /// </summary>
        public static WideFloat Zero => new WideFloat(false, 0, UInt128.Zero);

        /// <summary>
        /// The number one.
        /// </summary>
        public static WideFloat One => new WideFloat(false, 0, TopBit);

        /// <summary>
        /// Makes a number from a whole number.
        /// </summary>
        /// <param name="value">
        /// The whole number.
        /// </param>
        /// <returns>
        /// The same value as a <see cref="WideFloat"/>.
        /// </returns>
        public static WideFloat FromInt(long value)
        {
            bool negative = value < 0;
            ulong magnitude = negative ? (ulong)(-(value + 1)) + 1 : (ulong)value;
            return new WideFloat(negative, 127, magnitude);
        }

        /// <summary>
        /// Makes a number from an 80-bit value that is finite (zero, denormal or normal).
        /// </summary>
        /// <param name="signExp">
        /// The sign bit and the 15-bit biased exponent.
        /// </param>
        /// <param name="significand">
        /// The 64-bit significand with its explicit integer bit.
        /// </param>
        /// <returns>
        /// The same value, exactly.
        /// </returns>
        public static WideFloat FromExtended(ushort signExp, ulong significand)
        {
            bool negative = (signExp & 0x8000) != 0;
            int biased = signExp & 0x7FFF;
            // A denormal (biased exponent 0) has the same scale as biased exponent 1.
            int unbiased = (biased == 0 ? 1 : biased) - 16383;
            // Bit 63 of the 80-bit significand weighs 2^unbiased; moved to bit 127 it still does.
            return new WideFloat(negative, unbiased, (UInt128)significand << 64);
        }

        /// <summary>
        /// Gives the number with its sign turned round.
        /// </summary>
        /// <returns>
        /// The negated number.
        /// </returns>
        public WideFloat Negate()
        {
            return new WideFloat(!Negative, Exponent, Significand);
        }

        /// <summary>
        /// Gives the number without its sign.
        /// </summary>
        /// <returns>
        /// The absolute value.
        /// </returns>
        public WideFloat Abs()
        {
            return new WideFloat(false, Exponent, Significand);
        }

        /// <summary>
        /// Multiplies the number by a power of two, exactly.
        /// </summary>
        /// <param name="power">
        /// The power of two.
        /// </param>
        /// <returns>
        /// The scaled number.
        /// </returns>
        public WideFloat Scale(int power)
        {
            if (IsZero)
            {
                return this;
            }
            return new WideFloat(Negative, Exponent + power, Significand);
        }

        /// <summary>
        /// Adds two numbers, truncating the sum to 128 bits.
        /// </summary>
        /// <param name="a">
        /// The first number.
        /// </param>
        /// <param name="b">
        /// The second number.
        /// </param>
        /// <returns>
        /// The sum.
        /// </returns>
        public static WideFloat Add(WideFloat a, WideFloat b)
        {
            if (a.IsZero)
            {
                return b;
            }
            if (b.IsZero)
            {
                return a;
            }
            // Put the larger magnitude in a.
            if (b.Exponent > a.Exponent || (b.Exponent == a.Exponent && b.Significand > a.Significand))
            {
                WideFloat t = a;
                a = b;
                b = t;
            }
            int diff = a.Exponent - b.Exponent;
            if (diff >= 128)
            {
                return a;
            }
            // One guard bit on each side keeps the carry of an addition: work one bit lower.
            UInt128 sa = a.Significand >> 1;
            UInt128 sb = (b.Significand >> 1) >> diff;
            if (a.Negative == b.Negative)
            {
                return new WideFloat(a.Negative, a.Exponent + 1, sa + sb);
            }
            return new WideFloat(a.Negative, a.Exponent + 1, sa - sb);
        }

        /// <summary>
        /// Subtracts <paramref name="b"/> from <paramref name="a"/>.
        /// </summary>
        /// <param name="a">
        /// The number subtracted from.
        /// </param>
        /// <param name="b">
        /// The number subtracted.
        /// </param>
        /// <returns>
        /// The difference.
        /// </returns>
        public static WideFloat Sub(WideFloat a, WideFloat b)
        {
            return Add(a, b.Negate());
        }

        /// <summary>
        /// Multiplies two numbers, keeping the top 128 bits of the 256-bit product.
        /// </summary>
        /// <param name="a">
        /// The first factor.
        /// </param>
        /// <param name="b">
        /// The second factor.
        /// </param>
        /// <returns>
        /// The product.
        /// </returns>
        public static WideFloat Mul(WideFloat a, WideFloat b)
        {
            if (a.IsZero || b.IsZero)
            {
                return Zero;
            }
            UInt128 high = MulHigh(a.Significand, b.Significand);
            // Both significands lie in [2^127, 2^128), so the product lies in [2^254, 2^256):
            // its top 128 bits weigh 2^(Ea + Eb + 1) at bit 127.
            return new WideFloat(a.Negative != b.Negative, a.Exponent + b.Exponent + 1, high);
        }

        /// <summary>
        /// Divides <paramref name="a"/> by <paramref name="b"/>, keeping 128 quotient bits.
        /// </summary>
        /// <param name="a">
        /// The dividend.
        /// </param>
        /// <param name="b">
        /// The divisor, not zero.
        /// </param>
        /// <returns>
        /// The quotient.
        /// </returns>
        public static WideFloat Div(WideFloat a, WideFloat b)
        {
            if (a.IsZero)
            {
                return Zero;
            }
            // Long division, one quotient bit per step. The remainder stays below the divisor,
            // which is below 2^128, so it is kept with one extra top bit in a separate flag.
            UInt128 divisor = b.Significand;
            UInt128 remainder = a.Significand;
            int exponent = a.Exponent - b.Exponent;
            if (remainder < divisor)
            {
                // The first quotient bit is one place lower; the shifted-out top bit is the
                // 129th bit of the remainder, and the subtraction below wraps it away correctly
                // because the true difference is below the divisor.
                exponent--;
                remainder <<= 1;
            }
            remainder -= divisor;
            UInt128 quotient = UInt128.One;
            bool carry;
            for (int i = 0; i < 127; i++)
            {
                carry = (remainder >> 127) != UInt128.Zero;
                remainder <<= 1;
                quotient <<= 1;
                if (carry || remainder >= divisor)
                {
                    remainder -= divisor;
                    quotient |= UInt128.One;
                }
            }
            return new WideFloat(a.Negative != b.Negative, exponent, quotient);
        }

        /// <summary>
        /// The square root of a number that is not below zero, by Newton's iteration.
        /// </summary>
        /// <param name="a">
        /// The number, zero or above.
        /// </param>
        /// <returns>
        /// The square root.
        /// </returns>
        public static WideFloat Sqrt(WideFloat a)
        {
            if (a.IsZero)
            {
                return Zero;
            }
            // Start from the square root of the exponent's power of two times 1 (or 1.5 for an
            // odd exponent's extra factor of two): good to about one bit. Each step doubles the
            // good bits, so eight steps pass the 128 bits kept.
            int half = a.Exponent >> 1;
            WideFloat x = (a.Exponent & 1) != 0
                ? new WideFloat(false, half, (UInt128)0xB504F333F9DE6484UL << 64)   // about sqrt(2)
                : new WideFloat(false, half, TopBit);
            for (int i = 0; i < 8; i++)
            {
                x = Add(x, Div(a, x)).Scale(-1);
            }
            return x;
        }

        /// <summary>
        /// Compares the magnitudes of two numbers.
        /// </summary>
        /// <param name="a">
        /// The first number.
        /// </param>
        /// <param name="b">
        /// The second number.
        /// </param>
        /// <returns>
        /// Less than zero when |a| &lt; |b|, zero when equal, more than zero when |a| &gt; |b|.
        /// </returns>
        public static int CompareMagnitude(WideFloat a, WideFloat b)
        {
            if (a.IsZero || b.IsZero)
            {
                return a.IsZero ? (b.IsZero ? 0 : -1) : 1;
            }
            if (a.Exponent != b.Exponent)
            {
                return a.Exponent < b.Exponent ? -1 : 1;
            }
            return a.Significand.CompareTo(b.Significand);
        }

        /// <summary>
        /// The top 128 bits of the 256-bit product of two 128-bit numbers.
        /// </summary>
        /// <param name="a">
        /// The first factor.
        /// </param>
        /// <param name="b">
        /// The second factor.
        /// </param>
        /// <returns>
        /// The product shifted right by 128 bits.
        /// </returns>
        private static UInt128 MulHigh(UInt128 a, UInt128 b)
        {
            ulong a1 = (ulong)(a >> 64);
            ulong a0 = (ulong)a;
            ulong b1 = (ulong)(b >> 64);
            ulong b0 = (ulong)b;
            ulong p00High = Math.BigMul(a0, b0, out _);
            ulong p01High = Math.BigMul(a0, b1, out ulong p01Low);
            ulong p10High = Math.BigMul(a1, b0, out ulong p10Low);
            ulong p11High = Math.BigMul(a1, b1, out ulong p11Low);
            // Sum the middle column (bits 64..127) to find its carry into bit 128.
            UInt128 middle = (UInt128)p00High + p01Low + p10Low;
            UInt128 upper = ((UInt128)p11High << 64) + p11Low + p01High + p10High + (middle >> 64);
            return upper;
        }
    }
}
