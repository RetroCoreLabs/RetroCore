//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Numerics;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// IEEE 754 single and double precision arithmetic done in integers, with the four rounding
/// directions and the five exception flags.
/// </summary>
/// <remarks>
/// <para><b>Why integers</b></para>
/// A host float always rounds to nearest and reports no exceptions, and an FPU's rounding
/// direction, its flags and its underflow rule are the behaviour being emulated. Every
/// operation here builds the exact result (or the exact result truncated with a sticky bit),
/// then rounds it once in <see cref="RoundPack"/>.
/// <para><b>What the caller does</b></para>
/// NaN operands are not handled here, because what an FPU returns for them is its own choice
/// (the microSPARC differs from the V8 Appendix N recommendation). The caller classifies the
/// operands first and passes only numbers and infinities. An invalid operation such as 0/0
/// sets <see cref="FlagInvalid"/> and the out parameter <c>invalidResult</c>; the caller then
/// writes its own default NaN.
/// <para><b>Underflow</b></para>
/// Tininess is detected before rounding: the exact result is below the smallest normal
/// number (SPARC V8 manual, Appendix N.5 and N.6). With the underflow trap enabled, a tiny
/// result signals underflow even when it is exact; with it disabled, only when it is also
/// inexact (V8 section 4.4, FSR_underflow).
/// <para><b>Precision</b></para>
/// A format is named by its significand width in bits including the hidden bit: 24 for
/// single, 53 for double. Single values travel in the low 32 bits of a ulong.
/// </remarks>
internal static class Ieee754
{
    /// <summary>
    /// The invalid exception (nv), FSR cexc bit 4.
    /// </summary>
    public const int FlagInvalid = 0x10;

    /// <summary>
    /// The overflow exception (of), FSR cexc bit 3.
    /// </summary>
    public const int FlagOverflow = 0x08;

    /// <summary>
    /// The underflow exception (uf), FSR cexc bit 2.
    /// </summary>
    public const int FlagUnderflow = 0x04;

    /// <summary>
    /// Not an exception: comes with <see cref="FlagUnderflow"/> when the result, rounded with an
    /// exponent of any size, is no longer below the smallest normal number.
    /// </summary>
    /// <remarks>
    /// An FPU that looks for underflow after rounding (IEEE 754-1985, 7.4 allows both) raises none
    /// then. <see cref="SparcFpu"/> takes the bit out before the flags go into the FSR.
    /// </remarks>
    public const int FlagNormalAfterRounding = 0x20;

    /// <summary>
    /// The division-by-zero exception (dz), FSR cexc bit 1.
    /// </summary>
    public const int FlagDivideByZero = 0x02;

    /// <summary>
    /// The inexact exception (nx), FSR cexc bit 0.
    /// </summary>
    public const int FlagInexact = 0x01;

    /// <summary>
    /// The significand width of single precision, hidden bit included.
    /// </summary>
    public const int Single = 24;

    /// <summary>
    /// The significand width of double precision, hidden bit included.
    /// </summary>
    public const int Double = 53;

    /// <summary>
    /// Rounding direction 0, FSR.RD: to nearest, ties to even.
    /// </summary>
    public const int RoundNearest = 0;

    /// <summary>
    /// Rounding direction 1, FSR.RD: toward zero.
    /// </summary>
    public const int RoundToZero = 1;

    /// <summary>
    /// Rounding direction 2, FSR.RD: toward plus infinity.
    /// </summary>
    public const int RoundUp = 2;

    /// <summary>
    /// Rounding direction 3, FSR.RD: toward minus infinity.
    /// </summary>
    public const int RoundDown = 3;

