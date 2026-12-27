//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;
using System.Collections.Generic;
using System.Numerics;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Reference model of the ND-500 decimal operands (ND-05.009.4 chapter 17), used to compute
    /// corpus expectations for PADD PSUB PMPY PCOMP PSHIFT PPACK PUPACK PWCONV WPCONV.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Descriptor (DESCRIPTOR FORMAT FOR ASCII AND BCD): word 0 holds SGN in bits 26-24, SC in
    /// bits 23-16 as a two's complement byte, FW in bits 15-0 (range 0..31); word 1 is the
    /// address of the leftmost byte. A value is its digits times 10**(-SC).
    /// </para>
    /// <para>
    /// Packed: FW nibbles including the sign nibble, right justified in (FW+1)/2 bytes, with the
    /// sign last. Results use 1100 for plus and 1101 for minus; bit 26 in the destination
    /// descriptor stores 1111 instead.
    /// </para>
    /// <para>
    /// Values here are a BigInteger mantissa and a decimal scale, not digit arrays, so this is
    /// an independent calculation from the nd500x C implementation.
    /// </para>
    /// </remarks>
    public static class ND500Decimal
    {
        public const int SgnEmbeddedTrailing = 0;
        public const int SgnSeparateTrailing = 1;
        public const int SgnEmbeddedLeading = 2;
        public const int SgnSeparateLeading = 3;
        public const int SgnUnsigned = 4;

        public const uint StZ = 0x20, StS = 0x80, StK = 0x100, StO = 0x200, StIvo = 0x800, StBo = 0x8000;

        /// <summary>The first descriptor word.</summary>
        public static uint DescriptorWord(int sgn, int sc, int fw) =>
            ((uint)sgn << 24) | ((uint)(byte)(sbyte)sc << 16) | (uint)fw;

        /// <summary>Packed bytes for digits (most significant first) and a sign nibble.</summary>
        public static byte[] Packed(string digits, int signNibble, int fw)
        {
            int bytes = (fw + 1) / 2;
            var nib = new int[bytes * 2];
            nib[nib.Length - 1] = signNibble;
            int cap = fw - 1;
            if (digits.Length > cap) throw new ArgumentException("more digits than the field holds");
            for (int i = 0; i < digits.Length; i++)
            {
                nib[nib.Length - 2 - i] = digits[digits.Length - 1 - i] - '0';
            }
            var b = new byte[bytes];
            for (int i = 0; i < bytes; i++) b[i] = (byte)((nib[2 * i] << 4) | nib[2 * i + 1]);
            return b;
        }

        /// <summary>A packed operand's value: digits * 10**-sc, negative for sign 1011 or 1101.</summary>
        public static (BigInteger mantissa, int scale) PackedValue(string digits, int signNibble, int sc)
        {
            BigInteger m = digits.Length == 0 ? BigInteger.Zero : BigInteger.Parse(digits);
            if (signNibble == 0xB || signNibble == 0xD) m = -m;
            return (m, sc);
        }

        /// <summary>a +/- b at the finer scale.</summary>
        public static (BigInteger, int) Add((BigInteger m, int s) a, (BigInteger m, int s) b, bool subtract)
        {
            int s = Math.Max(a.s, b.s);
            BigInteger x = a.m * BigInteger.Pow(10, s - a.s);
            BigInteger y = b.m * BigInteger.Pow(10, s - b.s);
            return (subtract ? x - y : x + y, s);
        }

        public static (BigInteger, int) Mul((BigInteger m, int s) a, (BigInteger m, int s) b) =>
            (a.m * b.m, a.s + b.s);

        /// <summary>
        /// Scale v to the destination scale, rounding if asked ("the leftmost digit not stored is
        /// inspected. If this digit is 5, 6, 7, 8 or 9 the least significant digit actually stored
        /// is incremented by 1"), and keep cap digits. On overflow "the result is replaced by the
        /// correctly signed least significant digits".
        /// </summary>
        public static Stored Fit((BigInteger m, int s) v, int sc, bool round, int cap)
        {
            BigInteger mag = BigInteger.Abs(v.m);
            bool negative = v.m.Sign < 0;
            if (sc >= v.s)
            {
                mag *= BigInteger.Pow(10, sc - v.s);
            }
            else
            {
                BigInteger p = BigInteger.Pow(10, v.s - sc);
                BigInteger q = mag / p;
                if (round && (mag / (p / 10)) % 10 >= 5) q += 1;
                mag = q;
            }
            BigInteger limit = BigInteger.Pow(10, cap);
            var st = new Stored
            {
                Negative = negative && !mag.IsZero,
                Overflow = mag >= limit,
                Digits = mag % limit,
            };
            st.Zero = st.Digits.IsZero;
            return st;
        }

        public sealed class Stored
        {
            public BigInteger Digits;   // the stored magnitude
            public bool Negative;       // sign of the correct result
            public bool Overflow;
            public bool Zero;
        }

        /// <summary>Stored packed bytes for a destination of this width.</summary>
        public static byte[] PackedResult(Stored s, int fw, bool unsignedDest)
        {
            int sign = unsignedDest ? 0xF : (s.Negative ? 0xD : 0xC);
            string digits = fw == 1 ? "" : s.Digits.ToString().PadLeft(fw - 1, '0');
            return Packed(digits, sign, fw);
        }

        /// <summary>
        /// Status of a decimal instruction: Z and S from the stored value (a negative zero left by
        /// an overflow is Z=1 S=0), BO on overflow, K on BO or IVO.
        /// </summary>
        public static uint Status(Stored s, bool unsignedDest)
        {
            uint st = 0;
            if (s.Zero) st |= StZ;
            else if (s.Negative && !unsignedDest) st |= StS;
            if (s.Overflow) st |= StBo | StK;
            return st;
        }

        /// <summary>ASCII bytes for an embedded sign ("overpunch").</summary>
        public static byte Overpunch(int digit, bool negative) =>
            negative ? (byte)(digit == 0 ? 0x7D : 0x49 + digit) : (byte)(digit == 0 ? 0x7B : 0x40 + digit);
    }
}
