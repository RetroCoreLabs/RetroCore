//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.S370
{
    /// <summary>A binary floating-point (BFP) format (SA22-7832-13 figure 19-5).</summary>
    public enum S370BfpFormat : byte
    {
        /// <summary>Short: 32 bits, 8-bit exponent, 23-bit fraction, precision 24.</summary>
        Short = 0,

        /// <summary>Long: 64 bits, 11-bit exponent, 52-bit fraction, precision 53.</summary>
        Long = 1,

        /// <summary>Extended: 128 bits, 15-bit exponent, 112-bit fraction, precision 113.</summary>
        Extended = 2,
    }

    /// <summary>
    /// The BFP rounding methods (SA22-7832-13 "Rounding Methods", page 9-14). The two DFP-only
    /// methods (ties toward 0, away from 0) are not reachable from any BFP field.
    /// </summary>
    public enum S370BfpRounding : byte
    {
        /// <summary>Round to nearest with ties to even.</summary>
        NearestEven = 0,

        /// <summary>Round toward 0.</summary>
        TowardZero = 1,

        /// <summary>Round toward plus infinity.</summary>
        TowardPlus = 2,

        /// <summary>Round toward minus infinity.</summary>
        TowardMinus = 3,

        /// <summary>Round to nearest with ties away from 0.</summary>
        NearestAway = 4,

        /// <summary>Round to prepare for shorter precision: the candidate with the odd last bit.</summary>
        PrepareShorter = 5,
    }

    /// <summary>The six classes of BFP data (SA22-7832-13 figure 19-7).</summary>
    public enum S370BfpClass : byte
    {
        /// <summary>Zero.</summary>
        Zero = 0,

        /// <summary>Normal number.</summary>
        Normal = 1,

        /// <summary>Subnormal number.</summary>
        Subnormal = 2,

        /// <summary>Infinity.</summary>
        Infinity = 3,

        /// <summary>Quiet NaN (leftmost fraction bit one).</summary>
        QuietNaN = 4,

        /// <summary>Signaling NaN (leftmost fraction bit zero, fraction not zero).</summary>
        SignalingNaN = 5,
    }

    /// <summary>
    /// A BFP operand taken apart. A finite value is <see cref="Significand"/> times two to the
    /// power <see cref="Exponent"/> (the significand is an integer that includes the unit bit).
    /// For a NaN, <see cref="Significand"/> holds the fraction left-aligned in a 112-bit field,
    /// so that a NaN moves between formats by dropping or appending bits on the right.
    /// </summary>
    public struct S370BfpValue
    {
        /// <summary>True for a minus sign.</summary>
        public bool Negative;

        /// <summary>The data class.</summary>
        public S370BfpClass Class;

        /// <summary>Exponent of the significand's rightmost bit (finite numbers only).</summary>
        public int Exponent;

        /// <summary>Integer significand (finite) or 112-bit left-aligned NaN fraction.</summary>
        public UInt128 Significand;
    }

    /// <summary>
    /// What a BFP operation found, as the handler must report it (SA22-7832-13 "IEEE
    /// Exceptions", pages 9-18 to 9-22, and figure 19-9 part 2).
    /// </summary>
    public struct S370BfpStatus
    {
        /// <summary>IEEE flags to set (non-trap actions), in the DXC/flag-byte layout: i 80, z 40, o 20, u 10, x 08.</summary>
        public byte Flags;

        /// <summary>The data-exception code of a trap action; zero when no trap.</summary>
        public byte Dxc;

        /// <summary>True when the trap suppresses the operation (invalid operation, division by zero): nothing is stored.</summary>
        public bool Suppress;

        /// <summary>
        /// True when an overflow or underflow trap of LOAD ROUNDED produced the scaled result in
        /// the SOURCE format (page 19-36); the handler stores it in that format.
        /// </summary>
        public bool ScaledInSourceFormat;
    }

    /// <summary>
    /// IEEE binary floating-point arithmetic as SA22-7832-13 chapter 19 and the IEEE sections of
    /// chapter 9 define it, for the short, long and extended formats. Everything is integer work
    /// on <see cref="UInt128"/> significands: no host <c>float</c> or <c>double</c> is used for a
    /// machine value (a host double has 53 bits and no extended format at all).
    /// </summary>
    /// <remarks>
    /// <para><b>Method.</b> Each operation first handles the special classes exactly as the
    /// instruction's result figure says (NaN order: SNaN of the first operand, SNaN of the second,
    /// QNaN of the first, QNaN of the second; then infinities and zeros), and otherwise forms the
    /// precise intermediate value as an integer significand, an exponent and a "sticky" bit that
    /// says nonzero bits were dropped below the significand. Deliver then runs the
    /// rounding and range action R(v) of figure 19-9: the precision-rounded value g (unbounded
    /// exponent), overflow when g exceeds Nmax, tininess when the precise value is below Nmin
    /// (detected before rounding, page 9-23), the denormalized value d, the trap actions with the
    /// scaled results (scale exponent 192, 1536, 24576; for LOAD ROUNDED 512 or 8192), and the
    /// IEEE-inexact-exception control XxC.</para>
    /// <para><b>Masks</b> are read from the FPC value the caller passes (byte 0); flags and trap
    /// codes come back in <see cref="S370BfpStatus"/>; the handler writes them.</para>
    /// <para><b>Choice this core makes:</b> the floating-point extension facility counts as
    /// installed (the rows CELFBR, CLFEBR and the rest exist), so rounding method 7 of the FPC
    /// (prepare for shorter precision) and the M3/M4 modifier fields are honoured.</para>
    /// </remarks>
    public static class S370BinaryFloat
    {
        /// <summary>IEEE invalid operation, in the flag/DXC layout.</summary>
        public const byte FlagInvalid = 0x80;

        /// <summary>IEEE division by zero.</summary>
        public const byte FlagDivideByZero = 0x40;

        /// <summary>IEEE overflow.</summary>
        public const byte FlagOverflow = 0x20;

        /// <summary>IEEE underflow.</summary>
        public const byte FlagUnderflow = 0x10;

        /// <summary>IEEE inexact.</summary>
        public const byte FlagInexact = 0x08;

        /// <summary>DXC bit y: the inexact result was incremented in magnitude.</summary>
        public const byte DxcIncremented = 0x04;

        /// <summary>
        /// FPC bits that must be zero in a value loaded by LFPC, SFPC, LFAS or SFASR: byte 0 bits
        /// 6-7, byte 1 bits 6-7, byte 3 bits 0-4 (bit 0 and bit 4 unassigned; bits 1-3 are the DFP
        /// rounding mode, and the DFP facility is not installed in this configuration).
        /// </summary>
        public const uint FpcReservedBits = 0x030300F8u;

        // ------------------------------------------------------------------ formats

        /// <summary>Fraction bits of a format: 23, 52, 112.</summary>
        /// <param name="f">The format.</param>
        /// <returns>The count.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int FractionBits(S370BfpFormat f) => f == S370BfpFormat.Short ? 23 : f == S370BfpFormat.Long ? 52 : 112;

        /// <summary>Precision p of a format: 24, 53, 113.</summary>
        /// <param name="f">The format.</param>
        /// <returns>The precision.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Precision(S370BfpFormat f) => FractionBits(f) + 1;

        /// <summary>Exponent bias, which is also Emax: 127, 1023, 16383.</summary>
        /// <param name="f">The format.</param>
        /// <returns>The bias.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Bias(S370BfpFormat f) => f == S370BfpFormat.Short ? 127 : f == S370BfpFormat.Long ? 1023 : 16383;

        /// <summary>Total width in bits: 32, 64, 128.</summary>
        /// <param name="f">The format.</param>
        /// <returns>The width.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Width(S370BfpFormat f) => f == S370BfpFormat.Short ? 32 : f == S370BfpFormat.Long ? 64 : 128;

        /// <summary>
        /// Unsigned scaling exponent for the overflow and underflow trap results of every BFP
        /// operation except LOAD ROUNDED: 192, 1536, 24576 (page 9-13).
        /// </summary>
        /// <param name="f">The target format.</param>
        /// <returns>The scaling exponent.</returns>
        public static int ScaleExponent(S370BfpFormat f) => f == S370BfpFormat.Short ? 192 : f == S370BfpFormat.Long ? 1536 : 24576;

        /// <summary>Minimum LUV exponent Emin = 1 - bias.</summary>
        /// <param name="f">The format.</param>
        /// <returns>Emin.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Emin(S370BfpFormat f) => 1 - Bias(f);

        /// <summary>The default NaN: plus sign, leftmost fraction bit one, the rest zero.</summary>
        /// <param name="f">The format.</param>
        /// <returns>Its raw bits.</returns>
        public static UInt128 DefaultNaN(S370BfpFormat f)
        {
            int fb = FractionBits(f);
            return (ExponentMask(f) << fb) | (UInt128.One << (fb - 1));
        }

        /// <summary>The raw bits of the sign of a format.</summary>
        /// <param name="f">The format.</param>
        /// <returns>The sign bit.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static UInt128 SignBit(S370BfpFormat f) => UInt128.One << (Width(f) - 1);

        /// <summary>The all-ones biased exponent of a format.</summary>
        /// <param name="f">The format.</param>
        /// <returns>The mask, right-aligned.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static UInt128 ExponentMask(S370BfpFormat f) => (UInt128)(uint)(f == S370BfpFormat.Short ? 0xFF : f == S370BfpFormat.Long ? 0x7FF : 0x7FFF);

        // ------------------------------------------------------------------ unpack / pack

        /// <summary>Take raw BFP bits apart.</summary>
        /// <param name="raw">The operand, right-aligned in its width.</param>
        /// <param name="f">Its format.</param>
        /// <returns>The parts.</returns>
        public static S370BfpValue Unpack(UInt128 raw, S370BfpFormat f)
        {
            int fb = FractionBits(f);
            S370BfpValue v = default;
            v.Negative = ((raw >> (Width(f) - 1)) & UInt128.One) != 0;
            UInt128 fraction = raw & ((UInt128.One << fb) - 1);
            int biased = (int)(uint)((raw >> fb) & ExponentMask(f));
            if (biased == (int)(uint)ExponentMask(f))
            {
                if (fraction == 0)
                {
                    v.Class = S370BfpClass.Infinity;
                    return v;
                }

                v.Class = ((fraction >> (fb - 1)) & UInt128.One) != 0 ? S370BfpClass.QuietNaN : S370BfpClass.SignalingNaN;
                v.Significand = fraction << (112 - fb);
                return v;
            }

            if (biased == 0)
            {
                if (fraction == 0)
                {
                    v.Class = S370BfpClass.Zero;
                    return v;
                }

                // A subnormal number: the biased exponent counts as one (figure 19-7).
                v.Class = S370BfpClass.Subnormal;
                v.Significand = fraction;
                v.Exponent = Emin(f) - fb;
                return v;
            }

            v.Class = S370BfpClass.Normal;
            v.Significand = fraction | (UInt128.One << fb);
            v.Exponent = biased - Bias(f) - fb;
            return v;
        }

        /// <summary>The class of raw BFP bits.</summary>
        /// <param name="raw">The operand.</param>
        /// <param name="f">Its format.</param>
        /// <returns>The class.</returns>
        public static S370BfpClass ClassOf(UInt128 raw, S370BfpFormat f) => Unpack(raw, f).Class;

        /// <summary>
        /// Pack an exactly representable finite value: <paramref name="sig"/> times two to the
        /// <paramref name="exp"/>, normalized here. The caller guarantees it fits the format
        /// (used for results the manual calls exact, and for scaled trap results).
        /// </summary>
        /// <param name="negative">The sign.</param>
        /// <param name="sig">Integer significand; zero gives a signed zero.</param>
        /// <param name="exp">Exponent of its rightmost bit.</param>
        /// <param name="f">The format.</param>
        /// <returns>The raw bits.</returns>
        public static UInt128 PackExact(bool negative, UInt128 sig, int exp, S370BfpFormat f)
        {
            UInt128 sign = negative ? SignBit(f) : UInt128.Zero;
            if (sig == 0) return sign;
            int fb = FractionBits(f);
            int p = fb + 1;
            int len = BitLength(sig);

            // Drop trailing zero bits beyond the precision (exact by contract).
            if (len > p)
            {
                int s = len - p;
                sig >>= s;
                exp += s;
                len = p;
            }

            // Normal: unit bit at position fb; exponent of the rightmost bit is E - fb.
            int e = exp + len - 1;
            if (e >= Emin(f))
            {
                sig <<= p - len;
                int biased = e + Bias(f);
                return sign | ((UInt128)(uint)biased << fb) | (sig & ((UInt128.One << fb) - 1));
            }

            // Subnormal: the rightmost bit has the exponent Emin - fb.
            int shift = exp - (Emin(f) - fb);
            return sign | (sig << shift);
        }

        /// <summary>Make an SNaN quiet: set the leftmost fraction bit.</summary>
        /// <param name="raw">The NaN.</param>
        /// <param name="f">Its format.</param>
        /// <returns>The QNaN.</returns>
        public static UInt128 Quiet(UInt128 raw, S370BfpFormat f) => raw | (UInt128.One << (FractionBits(f) - 1));

        /// <summary>A NaN moved to another format: payload bits dropped or appended on the right.</summary>
        /// <param name="v">The NaN, unpacked.</param>
        /// <param name="f">The target format.</param>
        /// <returns>The raw bits (quiet when the source was quiet).</returns>
        private static UInt128 PackNaN(in S370BfpValue v, S370BfpFormat f)
        {
            int fb = FractionBits(f);
            UInt128 fraction = v.Significand >> (112 - fb);
            UInt128 sign = v.Negative ? SignBit(f) : UInt128.Zero;
            return sign | (ExponentMask(f) << fb) | fraction;
        }

        /// <summary>The infinity of a sign.</summary>
        /// <param name="negative">The sign.</param>
        /// <param name="f">The format.</param>
        /// <returns>Raw bits.</returns>
        public static UInt128 Infinity(bool negative, S370BfpFormat f) => (negative ? SignBit(f) : UInt128.Zero) | (ExponentMask(f) << FractionBits(f));

        /// <summary>The largest finite number Nmax of a sign.</summary>
        /// <param name="negative">The sign.</param>
        /// <param name="f">The format.</param>
        /// <returns>Raw bits.</returns>
        public static UInt128 MaxFinite(bool negative, S370BfpFormat f) => Infinity(negative, f) - 1;

        /// <summary>Condition code of an arithmetic result: 0 zero, 1 less, 2 greater, 3 NaN (figure 9-16).</summary>
        /// <param name="raw">The result.</param>
        /// <param name="f">Its format.</param>
        /// <returns>The code.</returns>
        public static int ResultCode(UInt128 raw, S370BfpFormat f)
        {
            S370BfpClass c = ClassOf(raw, f);
            if (c == S370BfpClass.QuietNaN || c == S370BfpClass.SignalingNaN) return 3;
            if (c == S370BfpClass.Zero) return 0;
            return ((raw >> (Width(f) - 1)) & UInt128.One) != 0 ? 1 : 2;
        }

        // ------------------------------------------------------------------ rounding methods

        /// <summary>The rounding method selected by the FPC BFP rounding mode (figure 9-8).</summary>
        /// <param name="fpc">The FPC register; bits 29-31 (here the low three bits) hold the mode.</param>
        /// <returns>The method. Modes 4-6 never reach here: loading them is a specification exception.</returns>
        public static S370BfpRounding FpcRounding(uint fpc)
        {
            switch (fpc & 7)
            {
                case 1: return S370BfpRounding.TowardZero;
                case 2: return S370BfpRounding.TowardPlus;
                case 3: return S370BfpRounding.TowardMinus;
                case 7: return S370BfpRounding.PrepareShorter;
                default: return S370BfpRounding.NearestEven;
            }
        }

        /// <summary>
        /// The rounding method of an M3/M4 modifier (page 19-19): 0 the FPC mode, 1 nearest with
        /// ties away from 0, 3 prepare for shorter precision, 4 nearest with ties to even, 5 toward
        /// 0, 6 toward plus, 7 toward minus. 2 and 8-15 are invalid.
        /// </summary>
        /// <param name="m">The modifier.</param>
        /// <param name="fpc">The FPC register, for modifier 0.</param>
        /// <param name="mode">The method.</param>
        /// <returns>False for an invalid modifier (a specification exception).</returns>
        public static bool ModifierRounding(int m, uint fpc, out S370BfpRounding mode)
        {
            switch (m)
            {
                case 0: mode = FpcRounding(fpc); return true;
                case 1: mode = S370BfpRounding.NearestAway; return true;
                case 3: mode = S370BfpRounding.PrepareShorter; return true;
                case 4: mode = S370BfpRounding.NearestEven; return true;
                case 5: mode = S370BfpRounding.TowardZero; return true;
                case 6: mode = S370BfpRounding.TowardPlus; return true;
                case 7: mode = S370BfpRounding.TowardMinus; return true;
                default: mode = S370BfpRounding.NearestEven; return false;
            }
        }

        /// <summary>
        /// True when <paramref name="value"/> may be loaded into the FPC register: no unsupported
        /// bit set and a valid BFP rounding mode (0-3 or 7). LFPC, SFPC, LFAS, SFASR, pages 9-31 to 9-48.
        /// </summary>
        /// <param name="value">The candidate FPC contents.</param>
        /// <returns>True when valid.</returns>
        public static bool FpcValid(uint value)
        {
            if ((value & FpcReservedBits) != 0) return false;
            uint brm = value & 7;
            return brm <= 3 || brm == 7;
        }

        /// <summary>
        /// Round <paramref name="sig"/> right by <paramref name="shift"/> bits with the method.
        /// </summary>
        /// <param name="sig">The significand.</param>
        /// <param name="shift">Bits to drop, zero or more.</param>
        /// <param name="sticky">Nonzero bits already dropped below <paramref name="sig"/>.</param>
        /// <param name="negative">Sign of the value (for the directed methods).</param>
        /// <param name="mode">The method.</param>
        /// <param name="inexact">True when anything nonzero was dropped.</param>
        /// <param name="incremented">True when the magnitude was rounded up.</param>
        /// <returns>The rounded integer.</returns>
        internal static UInt128 RoundShift(UInt128 sig, int shift, bool sticky, bool negative, S370BfpRounding mode, out bool inexact, out bool incremented)
        {
            UInt128 q;
            bool guard;
            bool rest;
            if (shift <= 0)
            {
                q = sig;
                guard = false;
                rest = sticky;
            }
            else if (shift > 128)
            {
                q = 0;
                guard = false;
                rest = sig != 0 || sticky;
            }
            else if (shift == 128)
            {
                q = 0;
                guard = (sig >> 127) != 0;
                rest = (sig << 1) != 0 || sticky;
            }
            else
            {
                q = sig >> shift;
                guard = ((sig >> (shift - 1)) & UInt128.One) != 0;
                rest = (sig & ((UInt128.One << (shift - 1)) - 1)) != 0 || sticky;
            }

            inexact = guard || rest;
            bool up = false;
            if (inexact)
            {
                bool odd = (q & UInt128.One) != 0;
                switch (mode)
                {
                    case S370BfpRounding.NearestEven: up = guard && (rest || odd); break;
                    case S370BfpRounding.NearestAway: up = guard; break;
                    case S370BfpRounding.TowardPlus: up = !negative; break;
                    case S370BfpRounding.TowardMinus: up = negative; break;
                    case S370BfpRounding.PrepareShorter: up = !odd; break;
                    default: up = false; break;
                }
            }

            incremented = up;
            return up ? q + 1 : q;
        }

        /// <summary>
        /// Rounding and range action R(v), figure 19-9: deliver the precise value
        /// (<paramref name="sig"/> + sticky) x 2^<paramref name="exp"/> in <paramref name="f"/>.
        /// </summary>
        /// <param name="negative">Sign of v.</param>
        /// <param name="sig">Integer significand of v, not zero.</param>
        /// <param name="exp">Exponent of its rightmost bit.</param>
        /// <param name="sticky">Nonzero bits of v below <paramref name="sig"/>.</param>
        /// <param name="f">Target format.</param>
        /// <param name="mode">Effective rounding method.</param>
        /// <param name="fpc">FPC register (masks in byte 0).</param>
        /// <param name="suppressInexact">The IEEE-inexact-exception control XxC.</param>
        /// <param name="status">Flags and trap code, added to.</param>
        /// <returns>The raw result in <paramref name="f"/>.</returns>
        public static UInt128 Deliver(bool negative, UInt128 sig, int exp, bool sticky, S370BfpFormat f, S370BfpRounding mode, uint fpc, bool suppressInexact, ref S370BfpStatus status)
            => Deliver(negative, sig, exp, sticky, f, mode, fpc, suppressInexact, ref status, f, ScaleExponent(f));

        /// <summary>
        /// R(v) with the trap result in <paramref name="trapFormat"/> scaled by
        /// 2^<paramref name="alpha"/> (LOAD ROUNDED gives it in the source format, page 19-36).
        /// </summary>
        /// <param name="negative">Sign of v.</param>
        /// <param name="sig">Integer significand of v, not zero.</param>
        /// <param name="exp">Exponent of its rightmost bit.</param>
        /// <param name="sticky">Nonzero bits of v below <paramref name="sig"/>.</param>
        /// <param name="f">Target format (precision and range).</param>
        /// <param name="mode">Effective rounding method.</param>
        /// <param name="fpc">FPC register.</param>
        /// <param name="suppressInexact">XxC.</param>
        /// <param name="status">Flags and trap code, added to.</param>
        /// <param name="trapFormat">Format of a scaled trap result.</param>
        /// <param name="alpha">Unsigned scaling exponent.</param>
        /// <returns>The raw result (in <paramref name="trapFormat"/> when <see cref="S370BfpStatus.ScaledInSourceFormat"/>).</returns>
        public static UInt128 Deliver(bool negative, UInt128 sig, int exp, bool sticky, S370BfpFormat f, S370BfpRounding mode, uint fpc,
            bool suppressInexact, ref S370BfpStatus status, S370BfpFormat trapFormat, int alpha)
        {
            int fb = FractionBits(f);
            int p = fb + 1;
            byte masks = (byte)(fpc >> 24);

            // Give the significand at least p + 2 bits so that the guard bit is real.
            int len = BitLength(sig);
            if (len < p + 2)
            {
                int k = p + 2 - len;
                sig <<= k;
                exp -= k;
                len = p + 2;
            }

            // Tininess is detected before rounding (page 9-23): the precise value below Nmin.
            int e = exp + len - 1;
            bool tiny = e < Emin(f);

            // g: rounded to the precision, exponent unbounded.
            int gShift = len - p;
            UInt128 g = RoundShift(sig, gShift, sticky, negative, mode, out bool gInexact, out bool gIncremented);
            int gExp = exp + gShift;
            if ((g >> p) != 0)
            {
                g >>= 1;
                gExp++;
            }

            int eg = gExp + p - 1;
            bool inexact;
            bool incremented;
            UInt128 result;
            if (eg > Bias(f))
            {
                if ((masks & FlagOverflow) != 0)
                {
                    status.Dxc = (byte)(FlagOverflow | (gInexact ? FlagInexact : 0) | (gIncremented ? DxcIncremented : 0));
                    status.ScaledInSourceFormat = trapFormat != f;
                    return PackExact(negative, g, gExp - alpha, trapFormat);
                }

                status.Flags |= FlagOverflow;
                inexact = true;
                bool toInfinity = mode == S370BfpRounding.NearestEven || mode == S370BfpRounding.NearestAway
                    || (mode == S370BfpRounding.TowardPlus && !negative) || (mode == S370BfpRounding.TowardMinus && negative);
                incremented = toInfinity;
                result = toInfinity ? Infinity(negative, f) : MaxFinite(negative, f);
            }
            else if (tiny)
            {
                if ((masks & FlagUnderflow) != 0)
                {
                    status.Dxc = (byte)(FlagUnderflow | (gInexact ? FlagInexact : 0) | (gIncremented ? DxcIncremented : 0));
                    status.ScaledInSourceFormat = trapFormat != f;
                    return PackExact(negative, g, gExp + alpha, trapFormat);
                }

                // d: rounded to the format, rightmost bit at Emin - fb.
                int dShift = (Emin(f) - fb) - exp;
                UInt128 d = RoundShift(sig, dShift, sticky, negative, mode, out inexact, out incremented);
                if (inexact) status.Flags |= FlagUnderflow;
                result = PackExact(negative, d, Emin(f) - fb, f);
            }
            else
            {
                inexact = gInexact;
                incremented = gIncremented;
                result = PackExact(negative, g, gExp, f);
            }

            if (inexact && !suppressInexact)
            {
                if ((masks & FlagInexact) != 0)
                {
                    status.Dxc = (byte)(FlagInexact | (incremented ? DxcIncremented : 0));
                }
                else
                {
                    status.Flags |= FlagInexact;
                }
            }

            return result;
        }

        /// <summary>IEEE invalid operation: trap (suppress, DXC 80) or set the flag.</summary>
        /// <param name="fpc">FPC register.</param>
        /// <param name="status">Status.</param>
        /// <returns>True when the trap suppresses the operation.</returns>
        public static bool Invalid(uint fpc, ref S370BfpStatus status)
        {
            if ((fpc & 0x80000000u) != 0)
            {
                status.Suppress = true;
                status.Dxc = FlagInvalid;
                return true;
            }

            status.Flags |= FlagInvalid;
            return false;
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Number of significant bits.</summary>
        /// <param name="v">The value.</param>
        /// <returns>0 for zero, else the position of the leftmost one plus one.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int BitLength(UInt128 v) => 128 - (int)UInt128.LeadingZeroCount(v);

        /// <summary>True for a QNaN or SNaN.</summary>
        /// <param name="c">The class.</param>
        /// <returns>True for a NaN.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsNaN(S370BfpClass c) => c == S370BfpClass.QuietNaN || c == S370BfpClass.SignalingNaN;

        /// <summary>True for a normal or subnormal number.</summary>
        /// <param name="c">The class.</param>
        /// <returns>True for a nonzero finite number.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsFiniteNonzero(S370BfpClass c) => c == S370BfpClass.Normal || c == S370BfpClass.Subnormal;

        /// <summary>
        /// NaN result of a two-operand operation (page 9-11 and the ADD, MULTIPLY, DIVIDE figures):
        /// an SNaN of the first operand, then of the second, is invalid and gives that NaN made
        /// quiet; then a QNaN of the first operand, then of the second, is the result.
        /// </summary>
        /// <param name="a">First operand raw.</param>
        /// <param name="va">First operand unpacked.</param>
        /// <param name="b">Second operand raw.</param>
        /// <param name="vb">Second operand unpacked.</param>
        /// <param name="f">Format.</param>
        /// <param name="fpc">FPC.</param>
        /// <param name="status">Status.</param>
        /// <param name="result">The result when one operand is a NaN.</param>
        /// <returns>True when a NaN decided the result.</returns>
        private static bool NaNPair(UInt128 a, in S370BfpValue va, UInt128 b, in S370BfpValue vb, S370BfpFormat f, uint fpc, ref S370BfpStatus status, out UInt128 result)
        {
            result = 0;
            if (va.Class == S370BfpClass.SignalingNaN)
            {
                Invalid(fpc, ref status);
                result = Quiet(a, f);
                return true;
            }

            if (vb.Class == S370BfpClass.SignalingNaN)
            {
                Invalid(fpc, ref status);
                result = Quiet(b, f);
                return true;
            }

            if (va.Class == S370BfpClass.QuietNaN)
            {
                result = a;
                return true;
            }

            if (vb.Class == S370BfpClass.QuietNaN)
            {
                result = b;
                return true;
            }

            return false;
        }

        /// <summary>
        /// The exact sum of two nonzero finite values as significand, exponent and sticky bit.
        /// Both are put at 125 bits; the one with the larger exponent goes one bit further left
        /// when the exponents differ, so that a cancellation never loses a bit, and the other is
        /// shifted right with its lost bits kept as the sticky bit.
        /// </summary>
        /// <param name="na">Sign of a.</param>
        /// <param name="sa">Significand of a (at most 125 bits).</param>
        /// <param name="ea">Exponent of a.</param>
        /// <param name="nb">Sign of b.</param>
        /// <param name="sb">Significand of b (at most 125 bits).</param>
        /// <param name="eb">Exponent of b.</param>
        /// <param name="negative">Sign of the sum.</param>
        /// <param name="sig">Its significand (zero for an exact zero difference).</param>
        /// <param name="exp">Its exponent.</param>
        /// <param name="sticky">Nonzero bits below <paramref name="sig"/>.</param>
        internal static void ExactSum(bool na, UInt128 sa, int ea, bool nb, UInt128 sb, int eb, out bool negative, out UInt128 sig, out int exp, out bool sticky)
        {
            int la = BitLength(sa);
            sa <<= 125 - la;
            ea -= 125 - la;
            int lb = BitLength(sb);
            sb <<= 125 - lb;
            eb -= 125 - lb;

            // X has the larger exponent.
            bool nx = na, ny = nb;
            UInt128 x = sa, y = sb;
            int ex = ea, ey = eb;
            if (eb > ea)
            {
                nx = nb; ny = na; x = sb; y = sa; ex = eb; ey = ea;
            }

            int d = ex - ey;
            sticky = false;
            if (d >= 1)
            {
                x <<= 1;
                ex--;
                d--;
            }

            if (d > 0)
            {
                if (d >= 126)
                {
                    sticky = true;
                    y = 0;
                }
                else
                {
                    sticky = (y & ((UInt128.One << d) - 1)) != 0;
                    y >>= d;
                }
            }

            exp = ex;
            if (nx == ny)
            {
                negative = nx;
                sig = x + y;
                return;
            }

            // Subtract the smaller magnitude. With a sticky part, y stands for y + (0..1), so
            // x - y becomes (x - y - 1) with the sticky bit set.
            // With a sticky part d was at least 2, so x (126 bits) is above y (at most 124 bits).
            if (x > y)
            {
                negative = nx;
                sig = x - y;
                if (sticky) sig -= 1;
            }
            else
            {
                // Here sticky is false: y lost no bits only when d was zero.
                negative = ny;
                sig = y - x;
            }
        }

        /// <summary>The zero of an exact zero difference (figure 19-9): plus, minus when rounding toward minus.</summary>
        /// <param name="mode">Rounding method.</param>
        /// <param name="f">Format.</param>
        /// <returns>Raw bits.</returns>
        private static UInt128 ExactZeroDifference(S370BfpRounding mode, S370BfpFormat f) => mode == S370BfpRounding.TowardMinus ? SignBit(f) : UInt128.Zero;

        /// <summary>The full 256-bit product of two 128-bit integers.</summary>
        /// <param name="a">Multiplicand.</param>
        /// <param name="b">Multiplier.</param>
        /// <param name="hi">High 128 bits.</param>
        /// <param name="lo">Low 128 bits.</param>
        internal static void Multiply128(UInt128 a, UInt128 b, out UInt128 hi, out UInt128 lo)
        {
            UInt128 m = ulong.MaxValue;
            UInt128 a0 = a & m, a1 = a >> 64, b0 = b & m, b1 = b >> 64;
            UInt128 p00 = a0 * b0;
            UInt128 p01 = a0 * b1;
            UInt128 p10 = a1 * b0;
            UInt128 p11 = a1 * b1;
            UInt128 mid = (p00 >> 64) + (p01 & m) + (p10 & m);
            lo = (p00 & m) | (mid << 64);
            hi = p11 + (p01 >> 64) + (p10 >> 64) + (mid >> 64);
        }

        // ------------------------------------------------------------------ add, subtract

        /// <summary>ADD and SUBTRACT (figure 19-14; SUBTRACT inverts the sign of a numeric second operand).</summary>
        /// <param name="a">First operand.</param>
        /// <param name="b">Second operand.</param>
        /// <param name="f">Format.</param>
        /// <param name="subtract">SUBTRACT.</param>
        /// <param name="fpc">FPC.</param>
        /// <param name="status">Status.</param>
        /// <returns>The sum.</returns>
        public static UInt128 Add(UInt128 a, UInt128 b, S370BfpFormat f, bool subtract, uint fpc, ref S370BfpStatus status)
        {
            S370BfpValue va = Unpack(a, f);
            S370BfpValue vb = Unpack(b, f);
            if (NaNPair(a, va, b, vb, f, fpc, ref status, out UInt128 nan)) return nan;
            if (subtract)
            {
                vb.Negative = !vb.Negative;
                b ^= SignBit(f);
            }

            S370BfpRounding mode = FpcRounding(fpc);
            return Sum(a, va, b, vb, f, mode, fpc, ref status);
        }

        /// <summary>The numeric part of ADD, also used by MULTIPLY AND ADD part 2.</summary>
        /// <param name="a">First raw.</param>
        /// <param name="va">First unpacked.</param>
        /// <param name="b">Second raw (sign already final).</param>
        /// <param name="vb">Second unpacked.</param>
        /// <param name="f">Format.</param>
        /// <param name="mode">Rounding.</param>
        /// <param name="fpc">FPC.</param>
        /// <param name="status">Status.</param>
        /// <returns>The sum.</returns>
        private static UInt128 Sum(UInt128 a, in S370BfpValue va, UInt128 b, in S370BfpValue vb, S370BfpFormat f, S370BfpRounding mode, uint fpc, ref S370BfpStatus status)
        {
            if (va.Class == S370BfpClass.Infinity)
            {
                if (vb.Class == S370BfpClass.Infinity && vb.Negative != va.Negative)
                {
                    Invalid(fpc, ref status);
                    return DefaultNaN(f);
                }

                return a;
            }

            if (vb.Class == S370BfpClass.Infinity) return b;
            if (va.Class == S370BfpClass.Zero)
            {
                if (vb.Class == S370BfpClass.Zero) return va.Negative == vb.Negative ? a : ExactZeroDifference(mode, f);
                return Deliver(vb.Negative, vb.Significand, vb.Exponent, false, f, mode, fpc, false, ref status);
            }

            if (vb.Class == S370BfpClass.Zero) return Deliver(va.Negative, va.Significand, va.Exponent, false, f, mode, fpc, false, ref status);
            ExactSum(va.Negative, va.Significand, va.Exponent, vb.Negative, vb.Significand, vb.Exponent, out bool n, out UInt128 sig, out int exp, out bool sticky);
            if (sig == 0 && !sticky) return ExactZeroDifference(mode, f);
            return Deliver(n, sig, exp, sticky, f, mode, fpc, false, ref status);
        }

        // ------------------------------------------------------------------ multiply

        /// <summary>
        /// MULTIPLY (figure 19-24). <paramref name="target"/> is the operand format for MEEBR,
        /// MDBR, MXBR, or the longer format for MDEBR and MXDBR (the product is then exact).
        /// </summary>
        /// <param name="a">Multiplicand (first operand).</param>
        /// <param name="b">Multiplier (second operand).</param>
        /// <param name="f">Operand format.</param>
        /// <param name="target">Result format.</param>
        /// <param name="fpc">FPC.</param>
        /// <param name="status">Status.</param>
        /// <returns>The product in <paramref name="target"/>.</returns>
        public static UInt128 Multiply(UInt128 a, UInt128 b, S370BfpFormat f, S370BfpFormat target, uint fpc, ref S370BfpStatus status)
        {
            S370BfpValue va = Unpack(a, f);
            S370BfpValue vb = Unpack(b, f);
            if (NaNPair(a, va, b, vb, f, fpc, ref status, out UInt128 nan))
            {
                if (target == f) return nan;
                return PackNaN(Unpack(nan, f), target);
            }

            bool negative = va.Negative != vb.Negative;
            bool infA = va.Class == S370BfpClass.Infinity, infB = vb.Class == S370BfpClass.Infinity;
            bool zeroA = va.Class == S370BfpClass.Zero, zeroB = vb.Class == S370BfpClass.Zero;
            if ((infA && zeroB) || (zeroA && infB))
            {
                Invalid(fpc, ref status);
                return DefaultNaN(target);
            }

            if (infA || infB) return Infinity(negative, target);
            if (zeroA || zeroB) return negative ? SignBit(target) : UInt128.Zero;
            S370BfpRounding mode = FpcRounding(fpc);
            ProductOf(va, vb, out UInt128 sig, out int exp, out bool sticky);
            return Deliver(negative, sig, exp, sticky, target, mode, fpc, false, ref status);
        }

        /// <summary>The product of two nonzero finite magnitudes, cut to at most 126 bits plus a sticky bit.</summary>
        /// <param name="va">Multiplicand.</param>
        /// <param name="vb">Multiplier.</param>
        /// <param name="sig">Product significand.</param>
        /// <param name="exp">Its exponent.</param>
        /// <param name="sticky">Bits dropped below it.</param>
        private static void ProductOf(in S370BfpValue va, in S370BfpValue vb, out UInt128 sig, out int exp, out bool sticky)
        {
            Multiply128(va.Significand, vb.Significand, out UInt128 hi, out UInt128 lo);
            exp = va.Exponent + vb.Exponent;
            sticky = false;
            if (hi == 0 && BitLength(lo) <= 126)
            {
                sig = lo;
                return;
            }

            int total = hi == 0 ? BitLength(lo) : 128 + BitLength(hi);
            int s = total - 126;
            UInt128 lowMask = (UInt128.One << s) - 1;
            sticky = (lo & lowMask) != 0;
            sig = (lo >> s) | (hi << (128 - s));
            exp += s;
        }

        // ------------------------------------------------------------------ multiply and add

        /// <summary>
        /// MULTIPLY AND ADD / SUBTRACT (figure 19-25): op1 = op3 x op2 +/- op1, one rounding at
        /// the end. MULTIPLY AND SUBTRACT inverts the sign of a numeric first operand.
        /// </summary>
        /// <param name="c">The first operand (addend).</param>
        /// <param name="a">The third operand (multiplicand).</param>
        /// <param name="b">The second operand (multiplier).</param>
        /// <param name="f">Format (short or long).</param>
        /// <param name="subtract">MULTIPLY AND SUBTRACT.</param>
        /// <param name="fpc">FPC.</param>
        /// <param name="status">Status.</param>
        /// <returns>The result.</returns>
        public static UInt128 MultiplyAdd(UInt128 c, UInt128 a, UInt128 b, S370BfpFormat f, bool subtract, uint fpc, ref S370BfpStatus status)
        {
            S370BfpValue va = Unpack(a, f);
            S370BfpValue vb = Unpack(b, f);
            S370BfpValue vc = Unpack(c, f);

            // Part 1: the product a x b.
            if (va.Class == S370BfpClass.SignalingNaN)
            {
                Invalid(fpc, ref status);
                return Quiet(a, f);
            }

            if (vb.Class == S370BfpClass.SignalingNaN)
            {
                Invalid(fpc, ref status);
                return Quiet(b, f);
            }

            bool pNaN = false;
            UInt128 p = 0;
            if (va.Class == S370BfpClass.QuietNaN)
            {
                pNaN = true;
                p = a;
            }
            else if (vb.Class == S370BfpClass.QuietNaN)
            {
                pNaN = true;
                p = b;
            }

            bool pNeg = va.Negative != vb.Negative;
            bool infA = va.Class == S370BfpClass.Infinity, infB = vb.Class == S370BfpClass.Infinity;
            bool zeroA = va.Class == S370BfpClass.Zero, zeroB = vb.Class == S370BfpClass.Zero;
            if (!pNaN && ((infA && zeroB) || (zeroA && infB)))
            {
                Invalid(fpc, ref status);
                return DefaultNaN(f);
            }

            // Part 2: p + c.
            if (vc.Class == S370BfpClass.SignalingNaN)
            {
                Invalid(fpc, ref status);
                return Quiet(c, f);
            }

            if (pNaN) return p;
            if (vc.Class == S370BfpClass.QuietNaN) return c;
            if (subtract)
            {
                vc.Negative = !vc.Negative;
                c ^= SignBit(f);
            }

            S370BfpRounding mode = FpcRounding(fpc);
            if (infA || infB)
            {
                if (vc.Class == S370BfpClass.Infinity && vc.Negative != pNeg)
                {
                    Invalid(fpc, ref status);
                    return DefaultNaN(f);
                }

                return Infinity(pNeg, f);
            }

            if (vc.Class == S370BfpClass.Infinity) return c;
            if (zeroA || zeroB)
            {
                if (vc.Class == S370BfpClass.Zero) return pNeg == vc.Negative ? c : ExactZeroDifference(mode, f);
                return Deliver(vc.Negative, vc.Significand, vc.Exponent, false, f, mode, fpc, false, ref status);
            }

            // The product is exact (at most 2 x 53 = 106 bits).
            UInt128 ps = va.Significand * vb.Significand;
            int pe = va.Exponent + vb.Exponent;
            if (vc.Class == S370BfpClass.Zero) return Deliver(pNeg, ps, pe, false, f, mode, fpc, false, ref status);
            ExactSum(pNeg, ps, pe, vc.Negative, vc.Significand, vc.Exponent, out bool n, out UInt128 sig, out int exp, out bool sticky);
            if (sig == 0 && !sticky) return ExactZeroDifference(mode, f);
            return Deliver(n, sig, exp, sticky, f, mode, fpc, false, ref status);
        }

        // ------------------------------------------------------------------ divide

        /// <summary>DIVIDE (figure 19-21).</summary>
        /// <param name="a">Dividend.</param>
        /// <param name="b">Divisor.</param>
        /// <param name="f">Format.</param>
        /// <param name="fpc">FPC.</param>
        /// <param name="status">Status.</param>
        /// <returns>The quotient.</returns>
        public static UInt128 Divide(UInt128 a, UInt128 b, S370BfpFormat f, uint fpc, ref S370BfpStatus status)
        {
            S370BfpValue va = Unpack(a, f);
            S370BfpValue vb = Unpack(b, f);
            if (NaNPair(a, va, b, vb, f, fpc, ref status, out UInt128 nan)) return nan;
            bool negative = va.Negative != vb.Negative;
            bool infA = va.Class == S370BfpClass.Infinity, infB = vb.Class == S370BfpClass.Infinity;
            bool zeroA = va.Class == S370BfpClass.Zero, zeroB = vb.Class == S370BfpClass.Zero;
            if ((infA && infB) || (zeroA && zeroB))
            {
                Invalid(fpc, ref status);
                return DefaultNaN(f);
            }

            if (infA) return Infinity(negative, f);
            if (infB || zeroA) return negative ? SignBit(f) : UInt128.Zero;
            if (zeroB)
            {
                if ((fpc & 0x40000000u) != 0)
                {
                    status.Suppress = true;
                    status.Dxc = FlagDivideByZero;
                    return 0;
                }

                status.Flags |= FlagDivideByZero;
                return Infinity(negative, f);
            }

            int p = Precision(f);
            QuotientBits(va.Significand, va.Exponent, vb.Significand, vb.Exponent, p + 3, out UInt128 q, out int exp, out bool sticky);
            return Deliver(negative, q, exp, sticky, f, FpcRounding(fpc), fpc, false, ref status);
        }

        /// <summary>
        /// Long division of two magnitudes, one quotient bit at a time (restoring division).
        /// Both significands are first put at 120 bits, so their quotient lies between 1/2 and 2.
        /// </summary>
        /// <param name="sa">Dividend significand.</param>
        /// <param name="ea">Dividend exponent.</param>
        /// <param name="sb">Divisor significand.</param>
        /// <param name="eb">Divisor exponent.</param>
        /// <param name="bits">Quotient bits to produce.</param>
        /// <param name="q">Quotient significand.</param>
        /// <param name="exp">Its exponent.</param>
        /// <param name="sticky">True when the remainder is not zero.</param>
        private static void QuotientBits(UInt128 sa, int ea, UInt128 sb, int eb, int bits, out UInt128 q, out int exp, out bool sticky)
        {
            int la = BitLength(sa);
            sa <<= 120 - la;
            ea -= 120 - la;
            int lb = BitLength(sb);
            sb <<= 120 - lb;
            eb -= 120 - lb;
            UInt128 r = sa;
            q = 0;
            for (int n = 0; n < bits; n++)
            {
                q <<= 1;
                if (r >= sb)
                {
                    r -= sb;
                    q |= 1;
                }

                r <<= 1;
            }

            exp = ea - eb - (bits - 1);
            sticky = r != 0;
        }

        // ------------------------------------------------------------------ square root

        /// <summary>SQUARE ROOT (figure 19-18): the root taken bit by bit (two radicand bits per root bit).</summary>
        /// <param name="a">The operand.</param>
        /// <param name="f">Format.</param>
        /// <param name="fpc">FPC.</param>
        /// <param name="status">Status.</param>
        /// <returns>The root.</returns>
        public static UInt128 SquareRoot(UInt128 a, S370BfpFormat f, uint fpc, ref S370BfpStatus status)
        {
            S370BfpValue va = Unpack(a, f);
            if (va.Class == S370BfpClass.SignalingNaN)
            {
                Invalid(fpc, ref status);
                return Quiet(a, f);
            }

            if (va.Class == S370BfpClass.QuietNaN || va.Class == S370BfpClass.Zero) return a;
            if (va.Negative)
            {
                Invalid(fpc, ref status);
                return DefaultNaN(f);
            }

            if (va.Class == S370BfpClass.Infinity) return a;
            UInt128 m = va.Significand;
            int e = va.Exponent;
            if ((e & 1) != 0)
            {
                m <<= 1;
                e--;
            }

            int p = Precision(f);
            int mBits = BitLength(m);
            if ((mBits & 1) != 0) mBits++;
            int extraPairs = p + 2 - mBits / 2;
            if (extraPairs < 0) extraPairs = 0;
            UInt128 r = 0, q = 0;
            for (int pos = mBits - 2; pos >= -2 * extraPairs; pos -= 2)
            {
                UInt128 pair = pos >= 0 ? (m >> pos) & 3 : UInt128.Zero;
                r = (r << 2) | pair;
                UInt128 t = (q << 2) | 1;
                if (r >= t)
                {
                    r -= t;
                    q = (q << 1) | 1;
                }
                else
                {
                    q <<= 1;
                }
            }

            return Deliver(false, q, e / 2 - extraPairs, r != 0, f, FpcRounding(fpc), fpc, false, ref status);
        }

        // ------------------------------------------------------------------ compare

        /// <summary>COMPARE and COMPARE AND SIGNAL (figures 19-15 to 19-17).</summary>
        /// <param name="a">First operand.</param>
        /// <param name="b">Second operand.</param>
        /// <param name="f">Format.</param>
        /// <param name="signal">COMPARE AND SIGNAL: a QNaN is invalid too.</param>
        /// <param name="fpc">FPC.</param>
        /// <param name="status">Status.</param>
        /// <returns>Condition code: 0 equal, 1 first low, 2 first high, 3 unordered.</returns>
        public static int Compare(UInt128 a, UInt128 b, S370BfpFormat f, bool signal, uint fpc, ref S370BfpStatus status)
        {
            S370BfpClass ca = ClassOf(a, f);
            S370BfpClass cb = ClassOf(b, f);
            if (IsNaN(ca) || IsNaN(cb))
            {
                if (signal || ca == S370BfpClass.SignalingNaN || cb == S370BfpClass.SignalingNaN) Invalid(fpc, ref status);
                return 3;
            }

            // For numbers and infinities the magnitude order is the order of the bits without
            // the sign, so the comparison is exact with no arithmetic at all.
            UInt128 sign = SignBit(f);
            UInt128 ma = a & ~sign, mb = b & ~sign;
            if (ma == 0 && mb == 0) return 0;
            bool na = (a & sign) != 0, nb = (b & sign) != 0;
            if (na != nb) return na ? 1 : 2;
            if (ma == mb) return 0;
            bool aBigger = ma > mb;
            return aBigger != na ? 2 : 1;
        }

        // ------------------------------------------------------------------ load family

        /// <summary>LOAD AND TEST: an SNaN is invalid and becomes quiet.</summary>
        /// <param name="a">Operand.</param>
        /// <param name="f">Format.</param>
        /// <param name="fpc">FPC.</param>
        /// <param name="status">Status.</param>
        /// <returns>The result.</returns>
        public static UInt128 LoadAndTest(UInt128 a, S370BfpFormat f, uint fpc, ref S370BfpStatus status)
        {
            if (ClassOf(a, f) != S370BfpClass.SignalingNaN) return a;
            Invalid(fpc, ref status);
            return Quiet(a, f);
        }

        /// <summary>LOAD LENGTHENED (page 19-33): exact; an SNaN is invalid; a NaN keeps its payload.</summary>
        /// <param name="a">Operand.</param>
        /// <param name="f">Its format.</param>
        /// <param name="target">The longer format.</param>
        /// <param name="fpc">FPC.</param>
        /// <param name="status">Status.</param>
        /// <returns>The result.</returns>
        public static UInt128 Lengthen(UInt128 a, S370BfpFormat f, S370BfpFormat target, uint fpc, ref S370BfpStatus status)
        {
            S370BfpValue va = Unpack(a, f);
            switch (va.Class)
            {
                case S370BfpClass.SignalingNaN:
                    Invalid(fpc, ref status);
                    va.Significand |= UInt128.One << 111;
                    return PackNaN(va, target);
                case S370BfpClass.QuietNaN:
                    return PackNaN(va, target);
                case S370BfpClass.Infinity:
                    return Infinity(va.Negative, target);
                case S370BfpClass.Zero:
                    return va.Negative ? SignBit(target) : UInt128.Zero;
                default:
                    return PackExact(va.Negative, va.Significand, va.Exponent, target);
            }
        }

        /// <summary>
        /// LOAD ROUNDED (page 19-35): round to the shorter target. On an overflow or underflow
        /// trap the scaled result stays in the source format (scale exponent 512 for a long
        /// source, 8192 for an extended source) with the target's precision.
        /// </summary>
        /// <param name="a">Operand.</param>
        /// <param name="f">Source format.</param>
        /// <param name="target">Shorter target format.</param>
        /// <param name="mode">Effective rounding method.</param>
        /// <param name="suppressInexact">XxC.</param>
        /// <param name="fpc">FPC.</param>
        /// <param name="status">Status.</param>
        /// <returns>The result, in <paramref name="target"/> unless <see cref="S370BfpStatus.ScaledInSourceFormat"/>.</returns>
        public static UInt128 Round(UInt128 a, S370BfpFormat f, S370BfpFormat target, S370BfpRounding mode, bool suppressInexact, uint fpc, ref S370BfpStatus status)
        {
            S370BfpValue va = Unpack(a, f);
            switch (va.Class)
            {
                case S370BfpClass.SignalingNaN:
                    Invalid(fpc, ref status);
                    va.Significand |= UInt128.One << 111;
                    return PackNaN(va, target);
                case S370BfpClass.QuietNaN:
                    return PackNaN(va, target);
                case S370BfpClass.Infinity:
                    return Infinity(va.Negative, target);
                case S370BfpClass.Zero:
                    return va.Negative ? SignBit(target) : UInt128.Zero;
                default:
                    int alpha = f == S370BfpFormat.Long ? 512 : 8192;
                    return Deliver(va.Negative, va.Significand, va.Exponent, false, target, mode, fpc, suppressInexact, ref status, f, alpha);
            }
        }

        /// <summary>
        /// Round a nonzero finite value to an integer (functionally-constrained rounding).
        /// </summary>
        /// <param name="v">The value.</param>
        /// <param name="mode">Method.</param>
        /// <param name="n">The integer magnitude; for a huge value, the significand.</param>
        /// <param name="nExp">Zero, or the left shift that the integer still needs (value already integral).</param>
        /// <param name="inexact">Something was dropped.</param>
        /// <param name="incremented">The magnitude went up.</param>
        private static void ToInteger(in S370BfpValue v, S370BfpRounding mode, out UInt128 n, out int nExp, out bool inexact, out bool incremented)
        {
            if (v.Exponent >= 0)
            {
                n = v.Significand;
                nExp = v.Exponent;
                inexact = false;
                incremented = false;
                return;
            }

            n = RoundShift(v.Significand, -v.Exponent, false, v.Negative, mode, out inexact, out incremented);
            nExp = 0;
        }

        /// <summary>LOAD FP INTEGER (figure 19-23).</summary>
        /// <param name="a">Operand.</param>
        /// <param name="f">Format.</param>
        /// <param name="mode">Effective rounding method.</param>
        /// <param name="suppressInexact">XxC.</param>
        /// <param name="fpc">FPC.</param>
        /// <param name="status">Status.</param>
        /// <returns>The integral value in the same format.</returns>
        public static UInt128 LoadInteger(UInt128 a, S370BfpFormat f, S370BfpRounding mode, bool suppressInexact, uint fpc, ref S370BfpStatus status)
        {
            S370BfpValue va = Unpack(a, f);
            if (va.Class == S370BfpClass.SignalingNaN)
            {
                Invalid(fpc, ref status);
                return Quiet(a, f);
            }

            if (!IsFiniteNonzero(va.Class)) return a;
            ToInteger(va, mode, out UInt128 n, out int nExp, out bool inexact, out bool incremented);
            if (inexact && !suppressInexact)
            {
                if ((fpc & 0x08000000u) != 0) status.Dxc = (byte)(FlagInexact | (incremented ? DxcIncremented : 0));
                else status.Flags |= FlagInexact;
            }

            return PackExact(va.Negative, n, nExp, f);
        }

        // ------------------------------------------------------------------ fixed-point conversions

        /// <summary>
        /// CONVERT FROM FIXED / FROM LOGICAL (figure 19-18): the integer magnitude rounded to the
        /// format; zero gives plus zero.
        /// </summary>
        /// <param name="magnitude">The integer's magnitude.</param>
        /// <param name="negative">The integer is negative.</param>
        /// <param name="f">Target format.</param>
        /// <param name="mode">Effective rounding method.</param>
        /// <param name="suppressInexact">XxC.</param>
        /// <param name="fpc">FPC.</param>
        /// <param name="status">Status.</param>
        /// <returns>The BFP value.</returns>
        public static UInt128 FromInteger(ulong magnitude, bool negative, S370BfpFormat f, S370BfpRounding mode, bool suppressInexact, uint fpc, ref S370BfpStatus status)
        {
            if (magnitude == 0) return 0;
            return Deliver(negative, magnitude, 0, false, f, mode, fpc, suppressInexact, ref status);
        }

        /// <summary>
        /// CONVERT TO FIXED and CONVERT TO LOGICAL (figures 19-19 and 19-20) to a
        /// <paramref name="bits"/>-bit integer.
        /// </summary>
        /// <param name="a">Operand.</param>
        /// <param name="f">Its format.</param>
        /// <param name="bits">32 or 64.</param>
        /// <param name="logical">Unsigned result (CONVERT TO LOGICAL).</param>
        /// <param name="mode">Effective rounding method.</param>
        /// <param name="suppressInexact">XxC.</param>
        /// <param name="fpc">FPC.</param>
        /// <param name="status">Status.</param>
        /// <param name="result">The integer, in two's complement in the low <paramref name="bits"/> bits.</param>
        /// <returns>The condition code: 0 zero, 1 negative, 2 positive, 3 special case.</returns>
        public static int ToFixed(UInt128 a, S370BfpFormat f, int bits, bool logical, S370BfpRounding mode, bool suppressInexact, uint fpc, ref S370BfpStatus status, out ulong result)
        {
            S370BfpValue va = Unpack(a, f);
            ulong maxPositive = logical ? (bits == 64 ? ulong.MaxValue : (1UL << bits) - 1) : (1UL << (bits - 1)) - 1;
            ulong maxNegativeMagnitude = logical ? 0 : 1UL << (bits - 1);
            ulong mask = bits == 64 ? ulong.MaxValue : (1UL << bits) - 1;
            result = 0;
            if (va.Class == S370BfpClass.Zero) return 0;

            bool special;
            bool negativeLimit;
            bool inexact;
            bool incremented = false;
            ulong value = 0;
            if (IsNaN(va.Class))
            {
                special = true;
                negativeLimit = true;
                inexact = true;
            }
            else if (va.Class == S370BfpClass.Infinity)
            {
                special = true;
                negativeLimit = va.Negative;
                inexact = true;
            }
            else
            {
                ToInteger(va, mode, out UInt128 n, out int nExp, out inexact, out incremented);
                int len = BitLength(n) + (n == 0 ? 0 : nExp);
                ulong limit = va.Negative ? maxNegativeMagnitude : maxPositive;
                if (len > 64 || (ulong)(n << nExp) > limit)
                {
                    special = true;
                    negativeLimit = va.Negative;
                    inexact = true;
                }
                else
                {
                    special = false;
                    negativeLimit = false;
                    ulong mag = (ulong)(n << nExp);
                    value = va.Negative ? (ulong)(-(long)mag) : mag;
                }
            }

            if (special)
            {
                if (Invalid(fpc, ref status)) return 3;
                if (logical) value = negativeLimit ? 0 : maxPositive;
                else value = negativeLimit ? (ulong)(-(long)maxNegativeMagnitude) : maxPositive;

                // The results figure gives inexact as well, with DXC 08 when trapped (never 0C).
                incremented = false;
            }

            if (inexact && !suppressInexact)
            {
                if ((fpc & 0x08000000u) != 0) status.Dxc = (byte)(FlagInexact | (incremented ? DxcIncremented : 0));
                else status.Flags |= FlagInexact;
            }

            result = value & mask;
            if (special) return 3;
            return va.Negative ? 1 : 2;
        }

        // ------------------------------------------------------------------ divide to integer

        /// <summary>
        /// DIVIDE TO INTEGER (figure 19-22): remainder r = a - b x n with n the quotient rounded
        /// to an integer by <paramref name="mode"/> (final), or, when the quotient is at least 2^P
        /// and not an integer, truncated to P bits (partial).
        /// </summary>
        /// <param name="a">Dividend.</param>
        /// <param name="b">Divisor.</param>
        /// <param name="f">Format (short or long).</param>
        /// <param name="mode">Final-quotient-rounding method.</param>
        /// <param name="fpc">FPC (the remainder is rounded by its BFP mode).</param>
        /// <param name="status">Status.</param>
        /// <param name="remainder">First-operand result.</param>
        /// <param name="quotient">Third-operand result.</param>
        /// <returns>Condition code 0-3.</returns>
        public static int DivideToInteger(UInt128 a, UInt128 b, S370BfpFormat f, S370BfpRounding mode, uint fpc, ref S370BfpStatus status, out UInt128 remainder, out UInt128 quotient)
        {
            S370BfpValue va = Unpack(a, f);
            S370BfpValue vb = Unpack(b, f);
            remainder = 0;
            quotient = 0;
            if (NaNPair(a, va, b, vb, f, fpc, ref status, out UInt128 nan))
            {
                remainder = nan;
                quotient = nan;
                return 1;
            }

            bool qNeg = va.Negative != vb.Negative;
            if (va.Class == S370BfpClass.Infinity || vb.Class == S370BfpClass.Zero)
            {
                Invalid(fpc, ref status);
                remainder = DefaultNaN(f);
                quotient = remainder;
                return 1;
            }

            UInt128 qZero = qNeg ? SignBit(f) : UInt128.Zero;
            if (va.Class == S370BfpClass.Zero || vb.Class == S370BfpClass.Infinity)
            {
                remainder = a;
                quotient = qZero;
                return 0;
            }

            int p = Precision(f);
            int alpha = ScaleExponent(f);

            // Both significands at exactly P bits.
            UInt128 sa = va.Significand, sb = vb.Significand;
            int ea = va.Exponent, eb = vb.Exponent;
            int la = BitLength(sa);
            sa <<= p - la;
            ea -= p - la;
            int lb = BitLength(sb);
            sb <<= p - lb;
            eb -= p - lb;

            // floor(log2 |q|).
            int k = ea - eb;
            int lq = sa >= sb ? k : k - 1;
            if (lq >= p)
            {
                // N: the top P bits of q (truncated); n = N x 2^s.
                int s = lq - p + 1;
                UInt128 r = sa;
                UInt128 nn = 0;
                int bitsWanted = sa >= sb ? p : p + 1;
                for (int i = 0; i < bitsWanted; i++)
                {
                    nn <<= 1;
                    if (r >= sb)
                    {
                        r -= sb;
                        nn |= 1;
                    }

                    r <<= 1;
                }

                // r = a - b x n exactly, at the common exponent.
                UInt128 bn = sb * nn;
                int ebn = eb + s;
                UInt128 x, y;
                int ec;
                if (ea >= ebn)
                {
                    x = sa << (ea - ebn);
                    y = bn;
                    ec = ebn;
                }
                else
                {
                    x = sa;
                    y = bn << (ebn - ea);
                    ec = ea;
                }

                UInt128 rem = x - y;
                bool overflow = lq > Bias(f);
                quotient = PackExact(qNeg, nn, s - (overflow ? alpha : 0), f);
                if (rem == 0)
                {
                    remainder = va.Negative ? SignBit(f) : UInt128.Zero;
                    return overflow ? 1 : 0;
                }

                // A partial remainder is exact and has the dividend's sign; no underflow.
                remainder = PackExact(va.Negative, rem, ec, f);
                return overflow ? 3 : 2;
            }

            // Final: |q| < 2^P. Integer part I and remainder R0 at a common exponent.
            UInt128 num, den, ii, r0;
            int ecm;
            bool tinyQuotient = false;
            if (k >= 0)
            {
                num = sa << k;
                den = sb;
                ecm = eb;
                ii = num / den;
                r0 = num % den;
            }
            else if (-k <= p + 2)
            {
                num = sa;
                den = sb << -k;
                ecm = ea;
                ii = num / den;
                r0 = num % den;
            }
            else
            {
                // |q| < 2^-(P+2): the integer part is zero and the fraction is below one half.
                num = sa;
                den = 0;
                ecm = ea;
                ii = 0;
                r0 = sa;
                tinyQuotient = true;
            }

            bool inexactQ = r0 != 0;
            bool up = false;
            if (inexactQ)
            {
                bool tie = !tinyQuotient && (r0 << 1) == den;
                bool above = !tinyQuotient && (r0 << 1) > den;
                bool odd = (ii & UInt128.One) != 0;
                switch (mode)
                {
                    case S370BfpRounding.NearestEven: up = above || (tie && odd); break;
                    case S370BfpRounding.NearestAway: up = above || tie; break;
                    case S370BfpRounding.TowardPlus: up = !qNeg; break;
                    case S370BfpRounding.TowardMinus: up = qNeg; break;
                    case S370BfpRounding.PrepareShorter: up = !odd; break;
                    default: up = false; break;
                }
            }

            UInt128 n = up ? ii + 1 : ii;
            quotient = n == 0 ? qZero : PackExact(qNeg, n, 0, f);
            S370BfpRounding remainderMode = FpcRounding(fpc);
            if (!up)
            {
                if (r0 == 0)
                {
                    remainder = va.Negative ? SignBit(f) : UInt128.Zero;
                    return 0;
                }

                remainder = Deliver(va.Negative, r0, ecm, false, f, remainderMode, fpc, false, ref status);
                return 0;
            }

            // r = a - b x n with n one more than the integer part: |r| = |b| x n - |a| with the
            // sign opposite to the dividend. Formed exactly and rounded by the FPC mode.
            UInt128 bnFull = sb * n;
            ExactSum(false, bnFull, eb, true, sa, ea, out bool negDiff, out UInt128 sig, out int exp, out bool sticky);
            bool remNegative = negDiff ? va.Negative : !va.Negative;
            if (sig == 0 && !sticky)
            {
                remainder = va.Negative ? SignBit(f) : UInt128.Zero;
                return 0;
            }

            remainder = Deliver(remNegative, sig, exp, sticky, f, remainderMode, fpc, false, ref status);
            return 0;
        }

        // ------------------------------------------------------------------ test data class

        /// <summary>
        /// TEST DATA CLASS (figure 19-26): bit 52 + 2 x class + sign of the second-operand address
        /// (class order zero, normal, subnormal, infinity, QNaN, SNaN).
        /// </summary>
        /// <param name="a">Operand.</param>
        /// <param name="f">Format.</param>
        /// <param name="selection">The second-operand address (its rightmost 12 bits are used).</param>
        /// <returns>Condition code 1 when the selected bit is one, else 0.</returns>
        public static int TestDataClass(UInt128 a, S370BfpFormat f, uint selection)
        {
            S370BfpValue v = Unpack(a, f);
            int bit = 2 * (int)v.Class + (v.Negative ? 1 : 0);
            return ((selection >> (11 - bit)) & 1) != 0 ? 1 : 0;
        }

        // ------------------------------------------------------------------ HFP conversions

        /// <summary>
        /// CONVERT BFP TO HFP (THDER, THDR; figure 9-18): exact into a long HFP number.
        /// </summary>
        /// <param name="a">BFP operand.</param>
        /// <param name="f">Short or long.</param>
        /// <param name="hfp">The long HFP result.</param>
        /// <returns>Condition code: 0 zero, 1 negative, 2 positive, 3 special case.</returns>
        public static int ToHex(UInt128 a, S370BfpFormat f, out ulong hfp)
        {
            S370BfpValue v = Unpack(a, f);
            ulong sign = v.Negative ? 0x8000000000000000ul : 0;
            const ulong hmax = 0x7FFFFFFFFFFFFFFFul;
            switch (v.Class)
            {
                case S370BfpClass.Zero:
                    hfp = sign;
                    return 0;
                case S370BfpClass.QuietNaN:
                case S370BfpClass.SignalingNaN:
                    hfp = hmax;
                    return 3;
                case S370BfpClass.Infinity:
                    hfp = sign | hmax;
                    return 3;
            }

            // value = sig x 2^exp in [2^L, 2^(L+1)); HFP long: F x 2^(4c - 312), F of 56 bits
            // with a nonzero leftmost digit, so c = floor(L / 4) + 65.
            int len = BitLength(v.Significand);
            int l = v.Exponent + len - 1;
            int c = FloorDiv(l, 4) + 65;
            int cc = v.Negative ? 1 : 2;
            if (c < 0)
            {
                hfp = sign;
                return cc;
            }

            if (c > 127)
            {
                hfp = sign | hmax;
                return 3;
            }

            int shift = v.Exponent - (4 * c - 312);
            ulong fraction = (ulong)(v.Significand << shift);
            hfp = sign | ((ulong)c << 56) | fraction;
            return cc;
        }

        /// <summary>
        /// CONVERT HFP TO BFP (TBEDR, TBDR; figure 9-20): a long HFP operand rounded by
        /// <paramref name="mode"/> into short or long BFP. No IEEE exception is recognized.
        /// </summary>
        /// <param name="hfp">Long HFP operand.</param>
        /// <param name="f">Short or long.</param>
        /// <param name="mode">Rounding method.</param>
        /// <param name="result">The BFP result.</param>
        /// <returns>Condition code: 0 zero, 1 negative, 2 positive, 3 overflow.</returns>
        public static int FromHex(ulong hfp, S370BfpFormat f, S370BfpRounding mode, out UInt128 result)
        {
            bool negative = (hfp >> 63) != 0;
            ulong fraction = hfp & 0x00FFFFFFFFFFFFFFul;
            int c = (int)(hfp >> 56) & 0x7F;
            if (fraction == 0)
            {
                result = negative ? SignBit(f) : UInt128.Zero;
                return 0;
            }

            int fb = FractionBits(f);
            int p = fb + 1;
            UInt128 sig = fraction;
            int exp = 4 * c - 312;
            int len = BitLength(sig);
            if (len < p + 2)
            {
                sig <<= p + 2 - len;
                exp -= p + 2 - len;
                len = p + 2;
            }

            int gShift = len - p;
            UInt128 g = RoundShift(sig, gShift, false, negative, mode, out _, out _);
            int gExp = exp + gShift;
            if ((g >> p) != 0)
            {
                g >>= 1;
                gExp++;
            }

            int eg = gExp + p - 1;
            int cc = negative ? 1 : 2;
            if (eg > Bias(f))
            {
                bool toInfinity = mode == S370BfpRounding.NearestEven || mode == S370BfpRounding.NearestAway
                    || (mode == S370BfpRounding.TowardPlus && !negative) || (mode == S370BfpRounding.TowardMinus && negative);
                result = toInfinity ? Infinity(negative, f) : MaxFinite(negative, f);
                return 3;
            }

            if (eg < Emin(f))
            {
                int dShift = (Emin(f) - fb) - exp;
                UInt128 d = RoundShift(sig, dShift, false, negative, mode, out _, out _);
                result = PackExact(negative, d, Emin(f) - fb, f);
                return cc;
            }

            result = PackExact(negative, g, gExp, f);
            return cc;
        }

        /// <summary>Division rounded toward minus infinity.</summary>
        /// <param name="a">Dividend.</param>
        /// <param name="b">Positive divisor.</param>
        /// <returns>floor(a / b).</returns>
        private static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);
    }
}