    /// <summary>
    /// Splits an encoded value into its class, sign, exponent and normalised significand.
    /// </summary>
    /// <param name="bits">
    /// The encoded value; a single in the low 32 bits.
    /// </param>
    /// <param name="precision">
    /// <see cref="Single"/> or <see cref="Double"/>.
    /// </param>
    /// <param name="sign">
    /// 1 when the sign bit is set.
    /// </param>
    /// <param name="exp">
    /// For a finite non-zero value, the unbiased exponent of its leading 1 bit.
    /// </param>
    /// <param name="sig">
    /// For a finite non-zero value, the significand with its leading 1 at bit 63, so the
    /// value is sig / 2^63 * 2^exp. A subnormal comes out normalised the same way.
    /// </param>
    /// <returns>
    /// The class of the value.
    /// </returns>
    public static FloatClass Classify(ulong bits, int precision, out int sign, out int exp, out ulong sig)
    {
        int totalBits = precision == Single ? 32 : 64;
        int fracBits = precision - 1;
        int expBits = totalBits - 1 - fracBits;
        int expMask = (1 << expBits) - 1;
        int bias = expMask >> 1;

        sign = (int)(bits >> (totalBits - 1)) & 1;
        int biased = (int)(bits >> fracBits) & expMask;
        ulong frac = bits & ((1UL << fracBits) - 1);
        exp = 0;
        sig = 0;

        if (biased == expMask)
        {
            if (frac == 0)
            {
                return FloatClass.Infinity;
            }
            // The quiet bit is the most significant fraction bit (V8 Appendix N.4).
            return ((frac >> (fracBits - 1)) & 1) != 0 ? FloatClass.QuietNaN : FloatClass.SignalingNaN;
        }

        if (biased == 0)
        {
            if (frac == 0)
            {
                return FloatClass.Zero;
            }
            // Subnormal: exponent of the smallest normal, then normalise the leading 1 up.
            sig = frac << (64 - precision);
            int lz = BitOperations.LeadingZeroCount(sig);
            sig <<= lz;
            exp = 1 - bias - lz;
            return FloatClass.Finite;
        }

        sig = (frac | (1UL << fracBits)) << (64 - precision);
        exp = biased - bias;
        return FloatClass.Finite;
    }

    /// <summary>
    /// Rounds an exact non-zero value to the format and encodes it, raising overflow,
    /// underflow and inexact as the result requires.
    /// </summary>
    /// <param name="sign">
    /// 1 for a negative value.
    /// </param>
    /// <param name="exp">
    /// The unbiased exponent of the leading 1 bit of <paramref name="sig"/>.
    /// </param>
    /// <param name="sig">
    /// The significand with its leading 1 at bit 63. Bits below the exact result that were
    /// shifted away must already be ORed into bit 0 (a sticky bit).
    /// </param>
    /// <param name="precision">
    /// <see cref="Single"/> or <see cref="Double"/>.
    /// </param>
    /// <param name="rd">
    /// The rounding direction, FSR.RD.
    /// </param>
    /// <param name="underflowTrapEnabled">
    /// FSR.TEM.UFM: when set, a tiny result signals underflow even if it is exact.
    /// </param>
    /// <param name="flags">
    /// The exception flags; this ORs into them.
    /// </param>
    /// <returns>
    /// The encoded result.
    /// </returns>
    public static ulong RoundPack(int sign, int exp, ulong sig, int precision, int rd, bool underflowTrapEnabled, ref int flags)
    {
        int totalBits = precision == Single ? 32 : 64;
        int fracBits = precision - 1;
        int expBits = totalBits - 1 - fracBits;
        int bias = (1 << (expBits - 1)) - 1;
        int emin = 1 - bias;
        int emax = bias;
        ulong signBit = (ulong)sign << (totalBits - 1);

        // Tiny before rounding: the exact value lies in [2^exp, 2^(exp+1)) and exp is below
        // the exponent of the smallest normal number.
        bool tiny = exp < emin;
        ulong work = sig;
        if (tiny)
        {
            work = ShiftRightJam(sig, emin - exp);
        }

        int shift = 64 - precision;
        ulong mant = work >> shift;
        ulong rem = work & ((1UL << shift) - 1);
        ulong half = 1UL << (shift - 1);
        bool inexact = rem != 0;
        bool increment;
        switch (rd)
        {
            case RoundNearest:
                increment = rem > half || (rem == half && (mant & 1) != 0);
                break;
            case RoundToZero:
                increment = false;
                break;
            case RoundUp:
                increment = inexact && sign == 0;
                break;
            default:
                increment = inexact && sign != 0;
                break;
        }
        if (increment)
        {
            mant++;
        }
        if (inexact)
        {
            flags |= FlagInexact;
        }

        if (tiny)
        {
            if (inexact || underflowTrapEnabled)
            {
                flags |= FlagUnderflow;
                if (exp == emin - 1 && RoundsUpToNextExponent(sig, sign, shift, rd))
                {
                    flags |= FlagNormalAfterRounding;
                }
            }
            // mant is at most 2^fracBits here; that value is the smallest normal number,
            // whose exponent field (1) is exactly where bit fracBits lands.
            return signBit | mant;
        }

        if (mant == (1UL << precision))
        {
            mant >>= 1;
            exp++;
        }

        if (exp > emax)
        {
            flags |= FlagOverflow | FlagInexact;
            return OverflowResult(sign, precision, rd);
        }

        return signBit | ((ulong)(exp + bias) << fracBits) | (mant & ((1UL << fracBits) - 1));
    }

