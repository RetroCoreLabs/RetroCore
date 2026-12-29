//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// ND-500 Single Precision Floating Point Number
    ///
    /// Format: 32 bits = 1 sign + 9 exponent + 22+1 mantissa
    /// - Exponent bias: 256 (not 127 like IEEE 754)
    /// - Zero detection: exponent = 0 means exactly zero (not denormalized)
    /// - M range: 0.5 &lt;= M &lt; 1.0 (unlike IEEE's 1.0-2.0)
    /// - Range: +/-8.6x10^-78 to +/-5.8x10^76
    ///
    /// Reference: ND-500 Reference Manual Chapter 7.2.5
    /// </summary>
    public struct ND500Float
    {
        // ND-500 Float Format Constants
        private const uint SIGN_MASK = 0x80000000;
        private const uint EXPONENT_MASK = 0x7FC00000;  // 9 bits at positions 30-22
        private const uint MANTISSA_MASK = 0x003FFFFF;  // 22 bits at positions 21-0
        private const int EXPONENT_BIAS = 256;
        private const int EXPONENT_SHIFT = 22;

        private uint _bits;

        public ND500Float(uint bits)
        {
            _bits = bits;
        }

        /// <summary>
        /// Create ND-500 float from integer
        ///
        /// ND-500 format: value = 2^(exp - 256) * M, where M = 0.1mmmmm... (binary)
        /// M is in range [0.5, 1.0) with implicit 0.1 prefix (bit at position 22)
        /// </summary>
        public static ND500Float FromInt32(int value)
        {
            if (value == 0)
                return new ND500Float(0);

            // Extract sign
            bool sign = value < 0;
            uint absValue = sign ? (uint)(-value) : (uint)value;

            // Find highest set bit position (0-31)
            int highestBit = 31 - System.Numerics.BitOperations.LeadingZeroCount(absValue);

            // Calculate exponent (bias 256)
            // For ND-500: value = 2^(exp - 256) * M, where M = 0.5 + mantissa/2^23
            // Since M is in [0.5, 1.0), we need exp - 256 = highestBit + 1
            // Therefore: exp = highestBit + 256 + 1 = highestBit + 257
            int exponent = highestBit + EXPONENT_BIAS + 1;

            // Calculate mantissa: extract bits below the implicit leading 1
            // and shift them to fill the 22-bit mantissa field from the top
            // For value with highest bit at position h, the lower h bits (0 to h-1)
            // need to be placed starting at bit 21 (top of mantissa field)
            // Shift amount: 21 - (highestBit - 1) = 22 - highestBit
            uint mantissa;
            if (highestBit <= 22)
            {
                // Value fits - shift left to align lower bits with top of mantissa
                mantissa = (absValue << (22 - highestBit)) & MANTISSA_MASK;
            }
            else
            {
                // Value larger than mantissa - shift right and lose precision
                mantissa = (absValue >> (highestBit - 22)) & MANTISSA_MASK;
            }

            // Combine sign, exponent, mantissa
            uint result = 0;
            if (sign) result |= SIGN_MASK;
            result |= (uint)(exponent << EXPONENT_SHIFT);
            result |= mantissa;

            return new ND500Float(result);
        }

        /// <summary>
        /// Convert to integer (truncated toward zero)
        ///
        /// Per ND-500 Reference Manual 7.2.5:
        /// - Format: sign(1) | exponent(9) | mantissa(22)
        /// - Value = sign * 2^(exponent - 256) * M
        /// - M = 0.1mmmmm... (binary) where mantissa bits follow implicit 0.1
        /// - M range: 0.5 &lt;= M &lt; 1.0
        /// </summary>
        public int ToInt32()
        {
            // Check for zero (exponent = 0 means exactly zero)
            uint exponent = (_bits & EXPONENT_MASK) >> EXPONENT_SHIFT;
            if (exponent == 0)
                return 0;

            // Extract components
            bool sign = (_bits & SIGN_MASK) != 0;
            uint mantissa = _bits & MANTISSA_MASK;

            // Calculate actual exponent (e = exponent - 256)
            int actualExp = (int)exponent - EXPONENT_BIAS;

            // Build significand with implicit bit at position 22
            // M = 0.1mmmmm... = (1 << 22 | mantissa) / 2^23
            // The implicit 1 is at bit position 22, mantissa fills bits 21-0
            const int MANTISSA_BITS = 22;
            uint significand = (1U << MANTISSA_BITS) | mantissa;

            // For integer conversion:
            // value = 2^actualExp * M = significand * 2^(actualExp - 23)
            // We need floor(value) for truncation toward zero
            //
            // Shift amount to move binary point to position 0:
            // Significand is 23 bits (implicit 1 at bit 22 + 22 mantissa bits)
            // So shift = 23 - actualExp to get integer part
            int shift = (MANTISSA_BITS + 1) - actualExp;

            uint intValue;
            if (shift >= 32)
            {
                // Value < 1, truncates to 0
                return 0;
            }
            else if (shift > 0)
            {
                // Normal case: shift right to get integer part
                intValue = significand >> shift;
            }
            else if (shift > -32)
            {
                // Large number: shift left
                intValue = significand << (-shift);
            }
            else
            {
                // Overflow - value too large for int32
                intValue = 0x7FFFFFFFu;
            }

            return sign ? -(int)intValue : (int)intValue;
        }

        /// <summary>
        /// Convert to IEEE 754 single precision (for debugging)
        ///
        /// ND-500: value = 2^(exp-256) * M, where M = 0.1mmmmm... in [0.5, 1.0)
        /// IEEE:   value = 2^(exp-127) * M, where M = 1.mmmmm... in [1.0, 2.0)
        ///
        /// The key insight: ND-500 M is half of IEEE M for same mantissa bits.
        /// So ND-500 exp-256 with M in [0.5,1) = IEEE (exp-256-1)-127 with M in [1,2)
        /// IEEE exponent = (exp - 256 - 1) + 127 = exp - 130
        /// </summary>
        public float ToIeee754Single()
        {
            // Converged onto the full-range native codec (NativeToDouble). The narrowing
            // (float) cast preserves the historical narrow-range behaviour for callers that
            // only see IEEE-single-range values, while removing the old denormal disagreement
            // with the C reference. See docs/SYNC-FLOAT-NATIVE-REBASE.md.
            return (float)NativeToDouble();
        }

        /// <summary>
        /// Create from IEEE 754 single precision
        ///
        /// IEEE:   value = 2^(ieee_exp - 127) * M, where M = 1.mmmmm... in [1.0, 2.0)
        /// ND-500: value = 2^(nd500_exp - 256) * M, where M = 0.1mmmmm... in [0.5, 1.0)
        ///
        /// Reverse of ToIeee754Single: nd500_exp = ieee_exp + 130
        /// </summary>
        public static ND500Float FromIeee754Single(float ieeeFloat)
        {
            // Converged onto the full-range native codec (FromDoubleNative), which applies
            // the same overflow-to-max / underflow-to-zero rules over the whole native range.
            // See docs/SYNC-FLOAT-NATIVE-REBASE.md.
            return FromDoubleNative((double)ieeeFloat, out _, out _);
        }

        /// <summary>
        /// Full-range ND-500 NATIVE single -> host double. Mirrors the C reference
        /// nd500_native_single_to_double(). Unlike ToIeee754Single this carries the
        /// value in a double, spanning the whole native bias-256 range.
        /// value = S * M * 2^(e_field - 256), M = 0.5 + mant/2^23, e_field==0 => 0.
        /// Reference: ND-500 Reference Manual section 2.5.1.4.
        /// </summary>
        public double NativeToDouble()
        {
            uint eField = (_bits & EXPONENT_MASK) >> EXPONENT_SHIFT;
            if (eField == 0) return 0.0;
            uint mant = _bits & MANTISSA_MASK;
            double m = 0.5 + (double)mant / 8388608.0;       // 2^23
            double v = Math.ScaleB(m, (int)eField - EXPONENT_BIAS);
            return (_bits & SIGN_MASK) != 0 ? -v : v;
        }

        /// <summary>
        /// Full-range host double -&gt; ND-500 NATIVE single. Mirrors the C reference
        /// nd500_native_single_from_double(). Reports FU/FO by the native exponent
        /// range (e_field &gt; 511 =&gt; overflow -&gt; max magnitude; e_field &lt; 1 =&gt; underflow
        /// -&gt; zero, keeping sign). Reference: ND-500 Reference Manual section 2.5.1.4
        /// and the FU/FO trap definitions.
        /// </summary>
        public static ND500Float FromDoubleNative(double value, out bool overflow, out bool underflow)
        {
            overflow = false;
            underflow = false;
            if (value == 0.0) return new ND500Float(0);
            bool sign = double.IsNegative(value);
            uint signBit = sign ? SIGN_MASK : 0u;
            double a = Math.Abs(value);
            int e = Math.ILogB(a) + 1;                        // frexp exponent (m in [0.5,1))
            double m = Math.ScaleB(a, -e);
            long mant = (long)Math.Round((m - 0.5) * 8388608.0, MidpointRounding.AwayFromZero);
            if (mant > MANTISSA_MASK) { mant = 0; e += 1; }
            int eField = e + EXPONENT_BIAS;
            if (eField > 511) { overflow = true; return new ND500Float(signBit | EXPONENT_MASK | MANTISSA_MASK); }
            if (eField < 1) { underflow = true; return new ND500Float(signBit); }
            return new ND500Float(signBit | ((uint)eField << EXPONENT_SHIFT) | (uint)mant);
        }

        /// <summary>
        /// Check if float is zero
        /// </summary>
        public bool IsZero => (_bits & EXPONENT_MASK) == 0;

        /// <summary>
        /// Get sign bit
        /// </summary>
        public bool IsNegative => (_bits & SIGN_MASK) != 0;

        /// <summary>
        /// Get raw bits
        /// </summary>
        public uint Bits => _bits;

        /// <summary>
        /// Implicit conversion from uint
        /// </summary>
        public static implicit operator ND500Float(uint bits) => new ND500Float(bits);

        /// <summary>
        /// Implicit conversion to uint
        /// </summary>
        public static implicit operator uint(ND500Float f) => f._bits;

        public override string ToString()
        {
            return $"ND500Float(0x{_bits:X8}, ieee={ToIeee754Single()})";
        }
    }

    /// <summary>
    /// ND-500 Double Precision Floating Point Number
    /// 
    /// Format: 64 bits = 1 sign + 9 exponent + 54+1 mantissa
    /// - Exponent bias: 256 (not 1023 like IEEE 754)
    /// - Zero detection: exponent = 0 means exactly zero (not denormalized)
    /// - Range: ±8.6×10⁻⁷⁸ to ±5.8×10⁷⁶
    /// 
    /// Reference: ND-500 Reference Manual Chapter 7.2.6
    /// </summary>
    public struct ND500Double
    {
        // ND-500 Double Format Constants  
        private const ulong SIGN_MASK = 0x8000000000000000;
        private const ulong EXPONENT_MASK = 0x7FC0000000000000;  // 9 bits at positions 62-54
        private const ulong MANTISSA_MASK = 0x003FFFFFFFFFFFFF;  // 54 bits at positions 53-0
        private const int EXPONENT_BIAS = 256;
        private const int EXPONENT_SHIFT = 54;

        private ulong _bits;

        public ND500Double(ulong bits)
        {
            _bits = bits;
        }

        /// <summary>
        /// Create ND-500 double from integer
        ///
        /// ND-500 format: value = 2^(exp - 256) * M, where M = 0.1mmmmm... (binary)
        /// M is in range [0.5, 1.0) with implicit 0.1 prefix (bit at position 54)
        /// </summary>
        public static ND500Double FromInt64(long value)
        {
            if (value == 0)
                return new ND500Double(0);

            // Extract sign
            bool sign = value < 0;
            ulong absValue = sign ? (ulong)(-value) : (ulong)value;

            // Find highest set bit position (0-63)
            int highestBit = 63 - System.Numerics.BitOperations.LeadingZeroCount(absValue);

            // Calculate exponent (bias 256)
            // For ND-500: value = 2^(exp - 256) * M, where M = 0.5 + mantissa/2^55
            // Since M is in [0.5, 1.0), we need exp - 256 = highestBit + 1
            // Therefore: exp = highestBit + 256 + 1 = highestBit + 257
            int exponent = highestBit + EXPONENT_BIAS + 1;

            // Calculate mantissa: extract bits below the implicit leading 1
            // and shift them to fill the 54-bit mantissa field from the top
            // For value with highest bit at position h, the lower h bits (0 to h-1)
            // need to be placed starting at bit 53 (top of mantissa field)
            // Shift amount: 53 - (highestBit - 1) = 54 - highestBit
            ulong mantissa;
            if (highestBit <= 54)
            {
                // Value fits - shift left to align lower bits with top of mantissa
                mantissa = (absValue << (54 - highestBit)) & MANTISSA_MASK;
            }
            else
            {
                // Value larger than mantissa - shift right and lose precision
                mantissa = (absValue >> (highestBit - 54)) & MANTISSA_MASK;
            }

            // Combine sign, exponent, mantissa
            ulong result = 0;
            if (sign) result |= SIGN_MASK;
            result |= (ulong)exponent << EXPONENT_SHIFT;
            result |= mantissa;

            return new ND500Double(result);
        }

        /// <summary>
        /// Convert to integer (truncated toward zero)
        ///
        /// Per ND-500 Reference Manual 7.2.6:
        /// - Format: sign(1) | exponent(9) | mantissa(54)
        /// - Value = sign * 2^(exponent - 256) * M
        /// - M = 0.1mmmmm... (binary) where mantissa bits follow implicit 0.1
        /// - M range: 0.5 &lt;= M &lt; 1.0
        /// </summary>
        public long ToInt64()
        {
            // Check for zero (exponent = 0 means exactly zero)
            uint exponent = (uint)((_bits & EXPONENT_MASK) >> EXPONENT_SHIFT);
            if (exponent == 0)
                return 0;

            // Extract components
            bool sign = (_bits & SIGN_MASK) != 0;
            ulong mantissa = _bits & MANTISSA_MASK;

            // Calculate actual exponent (e = exponent - 256)
            int actualExp = (int)exponent - EXPONENT_BIAS;

            // Build significand with implicit bit at position 54
            // M = 0.1mmmmm... = (1 << 54 | mantissa) / 2^55
            // The implicit 1 is at bit position 54, mantissa fills bits 53-0
            const int MANTISSA_BITS = 54;
            ulong significand = (1UL << MANTISSA_BITS) | mantissa;

            // For integer conversion:
            // value = 2^actualExp * M = significand * 2^(actualExp - 55)
            // Shift amount to move binary point to position 0:
            int shift = (MANTISSA_BITS + 1) - actualExp;

            ulong intValue;
            if (shift >= 64)
            {
                // Value < 1, truncates to 0
                return 0;
            }
            else if (shift > 0)
            {
                // Normal case: shift right to get integer part
                intValue = significand >> shift;
            }
            else if (shift > -64)
            {
                // Large number: shift left
                intValue = significand << (-shift);
            }
            else
            {
                // Overflow - value too large for int64
                intValue = 0x7FFFFFFFFFFFFFFFUL;
            }

            return sign ? -(long)intValue : (long)intValue;
        }

        /// <summary>
        /// Convert to IEEE 754 double precision (for debugging)
        ///
        /// ND-500: value = 2^(exp-256) * M, where M = 0.1mmmmm... in [0.5, 1.0)
        /// IEEE:   value = 2^(exp-1023) * M, where M = 1.mmmmm... in [1.0, 2.0)
        ///
        /// Similar to single precision: ieee_exp = nd500_exp - 256 - 1 + 1023 = nd500_exp + 766
        /// </summary>
        public double ToIeee754Double()
        {
            // Converged onto the full-range native codec (NativeToDouble).
            // See docs/SYNC-FLOAT-NATIVE-REBASE.md.
            return NativeToDouble();
        }

        /// <summary>
        /// Create from IEEE 754 double precision
        ///
        /// Reverse of ToIeee754Double: nd500_exp = ieee_exp - 766
        /// </summary>
        public static ND500Double FromIeee754Double(double ieeeDouble)
        {
            // Converged onto the full-range native codec (FromDoubleNative).
            // See docs/SYNC-FLOAT-NATIVE-REBASE.md.
            return FromDoubleNative(ieeeDouble, out _, out _);
        }

        /// <summary>
        /// Full-range ND-500 NATIVE double -> host double. Mirrors the C reference
        /// nd500_native_double_to_double(). value = S * M * 2^(e_field - 256),
        /// M = 0.5 + mant/2^55 (host double keeps 52 bits so the low 2 native mantissa
        /// bits are lost), e_field==0 => 0. Reference: ND-500 Reference Manual 2.5.3.6.
        /// </summary>
        public double NativeToDouble()
        {
            uint eField = (uint)((_bits & EXPONENT_MASK) >> EXPONENT_SHIFT);
            if (eField == 0) return 0.0;
            ulong mant = _bits & MANTISSA_MASK;
            double m = 0.5 + (double)mant / 36028797018963968.0;   // 2^55
            double v = Math.ScaleB(m, (int)eField - EXPONENT_BIAS);
            return (_bits & SIGN_MASK) != 0 ? -v : v;
        }

        /// <summary>
        /// Full-range host double -&gt; ND-500 NATIVE double. Mirrors the C reference
        /// nd500_native_double_from_double(). Reports FU/FO by the native exponent range
        /// (e_field &gt; 511 =&gt; overflow -&gt; max magnitude; e_field &lt; 1 =&gt; underflow -&gt; zero,
        /// keeping sign). Reference: ND-500 Reference Manual section 2.5.3.6.
        /// </summary>
        public static ND500Double FromDoubleNative(double value, out bool overflow, out bool underflow)
        {
            overflow = false;
            underflow = false;
            if (value == 0.0) return new ND500Double(0);
            bool sign = double.IsNegative(value);
            ulong signBit = sign ? SIGN_MASK : 0ul;
            double a = Math.Abs(value);
            int e = Math.ILogB(a) + 1;
            double m = Math.ScaleB(a, -e);
            long mant = (long)Math.Round((m - 0.5) * 36028797018963968.0, MidpointRounding.AwayFromZero);
            if (mant > (long)MANTISSA_MASK) { mant = 0; e += 1; }
            int eField = e + EXPONENT_BIAS;
            if (eField > 511) { overflow = true; return new ND500Double(signBit | EXPONENT_MASK | MANTISSA_MASK); }
            if (eField < 1) { underflow = true; return new ND500Double(signBit); }
            return new ND500Double(signBit | ((ulong)eField << EXPONENT_SHIFT) | (ulong)mant);
        }

        /// <summary>
        /// Converts to single precision, truncated (the manual's "not rounded" behavior).
        /// </summary>
        /// <remarks>
        /// Both ND-500 formats share the same 9-bit bias-256 exponent, so the exponent
        /// (and sign) carry over unchanged; only the mantissa narrows from 54 to 22 bits
        /// (shift right by 32, truncating the low fraction bits). Exponent 0 stays
        /// exactly zero. The old implementation converted via <c>ToInt64()</c>/<c>FromInt32()</c>,
        /// which destroyed ALL fractional precision (2.5 D-&gt;F gave 2.0) -- same bug the
        /// C nd500x emulator had and fixed on 2026-07-09.
        /// </remarks>
        /// <returns>
        /// The value as ND-500 single precision bits, low mantissa bits truncated.
        /// </returns>
        public ND500Float ToSingle()
        {
            // Exponent 0 means exactly zero in both formats
            if ((_bits & EXPONENT_MASK) == 0)
                return new ND500Float(0);

            // sign(1) + exponent(9) occupy the top 10 bits in both formats;
            // mantissa narrows 54 -> 22 bits: drop the low 32 fraction bits (truncate)
            uint signExp = (uint)(_bits >> 54) << 22;          // top 10 bits re-anchored at bit 22
            uint mantissa = (uint)((_bits & MANTISSA_MASK) >> 32); // top 22 of 54 mantissa bits

            return new ND500Float(signExp | mantissa);
        }

        /// <summary>
        /// Creates a double from a single precision value (exact widening).
        /// </summary>
        /// <remarks>
        /// Shared 9-bit bias-256 exponent: sign + exponent carry over unchanged; the
        /// 22-bit mantissa widens to 54 bits by zero-filling the low 32 bits, so
        /// F -&gt; D -&gt; F is bit-exact. Exponent 0 stays exactly zero.
        /// </remarks>
        /// <param name="value">
        /// The ND-500 single precision value to widen.
        /// </param>
        /// <returns>
        /// The exact ND-500 double precision representation of <paramref name="value"/>.
        /// </returns>
        public static ND500Double FromSingle(ND500Float value)
        {
            uint bits = value.Bits;

            // Exponent 0 means exactly zero in both formats
            if ((bits & 0x7FC00000) == 0)
                return new ND500Double(0);

            ulong signExp = (ulong)(bits >> 22) << 54;         // top 10 bits re-anchored at bit 54
            ulong mantissa = (ulong)(bits & 0x003FFFFF) << 32; // 22 mantissa bits, zero-filled low

            return new ND500Double(signExp | mantissa);
        }

        /// <summary>
        /// Check if double is zero
        /// </summary>
        public bool IsZero => (_bits & EXPONENT_MASK) == 0;

        /// <summary>
        /// Get sign bit
        /// </summary>
        public bool IsNegative => (_bits & SIGN_MASK) != 0;

        /// <summary>
        /// Get raw bits
        /// </summary>
        public ulong Bits => _bits;

        /// <summary>
        /// Implicit conversion from ulong
        /// </summary>
        public static implicit operator ND500Double(ulong bits) => new ND500Double(bits);

        /// <summary>
        /// Implicit conversion to ulong
        /// </summary>
        public static implicit operator ulong(ND500Double d) => d._bits;

        public override string ToString()
        {
            return $"ND500Double(0x{_bits:X16}, ieee={ToIeee754Double()})";
        }
    }
}