    // Whether a significand (bit 63 set) rounds up to the next power of two at full precision.
    private static bool RoundsUpToNextExponent(ulong sig, int sign, int shift, int rd)
    {
        ulong dropped = (1UL << shift) - 1;
        if ((sig | dropped) != ulong.MaxValue)
        {
            return false;
        }
        ulong rem = sig & dropped;
        return rd switch
        {
            RoundNearest => rem >= 1UL << (shift - 1), // the last kept bit is 1, so a tie goes up
            RoundToZero => false,
            RoundUp => rem != 0 && sign == 0,
            _ => rem != 0 && sign != 0,
        };
    }

    /// <summary>
    /// Adds two numbers or infinities, or subtracts when <paramref name="negateB"/> is set.
    /// </summary>
    /// <param name="a">
    /// The first operand (rs1), not a NaN.
    /// </param>
    /// <param name="b">
    /// The second operand (rs2), not a NaN.
    /// </param>
    /// <param name="negateB">
    /// True for a subtraction.
    /// </param>
    /// <param name="precision">
    /// <see cref="Single"/> or <see cref="Double"/>.
    /// </param>
    /// <param name="rd">
    /// The rounding direction, FSR.RD.
    /// </param>
    /// <param name="underflowTrapEnabled">
    /// FSR.TEM.UFM.
    /// </param>
    /// <param name="flags">
    /// The exception flags; this ORs into them.
    /// </param>
    /// <param name="invalidResult">
    /// Set for infinity minus infinity; the result is then the caller's default NaN.
    /// </param>
    /// <returns>
    /// The encoded sum, unless <paramref name="invalidResult"/> is set.
    /// </returns>
    public static ulong Add(ulong a, ulong b, bool negateB, int precision, int rd, bool underflowTrapEnabled, ref int flags, out bool invalidResult)
    {
        invalidResult = false;
        FloatClass ca = Classify(a, precision, out int sa, out int ea, out ulong ma);
        FloatClass cb = Classify(b, precision, out int sb, out int eb, out ulong mb);
        if (negateB)
        {
            sb ^= 1;
            b ^= SignMask(precision);
        }

        if (ca == FloatClass.Infinity || cb == FloatClass.Infinity)
        {
            if (ca == FloatClass.Infinity && cb == FloatClass.Infinity && sa != sb)
            {
                flags |= FlagInvalid;
                invalidResult = true;
                return 0;
            }
            return ca == FloatClass.Infinity ? a : b;
        }

        if (ca == FloatClass.Zero && cb == FloatClass.Zero)
        {
            // Zeros of the same sign keep it; opposite signs give +0, or -0 rounding down
            // (IEEE 754-1985 section 6.3).
            int zs = sa == sb ? sa : (rd == RoundDown ? 1 : 0);
            return (ulong)zs << ((precision == Single ? 32 : 64) - 1);
        }
        // A number plus zero is the number, exactly; it still goes through RoundPack, because
        // a subnormal result is tiny and signals underflow when the underflow trap is enabled.
        if (ca == FloatClass.Zero)
        {
            return RoundPack(sb, eb, mb, precision, rd, underflowTrapEnabled, ref flags);
        }
        if (cb == FloatClass.Zero)
        {
            return RoundPack(sa, ea, ma, precision, rd, underflowTrapEnabled, ref flags);
        }

        // Put the larger magnitude first.
        if (eb > ea || (eb == ea && mb > ma))
        {
            (sa, sb) = (sb, sa);
            (ea, eb) = (eb, ea);
            (ma, mb) = (mb, ma);
        }

        // Two bits of headroom; the significands of both formats leave at least 11 zero bits
        // at the bottom, so this loses nothing.
        ulong x = ma >> 2;
        ulong y = ShiftRightJam(mb >> 2, ea - eb);
        ulong r;
        int resultSign = sa;
        if (sa == sb)
        {
            r = x + y;
        }
        else
        {
            r = x - y;
            if (r == 0)
            {
                // Exact cancellation: +0, or -0 rounding down (IEEE 754-1985 section 6.3).
                return (ulong)(rd == RoundDown ? 1 : 0) << ((precision == Single ? 32 : 64) - 1);
            }
        }

        // x had its leading 1 at bit 61 for exponent ea. Normalise the sum back to bit 63.
        // When y was shifted by two or more the sum keeps its leading bit within three places
        // of bit 61, so the sticky bit stays far below the round bit; when it was shifted by
        // less, nothing was lost and the left shift is exact.
        int lz = BitOperations.LeadingZeroCount(r);
        return RoundPack(resultSign, ea + 2 - lz, r << lz, precision, rd, underflowTrapEnabled, ref flags);
    }

    /// <summary>
    /// Multiplies two numbers or infinities.
    /// </summary>
    /// <param name="a">
    /// The first operand (rs1), not a NaN.
    /// </param>
    /// <param name="b">
    /// The second operand (rs2), not a NaN.
    /// </param>
    /// <param name="precision">
    /// <see cref="Single"/> or <see cref="Double"/>.
    /// </param>
    /// <param name="rd">
    /// The rounding direction, FSR.RD.
    /// </param>
    /// <param name="underflowTrapEnabled">
    /// FSR.TEM.UFM.
    /// </param>
    /// <param name="flags">
    /// The exception flags; this ORs into them.
    /// </param>
    /// <param name="invalidResult">
    /// Set for zero times infinity.
    /// </param>
    /// <returns>
    /// The encoded product, unless <paramref name="invalidResult"/> is set.
    /// </returns>
    public static ulong Multiply(ulong a, ulong b, int precision, int rd, bool underflowTrapEnabled, ref int flags, out bool invalidResult)
    {
        invalidResult = false;
        FloatClass ca = Classify(a, precision, out int sa, out int ea, out ulong ma);
        FloatClass cb = Classify(b, precision, out int sb, out int eb, out ulong mb);
        int sign = sa ^ sb;
        int totalBits = precision == Single ? 32 : 64;

        if (ca == FloatClass.Infinity || cb == FloatClass.Infinity)
        {
            if (ca == FloatClass.Zero || cb == FloatClass.Zero)
            {
                flags |= FlagInvalid;
                invalidResult = true;
                return 0;
            }
            return InfinityBits(sign, precision);
        }
        if (ca == FloatClass.Zero || cb == FloatClass.Zero)
        {
            return (ulong)sign << (totalBits - 1);
        }

        // The 128-bit product of two significands with their leading 1 at bit 63 has its
        // leading 1 at bit 127 or 126.
        ulong hi = Math.BigMul(ma, mb, out ulong lo);
        if ((hi >> 63) != 0)
        {
            ulong s = hi | (lo != 0 ? 1UL : 0UL);
            return RoundPack(sign, ea + eb + 1, s, precision, rd, underflowTrapEnabled, ref flags);
        }
        ulong n = (hi << 1) | (lo >> 63) | ((lo << 1) != 0 ? 1UL : 0UL);
        return RoundPack(sign, ea + eb, n, precision, rd, underflowTrapEnabled, ref flags);
    }

    /// <summary>
    /// Divides two numbers or infinities.
    /// </summary>
    /// <param name="a">
    /// The dividend (rs1), not a NaN.
    /// </param>
    /// <param name="b">
    /// The divisor (rs2), not a NaN.
    /// </param>
    /// <param name="precision">
    /// <see cref="Single"/> or <see cref="Double"/>.
    /// </param>
    /// <param name="rd">
    /// The rounding direction, FSR.RD.
    /// </param>
    /// <param name="underflowTrapEnabled">
    /// FSR.TEM.UFM.
    /// </param>
    /// <param name="flags">
    /// The exception flags; this ORs into them.
    /// </param>
    /// <param name="invalidResult">
    /// Set for 0/0 and infinity/infinity.
    /// </param>
    /// <returns>
    /// The encoded quotient, unless <paramref name="invalidResult"/> is set.
    /// </returns>
    public static ulong Divide(ulong a, ulong b, int precision, int rd, bool underflowTrapEnabled, ref int flags, out bool invalidResult)
    {
        invalidResult = false;
        FloatClass ca = Classify(a, precision, out int sa, out int ea, out ulong ma);
        FloatClass cb = Classify(b, precision, out int sb, out int eb, out ulong mb);
        int sign = sa ^ sb;
        int totalBits = precision == Single ? 32 : 64;

        if ((ca == FloatClass.Infinity && cb == FloatClass.Infinity) || (ca == FloatClass.Zero && cb == FloatClass.Zero))
        {
            flags |= FlagInvalid;
            invalidResult = true;
            return 0;
        }
        if (ca == FloatClass.Infinity)
        {
            return InfinityBits(sign, precision);
        }
        if (cb == FloatClass.Infinity || ca == FloatClass.Zero)
        {
            return (ulong)sign << (totalBits - 1);
        }
        if (cb == FloatClass.Zero)
        {
            // X / 0 with X a normal or subnormal number (V8 4.4, FSR_division-by-zero).
            flags |= FlagDivideByZero;
            return InfinityBits(sign, precision);
        }

        // (ma * 2^64) / mb lies in (2^63, 2^65): 64 or 65 quotient bits, plenty for a double,
        // and a non-zero remainder becomes the sticky bit.
        UInt128 num = (UInt128)ma << 64;
        UInt128 q = num / mb;
        bool sticky = (num % mb) != 0;
        if ((q >> 64) != 0)
        {
            ulong s = (ulong)(q >> 1) | (ulong)(q & 1) | (sticky ? 1UL : 0UL);
            return RoundPack(sign, ea - eb, s, precision, rd, underflowTrapEnabled, ref flags);
        }
        ulong t = (ulong)q | (sticky ? 1UL : 0UL);
        return RoundPack(sign, ea - eb - 1, t, precision, rd, underflowTrapEnabled, ref flags);
    }

    /// <summary>
    /// Takes the square root of a number or infinity.
    /// </summary>
    /// <param name="b">
    /// The operand (rs2), not a NaN.
    /// </param>
    /// <param name="precision">
    /// <see cref="Single"/> or <see cref="Double"/>.
    /// </param>
    /// <param name="rd">
    /// The rounding direction, FSR.RD.
    /// </param>
    /// <param name="flags">
    /// The exception flags; this ORs into them.
    /// </param>
    /// <param name="invalidResult">
    /// Set for a negative non-zero operand, minus infinity included.
    /// </param>
    /// <returns>
    /// The encoded root, unless <paramref name="invalidResult"/> is set.
    /// </returns>
    /// <remarks>
    /// A square root never overflows or underflows; the root of -0 is -0.
    /// </remarks>
    public static ulong SquareRoot(ulong b, int precision, int rd, ref int flags, out bool invalidResult)
    {
        invalidResult = false;
        FloatClass cb = Classify(b, precision, out int sb, out int eb, out ulong mb);
        if (cb == FloatClass.Zero)
        {
            return b;
        }
        if (sb != 0)
        {
            flags |= FlagInvalid;
            invalidResult = true;
            return 0;
        }
        if (cb == FloatClass.Infinity)
        {
            return b;
        }

        // Make the exponent even, so the root of the scaled significand has its leading 1 at
        // bit 63: value = N * 2^(eb - 126) for even eb, N * 2^(eb - 127) for odd eb.
        UInt128 n = (eb & 1) == 0 ? (UInt128)mb << 63 : (UInt128)mb << 64;
        ulong root = SquareRoot128(n, out bool exact);
        ulong s = root | (exact ? 0UL : 1UL);
        return RoundPack(0, eb >> 1, s, precision, rd, false, ref flags);
    }

    /// <summary>
    /// Converts a 32-bit signed integer to the format.
    /// </summary>
    /// <param name="value">
    /// The integer.
    /// </param>
    /// <param name="precision">
    /// <see cref="Single"/> or <see cref="Double"/>.
    /// </param>
    /// <param name="rd">
    /// The rounding direction, FSR.RD.
    /// </param>
    /// <param name="flags">
    /// The exception flags; this ORs into them (inexact, single precision only).
    /// </param>
    /// <returns>
    /// The encoded value.
    /// </returns>
    public static ulong FromInt32(int value, int precision, int rd, ref int flags)
    {
        if (value == 0)
        {
            return 0;
        }
        int sign = value < 0 ? 1 : 0;
        ulong magnitude = sign != 0 ? (ulong)(-(long)value) : (ulong)value;
        int lz = BitOperations.LeadingZeroCount(magnitude);
        return RoundPack(sign, 63 - lz, magnitude << lz, precision, rd, false, ref flags);
    }

    /// <summary>
    /// Converts a number or infinity to a 32-bit signed integer, rounding toward zero.
    /// </summary>
    /// <param name="b">
    /// The operand (rs2), not a NaN.
    /// </param>
    /// <param name="precision">
    /// <see cref="Single"/> or <see cref="Double"/>.
    /// </param>
    /// <param name="flags">
    /// The exception flags; this ORs into them.
    /// </param>
    /// <returns>
    /// The integer as a 32-bit word.
    /// </returns>
    /// <remarks>
    /// FsTOi and FdTOi always round toward zero, whatever FSR.RD says (V8 Appendix B). An
    /// infinity or a value outside the integer range is invalid, and the untrapped result is
    /// 2147483647 for a positive sign and -2147483648 for a negative one (V8 Appendix N.7).
    /// </remarks>
    public static uint ToInt32(ulong b, int precision, ref int flags)
    {
        FloatClass cb = Classify(b, precision, out int sb, out int eb, out ulong mb);
        if (cb == FloatClass.Zero)
        {
            return 0;
        }
        if (cb == FloatClass.Infinity)
        {
            flags |= FlagInvalid;
            return sb != 0 ? 0x8000_0000u : 0x7FFF_FFFFu;
        }
        if (eb < 0)
        {
            flags |= FlagInexact;
            return 0;
        }
        if (eb >= 31)
        {
            if (sb != 0 && eb == 31 && mb == (1UL << 63))
            {
                return 0x8000_0000u;
            }
            flags |= FlagInvalid;
            return sb != 0 ? 0x8000_0000u : 0x7FFF_FFFFu;
        }
        ulong whole = mb >> (63 - eb);
        if ((mb << (eb + 1)) != 0)
        {
            flags |= FlagInexact;
        }
        int result = sb != 0 ? -(int)whole : (int)whole;
        return (uint)result;
    }

    /// <summary>
    /// Converts a number or infinity from one format to the other.
    /// </summary>
    /// <param name="b">
    /// The operand (rs2), not a NaN.
    /// </param>
    /// <param name="from">
    /// The precision of the operand.
    /// </param>
    /// <param name="to">
    /// The precision of the result.
    /// </param>
    /// <param name="rd">
    /// The rounding direction, FSR.RD.
    /// </param>
    /// <param name="underflowTrapEnabled">
    /// FSR.TEM.UFM.
    /// </param>
    /// <param name="flags">
    /// The exception flags; this ORs into them.
    /// </param>
    /// <returns>
    /// The encoded result. Single to double is always exact.
    /// </returns>
    public static ulong Convert(ulong b, int from, int to, int rd, bool underflowTrapEnabled, ref int flags)
    {
        FloatClass cb = Classify(b, from, out int sb, out int eb, out ulong mb);
        int toBits = to == Single ? 32 : 64;
        if (cb == FloatClass.Zero)
        {
            return (ulong)sb << (toBits - 1);
        }
        if (cb == FloatClass.Infinity)
        {
            return InfinityBits(sb, to);
        }
        return RoundPack(sb, eb, mb, to, rd, underflowTrapEnabled, ref flags);
    }

    /// <summary>
    /// Compares two numbers or infinities.
    /// </summary>
    /// <param name="a">
    /// The first operand (rs1), not a NaN.
    /// </param>
    /// <param name="b">
    /// The second operand (rs2), not a NaN.
    /// </param>
    /// <param name="precision">
    /// <see cref="Single"/> or <see cref="Double"/>.
    /// </param>
    /// <returns>
    /// The fcc value: 0 equal, 1 a less than b, 2 a greater than b (V8 Table 4-5).
    /// </returns>
    public static int Compare(ulong a, ulong b, int precision)
    {
        int totalBits = precision == Single ? 32 : 64;
        ulong signMask = 1UL << (totalBits - 1);
        ulong magA = a & (signMask - 1);
        ulong magB = b & (signMask - 1);
        if (magA == 0 && magB == 0)
        {
            return 0; // +0 equals -0
        }
        bool negA = (a & signMask) != 0;
        bool negB = (b & signMask) != 0;
        if (negA != negB)
        {
            return negA ? 1 : 2;
        }
        if (magA == magB)
        {
            return 0;
        }
        // Same sign: the encodings order like the magnitudes, reversed for negatives.
        bool aSmallerMagnitude = magA < magB;
        return aSmallerMagnitude != negA ? 1 : 2;
    }

    /// <summary>
    /// The sign bit of the format.
    /// </summary>
    /// <param name="precision">
    /// <see cref="Single"/> or <see cref="Double"/>.
    /// </param>
    /// <returns>
    /// The mask of the sign bit.
    /// </returns>
    public static ulong SignMask(int precision)
    {
        return precision == Single ? 0x8000_0000UL : 0x8000_0000_0000_0000UL;
    }

    private static ulong InfinityBits(int sign, int precision)
    {
        return precision == Single
            ? ((ulong)sign << 31) | 0x7F80_0000UL
            : ((ulong)sign << 63) | 0x7FF0_0000_0000_0000UL;
    }

    // The overflowed result for each rounding direction (IEEE 754-1985 section 7.3): to
    // nearest gives infinity; toward zero the largest finite number; toward an infinity, that
    // infinity on its own side and the largest finite number on the other.
    private static ulong OverflowResult(int sign, int precision, int rd)
    {
        bool infinity = rd == RoundNearest
                        || (rd == RoundUp && sign == 0)
                        || (rd == RoundDown && sign != 0);
        if (infinity)
        {
            return InfinityBits(sign, precision);
        }
        return precision == Single
            ? ((ulong)sign << 31) | 0x7F7F_FFFFUL
            : ((ulong)sign << 63) | 0x7FEF_FFFF_FFFF_FFFFUL;
    }

    // Shifts right by count, ORing every bit shifted out into bit 0.
    private static ulong ShiftRightJam(ulong value, int count)
    {
        if (count <= 0)
        {
            return value;
        }
        if (count >= 64)
        {
            return value != 0 ? 1UL : 0UL;
        }
        ulong lost = value & ((1UL << count) - 1);
        return (value >> count) | (lost != 0 ? 1UL : 0UL);
    }

    // The integer square root of a 128-bit value, one result bit per step from the top.
    private static ulong SquareRoot128(UInt128 n, out bool exact)
    {
        UInt128 rem = 0;
        UInt128 root = 0;
        for (int i = 0; i < 64; i++)
        {
            rem = (rem << 2) | (n >> 126);
            n <<= 2;
            root <<= 1;
            UInt128 trial = (root << 1) | 1;
            if (rem >= trial)
            {
                rem -= trial;
                root |= 1;
            }
        }
        exact = rem == 0;
        return (ulong)root;
    }
}

/// <summary>
/// The class of an encoded floating-point value.
/// </summary>
internal enum FloatClass
{
    /// <summary>
    /// Plus or minus zero.
    /// </summary>
    Zero,

    /// <summary>
    /// A normal or subnormal number.
    /// </summary>
    Finite,

    /// <summary>
    /// Plus or minus infinity.
    /// </summary>
    Infinity,

    /// <summary>
    /// A quiet NaN: the most significant fraction bit is 1.
    /// </summary>
    QuietNaN,

    /// <summary>
    /// A signaling NaN: the most significant fraction bit is 0.
    /// </summary>
    SignalingNaN,
}
