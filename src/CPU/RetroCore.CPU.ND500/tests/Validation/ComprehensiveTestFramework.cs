//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    // ═══════════════════════════════════════════════════════════════════════════
    // TRAP TYPES - All possible ND-500 trap conditions
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// ND-500 trap types for validation
    /// </summary>
    public enum TrapType
    {
        // One token per ND-500 status bit, named after the manual's own name for the bit
        // (ND-05.009.4 section 6.5, Table 9 and the full status bit table). The names that
        // used to cover several bits at once (IllegalOperandValue for IOV+IOS+XSE,
        // FloatException for IVO+FU+FO, AddressingError for DR+IX+PGF) are gone, and the old
        // token "Overflow" (it meant BO, bit 15) is not reused for anything.
        None = 0,                   // No trap expected
        DivisionByZero,             // DZ  (bit 12) divide by zero
        IllegalOperandValue,        // IOV (bit 16) e.g. shift count >= operand size
        IllegalOperandSpecifier,    // IOS (bit 34) e.g. constant destination, register operand to TSET
        IndexScalingError,          // XSE (bit 32) index exceeds 32 bits after post-index scaling
        BcdOverflow,                // BO  (bit 15) BCD overflow
        IntegerOverflow,            // O   (bit  9) overflow
        InvalidOperation,           // IVO (bit 11) invalid operation
        FloatingUnderflow,          // FU  (bit 13) floating underflow
        FloatingOverflow,           // FO  (bit 14) floating overflow
        StackOverflow,              // STO (bit 27)
        StackUnderflow,             // STU (bit 28)
        DescriptorRange,            // DR  (bit 25) descriptor range
        IllegalIndex,               // IX  (bit 26) illegal index (LIND, CIND)
        IllegalInstructionCode,     // IIC (bit 33) illegal instruction code
        InstructionSequenceError,   // ISE (bit 35) instruction sequence error
        ProtectViolation,           // PV  (bit 36) protect violation
        PageFault,                  // PGF (bit 38) page fault
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // COMPREHENSIVE EDGE CASE VALUES
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Comprehensive edge case value sets for full instruction testing
    /// Includes constant encoding boundaries and all data type ranges
    /// </summary>
    public static class EdgeCaseValues
    {
        // ═══════════════════════════════════════════════════════════════════
        // CONSTANT ENCODING BOUNDARIES (critical for assembler validation)
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Constant encoding boundary values
        /// Tests transitions between different encoding sizes
        /// </summary>
        public static readonly uint[] ConstantEncodingBoundaries = new uint[]
        {
            0,          // Zero (special case)
            1,          // One
            62,         // Just below 6-bit boundary
            63,         // Max 6-bit (2-byte encoding)
            64,         // Min CD prefix (3-byte encoding)
            127,        // Max signed 7-bit
            128,        // Min unsigned 8-bit upper half
            254,        // Just below 8-bit max
            255,        // Max 8-bit / Max CD prefix
            256,        // Min CE prefix (4-byte encoding)
            32767,      // Max signed 16-bit
            32768,      // Min unsigned 16-bit upper half
            65534,      // Just below 16-bit max
            65535,      // Max 16-bit / Max CE prefix
            65536,      // Min CF prefix (6-byte encoding)
            0x7FFFFFFF, // Max signed 32-bit
            0x80000000, // Min negative / MSB only
            0xFFFFFFFE, // Max - 1
            0xFFFFFFFF, // Max 32-bit / Max CF prefix
        };

        // ═══════════════════════════════════════════════════════════════════
        // BYTE (BY) - 8-bit comprehensive values
        // ═══════════════════════════════════════════════════════════════════

        public static readonly uint[] ByteComprehensive = new uint[]
        {
            0x00,       // Zero
            0x01,       // One
            0x02,       // Two (for shift tests)
            0x0F,       // Low nibble full
            0x10,       // Bit 4 only
            0x3F,       // Max 6-bit
            0x40,       // Bit 6 only
            0x55,       // Alternating 01010101
            0x7E,       // Max positive - 1
            0x7F,       // Max positive signed (127)
            0x80,       // Min negative signed (-128) / MSB
            0x81,       // -127 signed
            0xAA,       // Alternating 10101010
            0xFE,       // -2 signed / 254 unsigned
            0xFF,       // -1 signed / 255 unsigned (max)
        };

        // ═══════════════════════════════════════════════════════════════════
        // HALFWORD (H) - 16-bit comprehensive values
        // ═══════════════════════════════════════════════════════════════════

        public static readonly uint[] HalfwordComprehensive = new uint[]
        {
            0x0000,     // Zero
            0x0001,     // One
            0x003F,     // Max 6-bit
            0x0040,     // Min CD prefix
            0x00FF,     // Max byte / Max CD
            0x0100,     // Min CE prefix
            0x0FFF,     // Low 12 bits full
            0x1000,     // Bit 12 only
            0x5555,     // Alternating 0101
            0x7FFE,     // Max positive - 1
            0x7FFF,     // Max positive signed (32767)
            0x8000,     // Min negative signed (-32768) / MSB
            0x8001,     // -32767 signed
            0xAAAA,     // Alternating 1010
            0xFFFE,     // -2 signed / 65534 unsigned
            0xFFFF,     // -1 signed / 65535 unsigned (max)
        };

        // ═══════════════════════════════════════════════════════════════════
        // WORD (W) - 32-bit comprehensive values
        // ═══════════════════════════════════════════════════════════════════

        public static readonly uint[] WordComprehensive = new uint[]
        {
            0x00000000, // Zero
            0x00000001, // One
            0x00000002, // Two
            0x0000003F, // Max 6-bit (2-byte encoding)
            0x00000040, // Min CD prefix (3-byte)
            0x000000FF, // Max CD prefix
            0x00000100, // Min CE prefix (4-byte)
            0x0000FFFF, // Max CE prefix
            0x00010000, // Min CF prefix (6-byte)
            0x12345678, // Arbitrary pattern
            0x55555555, // Alternating 01
            0x7FFFFFFE, // Max positive - 1
            0x7FFFFFFF, // Max positive signed (2,147,483,647)
            0x80000000, // Min negative signed (-2,147,483,648) / MSB only
            0x80000001, // -2,147,483,647 signed
            0xAAAAAAAA, // Alternating 10
            0xFFFFFFFE, // -2 signed
            0xFFFFFFFF, // -1 signed / max unsigned
        };

        // ═══════════════════════════════════════════════════════════════════
        // SHIFT COUNTS (per data type, including trap-inducing values)
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>Byte shift counts: valid (0-7) and invalid (8+) for trap testing</summary>
        public static readonly int[] ByteShiftCounts = new int[] { 0, 1, 4, 7, 8 }; // 8 = trap

        /// <summary>Halfword shift counts: valid (0-15) and invalid (16+) for trap testing</summary>
        public static readonly int[] HalfwordShiftCounts = new int[] { 0, 1, 8, 15, 16 }; // 16 = trap

        /// <summary>Word shift counts: valid (0-31) and invalid (32+) for trap testing</summary>
        public static readonly int[] WordShiftCounts = new int[] { 0, 1, 8, 16, 24, 31, 32 }; // 32 = trap

        // ═══════════════════════════════════════════════════════════════════
        // ARITHMETIC OVERFLOW PAIRS (for overflow flag testing)
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Signed addition pairs that cause overflow
        /// (a, b) where a + b overflows
        /// </summary>
        public static readonly (uint a, uint b)[] SignedAddOverflowPairs = new (uint, uint)[]
        {
            (0x7FFFFFFF, 1),          // Max + 1 = overflow
            (0x7FFFFFFF, 0x7FFFFFFF), // Max + Max = overflow
            (0x80000000, 0x80000000), // Min + Min = overflow (wraps positive)
        };

        /// <summary>
        /// Signed subtraction pairs that cause overflow
        /// (a, b) where a - b overflows
        /// </summary>
        public static readonly (uint a, uint b)[] SignedSubOverflowPairs = new (uint, uint)[]
        {
            (0x80000000, 1),          // Min - 1 = overflow (wraps positive)
            (0x7FFFFFFF, 0xFFFFFFFF), // Max - (-1) = overflow
        };

        /// <summary>
        /// Unsigned addition pairs that cause carry
        /// (a, b) where a + b > 0xFFFFFFFF
        /// </summary>
        public static readonly (uint a, uint b)[] UnsignedAddCarryPairs = new (uint, uint)[]
        {
            (0xFFFFFFFF, 1),          // Max + 1 = carry
            (0x80000000, 0x80000000), // Half + Half = carry
            (0xFFFFFFFF, 0xFFFFFFFF), // Max + Max = carry
        };

        // ═══════════════════════════════════════════════════════════════════
        // HELPER METHODS
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Get comprehensive edge case values for a data type
        /// </summary>
        public static uint[] GetEdgeCasesForDataType(string dataType)
        {
            switch (dataType.ToUpperInvariant())
            {
                case "BI":
                case "BY":
                    return ByteComprehensive;
                case "H":
                    return HalfwordComprehensive;
                case "W":
                default:
                    return WordComprehensive;
            }
        }

        /// <summary>
        /// Get shift counts for a data type (including invalid for trap testing)
        /// </summary>
        public static int[] GetShiftCountsForDataType(string dataType)
        {
            switch (dataType.ToUpperInvariant())
            {
                case "BI":
                case "BY":
                    return ByteShiftCounts;
                case "H":
                    return HalfwordShiftCounts;
                case "W":
                default:
                    return WordShiftCounts;
            }
        }

        /// <summary>
        /// Get the maximum valid shift count for a data type
        /// </summary>
        public static int GetMaxValidShiftCount(string dataType)
        {
            switch (dataType.ToUpperInvariant())
            {
                case "BI":
                case "BY":
                    return 7;
                case "H":
                    return 15;
                case "W":
                default:
                    return 31;
            }
        }

        /// <summary>
        /// Get bit width for a data type
        /// </summary>
        public static int GetBitWidth(string dataType)
        {
            switch (dataType.ToUpperInvariant())
            {
                case "BI":
                    return 1;
                case "BY":
                    return 8;
                case "H":
                    return 16;
                case "W":
                    return 32;
                case "F":
                    return 32;
                case "D":
                    return 64;
                default:
                    return 32;
            }
        }

        /// <summary>
        /// Get max unsigned value for a data type
        /// </summary>
        public static uint GetMaxUnsigned(string dataType)
        {
            switch (dataType.ToUpperInvariant())
            {
                case "BI":
                    return 1;
                case "BY":
                    return 0xFF;
                case "H":
                    return 0xFFFF;
                case "W":
                default:
                    return 0xFFFFFFFF;
            }
        }

        /// <summary>
        /// Get max positive signed value for a data type
        /// </summary>
        public static uint GetMaxPositive(string dataType)
        {
            switch (dataType.ToUpperInvariant())
            {
                case "BY":
                    return 0x7F;
                case "H":
                    return 0x7FFF;
                case "W":
                default:
                    return 0x7FFFFFFF;
            }
        }

        /// <summary>
        /// Get min negative signed value for a data type (as unsigned representation)
        /// </summary>
        public static uint GetMinNegative(string dataType)
        {
            switch (dataType.ToUpperInvariant())
            {
                case "BY":
                    return 0x80;
                case "H":
                    return 0x8000;
                case "W":
                default:
                    return 0x80000000;
            }
        }

        /// <summary>
        /// Mask value to data type size
        /// </summary>
        public static uint MaskToSize(uint value, string dataType)
        {
            return value & GetMaxUnsigned(dataType);
        }

        /// <summary>
        /// Check if value is negative for data type (sign bit set)
        /// </summary>
        public static bool IsNegative(uint value, string dataType)
        {
            uint signBit = GetMinNegative(dataType);
            return (value & signBit) != 0;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // FLAG CALCULATOR - Computes expected status flags
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Calculates expected status flags for ND-500 operations
    /// </summary>
    public static class FlagCalculator
    {
        // Status flag bit positions
        public const uint ST_ZERO = 0x20;      // Bit 5
        public const uint ST_CARRY = 0x40;     // Bit 6
        public const uint ST_SIGN = 0x80;      // Bit 7
        public const uint ST_K = 0x100;        // Bit 8 - Key flag
        public const uint ST_OVERFLOW = 0x200; // Bit 9

        /// <summary>
        /// Calculate flags for a result value (Z and S flags)
        /// </summary>
        public static uint ForResult(uint result, string dataType = "W")
        {
            uint flags = 0;
            uint masked = EdgeCaseValues.MaskToSize(result, dataType);

            if (masked == 0)
                flags |= ST_ZERO;

            if (EdgeCaseValues.IsNegative(masked, dataType))
                flags |= ST_SIGN;

            return flags;
        }

        /// <summary>
        /// Calculate flags for addition operation
        /// </summary>
        public static uint ForAdd(uint a, uint b, string dataType = "W")
        {
            ulong sum = (ulong)a + b;
            uint result = (uint)sum;
            uint masked = EdgeCaseValues.MaskToSize(result, dataType);

            uint flags = ForResult(masked, dataType);

            // Carry: unsigned overflow
            uint maxVal = EdgeCaseValues.GetMaxUnsigned(dataType);
            if (sum > maxVal)
                flags |= ST_CARRY;

            // Overflow: signed overflow (positive + positive = negative, or negative + negative = positive)
            bool aSign = EdgeCaseValues.IsNegative(a, dataType);
            bool bSign = EdgeCaseValues.IsNegative(b, dataType);
            bool resultSign = EdgeCaseValues.IsNegative(masked, dataType);

            if (aSign == bSign && resultSign != aSign)
                flags |= ST_OVERFLOW;

            return flags;
        }

        // ═══════════════════════════════════════════════════════════════════════════════
        // ND-500 CARRY FLAG CONVENTION FOR SUBTRACTION
        // ═══════════════════════════════════════════════════════════════════════════════
        //
        // For subtraction A - B:
        //   C = 1  when A >= B (unsigned) - NO borrow occurred
        //   C = 0  when A <  B (unsigned) - borrow occurred
        //
        // PROOF from ND-500 Reference Manual (Page 194, SUBC instruction):
        //   Operation: "Rn + C - subtrahend - 1 -> Rn"
        //   This equals: Rn - subtrahend - (1 - C)
        //   If C=1 (no borrow from previous): Rn - subtrahend
        //   If C=0 (borrow from previous):    Rn - subtrahend - 1
        //
        // DO NOT CHANGE THIS WITHOUT CONSULTING THE ND-500 REFERENCE MANUAL!
        // Source: ND-05.009.4 EN ND-500 Reference Manual, Page 194
        //
        // ═══════════════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Calculate flags for subtraction operation (a - b)
        ///
        /// IMPORTANT: Uses ND-500 carry convention where C=1 means NO borrow (a >= b).
        /// Reference: ND-500 Reference Manual, Page 194 (SUBC instruction)
        /// </summary>
        public static uint ForSub(uint a, uint b, string dataType = "W")
        {
            uint result = a - b;
            uint masked = EdgeCaseValues.MaskToSize(result, dataType);

            uint flags = ForResult(masked, dataType);

            // ND-500 CARRY: C=1 means NO borrow (a >= b), C=0 means borrow (a < b)
            // See ND-500 Reference Manual Page 194 for proof.
            if (a >= b)
                flags |= ST_CARRY;

            // Overflow: signed overflow
            bool aSign = EdgeCaseValues.IsNegative(a, dataType);
            bool bSign = EdgeCaseValues.IsNegative(b, dataType);
            bool resultSign = EdgeCaseValues.IsNegative(masked, dataType);

            // Overflow if: positive - negative = negative, or negative - positive = positive
            if (aSign != bSign && resultSign != aSign)
                flags |= ST_OVERFLOW;

            return flags;
        }

        /// <summary>
        /// Calculate flags for comparison operation (COMP a, b)
        ///
        /// IMPORTANT: COMP uses "true comparison" which differs from subtraction:
        ///   - S = sign_bit XOR overflow (NOT just the sign bit)
        ///   - O flag is NOT set (overflow only used internally for S calculation)
        ///   - Z = 1 if result is zero
        ///   - C = 1 if no borrow (a >= b unsigned)
        ///
        /// Reference: ND-500 Reference Manual, Chapter 10.9
        /// "The instruction is a true comparison, hence the sign bit is changed
        ///  in case of integer overflow."
        /// </summary>
        public static uint ForCompare(uint a, uint b, string dataType = "W")
        {
            uint result = a - b;
            uint masked = EdgeCaseValues.MaskToSize(result, dataType);

            uint flags = 0;

            // Z = 1 if result is zero
            if (masked == 0)
                flags |= ST_ZERO;

            // ND-500 CARRY: C=1 means NO borrow (a >= b), C=0 means borrow (a < b)
            if (a >= b)
                flags |= ST_CARRY;

            // Calculate overflow (but DON'T set O flag - only use for S calculation)
            bool aSign = EdgeCaseValues.IsNegative(a, dataType);
            bool bSign = EdgeCaseValues.IsNegative(b, dataType);
            bool resultSign = EdgeCaseValues.IsNegative(masked, dataType);

            // Overflow if: positive - negative = negative, or negative - positive = positive
            bool overflow = (aSign != bSign && resultSign != aSign);

            // TRUE COMPARISON: S = sign_bit XOR overflow
            // This ensures correct signed comparison even with overflow
            if (resultSign != overflow)  // XOR: true if exactly one is true
                flags |= ST_SIGN;

            // NOTE: O flag is NOT set for COMP - overflow is only used internally
            return flags;
        }

        /// <summary>
        /// Calculate flags for TEST operation (test against zero)
        /// Per ND-500 Reference Manual Section 10.11:
        /// - Z set if operand = 0
        /// - S set if operand < 0
        /// - C set to 1 for integer types (BI, BY, H, W)
        /// - V cleared
        /// </summary>
        public static uint ForTest(uint value, string dataType = "W")
        {
            uint masked = EdgeCaseValues.MaskToSize(value, dataType);
            uint flags = ForResult(masked, dataType);

            // TEST sets C=1 for integer types (BI, BY, H, W)
            string upper = dataType.ToUpperInvariant();
            if (upper == "BI" || upper == "BY" || upper == "H" || upper == "W")
            {
                flags |= ST_CARRY;
            }

            // V flag is cleared (handled by starting with ForResult which doesn't set it)
            return flags;
        }

        /// <summary>
        /// Calculate flags for logical operation (AND, OR, XOR)
        /// Only Z and S flags affected
        /// </summary>
        public static uint ForLogical(uint result, string dataType = "W")
        {
            return ForResult(result, dataType);
        }

        /// <summary>
        /// Calculate flags for shift operation
        /// </summary>
        public static uint ForShift(uint result, string dataType = "W")
        {
            return ForResult(result, dataType);
        }

        /// <summary>
        /// Calculate flags for NEG operation
        /// Per ND-500 Reference Manual §10.12:
        /// - Carry is zero except when integer zero is negated
        /// - Overflow if negating MIN_VALUE
        /// </summary>
        public static uint ForNegate(uint value, string dataType = "W")
        {
            uint result = (~value) + 1;
            uint masked = EdgeCaseValues.MaskToSize(result, dataType);
            uint maskedValue = EdgeCaseValues.MaskToSize(value, dataType);

            uint flags = ForResult(masked, dataType);

            // Carry is set when negating zero (NEG(0) = ~0 + 1 = 0 with carry out)
            if (maskedValue == 0)
                flags |= ST_CARRY;

            // Overflow if negating MIN_VALUE (result doesn't fit)
            uint minNeg = EdgeCaseValues.GetMinNegative(dataType);
            if (maskedValue == minNeg)
                flags |= ST_OVERFLOW;

            return flags;
        }

        /// <summary>
        /// Calculate flags for ABS operation
        /// Per ND-500 Reference Manual Section 10.15:
        /// - result = 0 -> Z
        /// - S from the result's sign bit (the manual's "0 -> S" prose is wrong -
        ///   adjudicated against the B30 microcode; see the note in the body)
        /// - O set if negating MIN_VALUE (greatest negative integer)
        /// - C not affected
        /// </summary>
        public static uint ForAbs(uint value, string dataType = "W")
        {
            uint masked = EdgeCaseValues.MaskToSize(value, dataType);
            uint flags = 0;

            // Calculate the result (absolute value)
            uint result;
            if (!EdgeCaseValues.IsNegative(masked, dataType))
            {
                result = masked;  // Already positive
            }
            else
            {
                result = EdgeCaseValues.MaskToSize((~masked) + 1, dataType);  // Negate
            }

            // Z flag: set if result is zero
            if (result == 0)
                flags |= ST_ZERO;

            // S flag: from the RESULT's sign bit, NOT a forced 0.
            //
            // The manual Sec 10.15 prose "0 -> S" is wrong. Negating the greatest
            // negative integer overflows and the result KEEPS its top bit set, and
            // the real B30 microcode latches all four data-status bits from that
            // result (ABS completion @000264 "ALU,A-B ... D,ALU,REG37 ST,SAVA",
            // ABSF @000265). Both CPUs already do this - RetroCore's own Abs.cs
            // has "regs.ST.S = isMinNegative;" and nd500x's Abs.c carries the
            // adjudication note - so this calculator was the last place following
            // the prose, making every greatest-negative Abs case unsatisfiable.
            if (EdgeCaseValues.IsNegative(result, dataType))
                flags |= ST_SIGN;

            // O flag: set if negating MIN_VALUE (overflow case)
            uint minNeg = EdgeCaseValues.GetMinNegative(dataType);
            if (masked == minNeg)
                flags |= ST_OVERFLOW;

            return flags;
        }

        /// <summary>
        /// Calculate flags for INV (bitwise complement) operation
        /// </summary>
        public static uint ForInvert(uint value, string dataType = "W")
        {
            uint result = ~value;
            uint masked = EdgeCaseValues.MaskToSize(result, dataType);
            return ForResult(masked, dataType);
        }

        /// <summary>
        /// Calculate flags for MUL (multiplication) operation
        /// Per ND-500 Reference Manual: MUL sets Z, S, O (NOT CARRY)
        /// Overflow (O): "upper half of double-length result ≠ sign extension of lower half"
        ///
        /// IMPORTANT: Operands are first masked/sign-extended to data type size before multiplication
        /// </summary>
        public static uint ForMul(uint a, uint b, string dataType = "W")
        {
            // First mask operands to data type (this is what the CPU does)
            int bitWidth = EdgeCaseValues.GetBitWidth(dataType);
            uint maskedA = EdgeCaseValues.MaskToSize(a, dataType);
            uint maskedB = EdgeCaseValues.MaskToSize(b, dataType);

            // Sign-extend the masked operands for signed multiplication
            long signedA = SignExtend(maskedA, bitWidth);
            long signedB = SignExtend(maskedB, bitWidth);
            long signedResult = signedA * signedB;

            // Get the low part (the actual result stored in register)
            uint resultMasked = EdgeCaseValues.MaskToSize((uint)signedResult, dataType);

            // Calculate Z and S flags based on masked result
            uint flags = ForResult(resultMasked, dataType);

            // Check for signed overflow: upper half ≠ sign extension of lower half
            // For byte: result fits in signed byte (-128 to 127)
            // For halfword: result fits in signed halfword (-32768 to 32767)
            // For word: result fits in signed word (-2147483648 to 2147483647)
            bool overflow = false;
            switch (dataType.ToUpperInvariant())
            {
                case "BI":
                case "BY":
                    // Signed byte range: -128 to 127
                    overflow = signedResult < -128 || signedResult > 127;
                    break;
                case "H":
                    // Signed halfword range: -32768 to 32767
                    overflow = signedResult < -32768 || signedResult > 32767;
                    break;
                case "W":
                default:
                    // Signed word range: -2147483648 to 2147483647
                    overflow = signedResult < -2147483648L || signedResult > 2147483647L;
                    break;
            }

            if (overflow)
            {
                flags |= ST_OVERFLOW;
            }

            // NOTE: Multiplication does NOT set CARRY flag (per reference manual)
            return flags;
        }

        /// <summary>
        /// Calculate flags for UMUL (unsigned multiplication) operation
        /// Per ND-500 Reference Manual: UMUL sets Z, S, O (NOT CARRY)
        /// Overflow (O): "upper part != 0" (differs from signed MUL)
        /// </summary>
        public static uint ForUMul(uint a, uint b, string dataType = "W")
        {
            // Unsigned multiplication - full 64-bit result
            ulong fullResult = (ulong)a * b;
            uint resultLow = (uint)(fullResult & 0xFFFFFFFF);
            uint resultHigh = (uint)(fullResult >> 32);

            // For UMUL, result stored is always the low 32 bits
            uint flags = ForResult(resultLow, dataType);

            // Unsigned overflow: upper part != 0
            if (resultHigh != 0)
            {
                flags |= ST_OVERFLOW;
            }

            // NOTE: UMUL does NOT set CARRY flag (per reference manual)
            return flags;
        }

        /// <summary>
        /// Sign-extend a value from a given bit width to long
        /// </summary>
        private static long SignExtend(uint value, int bitWidth)
        {
            if (bitWidth >= 32)
            {
                // 32-bit: just cast to signed int then to long
                return (int)value;
            }

            uint signBit = 1u << (bitWidth - 1);
            if ((value & signBit) != 0)
            {
                // Value is negative - sign extend by setting high bits
                // Use long arithmetic to avoid shift overflow
                long result = value;
                long extendMask = ~((1L << bitWidth) - 1);
                return result | extendMask;
            }
            return value;
        }

        /// <summary>
        /// Calculate expected result and flags for increment
        /// </summary>
        public static (uint result, uint flags) ForIncrement(uint value, string dataType = "W")
        {
            uint result = value + 1;
            uint masked = EdgeCaseValues.MaskToSize(result, dataType);
            uint flags = ForAdd(value, 1, dataType);
            return (masked, flags);
        }

        /// <summary>
        /// Calculate expected result and flags for decrement
        /// </summary>
        public static (uint result, uint flags) ForDecrement(uint value, string dataType = "W")
        {
            uint result = value - 1;
            uint masked = EdgeCaseValues.MaskToSize(result, dataType);
            uint flags = ForSub(value, 1, dataType);
            return (masked, flags);
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // COMPREHENSIVE TEST SCENARIO - Enhanced with trap expectations
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Enhanced test scenario with trap expectations and comprehensive validation
    /// </summary>
    public class ComprehensiveTestScenario
    {
        /// <summary>Unique test identifier</summary>
        public string Id { get; set; }

        /// <summary>Human-readable test name</summary>
        public string Name { get; set; }

        /// <summary>Test description</summary>
        public string Description { get; set; }

        /// <summary>Instruction mnemonic</summary>
        public string Mnemonic { get; set; }

        /// <summary>Instruction class (ARITHMETIC, LOGICAL, etc.)</summary>
        public string InstructionClass { get; set; }

        /// <summary>Data type prefix (W, H, BY, F, D)</summary>
        public string DataType { get; set; }

        /// <summary>Variant number from instructions.json</summary>
        public int VariantNumber { get; set; }

        /// <summary>Opcode hex string</summary>
        public string Opcode { get; set; }

        /// <summary>Assembly source code</summary>
        public string Assembly { get; set; }

        /// <summary>Expected machine code bytes (null if not validating encoding)</summary>
        public byte[] ExpectedBytes { get; set; }

        /// <summary>Initial CPU state</summary>
        public Dictionary<string, uint> InitialRegisters { get; set; }

        /// <summary>Initial memory state [address] = value</summary>
        public Dictionary<uint, uint> InitialMemory { get; set; }

        /// <summary>Expected final CPU state (only registers that should be validated)</summary>
        public Dictionary<string, uint> ExpectedRegisters { get; set; }

        /// <summary>Expected final memory state</summary>
        public Dictionary<uint, uint> ExpectedMemory { get; set; }

        /// <summary>
        /// Page Used / Written In Page table bits, page -> bit. Initial: the table is cleared and
        /// these set; expected: only these pages are checked. Null when the case does not use them.
        /// </summary>
        public Dictionary<uint, uint> InitialPgu { get; set; }
        public Dictionary<uint, uint> InitialWip { get; set; }
        public Dictionary<uint, uint> ExpectedPgu { get; set; }
        public Dictionary<uint, uint> ExpectedWip { get; set; }

        /// <summary>
        /// ND-100 memory to pre-populate for I/O instruction testing (RIOM).
        /// Key: ND-100 word address, Value: 16-bit halfword value.
        /// Physical address: cpu->nd100_memory_offset + (nd100_addr * 2)
        /// </summary>
        public Dictionary<uint, ushort> Nd100Memory { get; set; }

        /// <summary>
        /// Expected ND-100 memory state after instruction execution.
        /// Used to validate that RIOM doesn't corrupt source memory.
        /// Key: ND-100 word address, Value: 16-bit halfword value.
        /// </summary>
        public Dictionary<uint, ushort> ExpectedNd100Memory { get; set; }

        /// <summary>
        /// PROGRAM SPACE initial memory [address] = value.
        /// Separate from InitialMemory (data space) for testing instructions that
        /// must distinguish between program and data address spaces.
        ///
        /// On ND-500, program and data use separate capability tables (PMON vs DMON).
        /// This is critical for CALL/CALLG which must read entry opcodes from PROGRAM space.
        ///
        /// Key: Virtual address, Value: Byte value (0-255)
        /// Reference: ND-500 Reference Manual, Chapter 2 (Memory Architecture)
        /// </summary>
        public Dictionary<uint, uint> InitialProgramMemory { get; set; }

        /// <summary>
        /// PROGRAM SPACE expected memory after execution.
        /// Used to validate writes to program space (rare but possible with system instructions).
        /// </summary>
        public Dictionary<uint, uint> ExpectedProgramMemory { get; set; }

        /// <summary>Expected status flags (validated separately for clarity)</summary>
        public uint ExpectedFlags { get; set; }

        /// <summary>Expected trap type (None if no trap expected)</summary>
        public TrapType ExpectedTrap { get; set; }

        /// <summary>
        /// EXACT ND-500 trap condition bits expected, or 0 for "not pinned".
        /// </summary>
        /// <remarks>
        /// <see cref="ExpectedTrap"/> names one status bit per token (ND-05.009.4
        /// section 6.5). It used to be a five-token enum that lumped several bits
        /// together (FloatException for IVO(11), FU(13) and FO(14); IllegalOperandValue
        /// for both IOV(16) and IOS(34)) and had no token for O(9), integer overflow. Setting this pins the
        /// exact condition, which is the difference 19 real wrong-trap bugs turned
        /// on. Bits 0..41, so the value is lossless as a JSON number.
        /// </remarks>
        public ulong ExpectedTrapBits { get; set; }

        /// <summary>
        /// ST1 bits the runners do not compare for this case (exported as "stUnchecked"); 0 = all
        /// compared. Set only for a value ND-05.009.4 leaves open, e.g. C and O after a float
        /// divide by zero (6.5.1), O after W HCONV of a word that does not fit a halfword (15.2
        /// "may cause").
        /// </summary>
        public uint StUnchecked { get; set; }

        /// <summary>Whether to validate that NO trap occurred (for normal tests)</summary>
        public bool ValidateNoTrap { get; set; } = true;

        /// <summary>Test category for grouping (e.g., "EdgeCase", "Overflow", "Trap")</summary>
        public string Category { get; set; }

        /// <summary>Tags for filtering</summary>
        public List<string> Tags { get; set; }

        /// <summary>
        /// Indicates this test requires CALL context setup (PendingCallReturnAddress).
        /// ENT* instructions must be preceded by CALL to avoid ISE trap.
        /// Test framework should set up appropriate call context before executing.
        /// </summary>
        public bool RequiresCallContext { get; set; }

        /// <summary>
        /// How many instructions the runner executes. 1 for every case except trap delivery,
        /// which runs the trapping instruction and then the handler's ENTT.
        /// </summary>
        public int MaxInstructions { get; set; } = 1;

        public ComprehensiveTestScenario()
        {
            InitialRegisters = new Dictionary<string, uint>();
            InitialMemory = new Dictionary<uint, uint>();
            ExpectedRegisters = new Dictionary<string, uint>();
            ExpectedMemory = new Dictionary<uint, uint>();
            Nd100Memory = new Dictionary<uint, ushort>();
            ExpectedNd100Memory = new Dictionary<uint, ushort>();
            InitialProgramMemory = new Dictionary<uint, uint>();
            ExpectedProgramMemory = new Dictionary<uint, uint>();
            Tags = new List<string>();
            ExpectedTrap = TrapType.None;
        }

        /// <summary>
        /// Copy every field, and a deep copy of every collection, from <paramref name="source"/>.
        /// Shared by the negative-test clone and the flag-preset twins, so a field added to the
        /// scenario is copied by both or by neither.
        /// </summary>
        public void CopyFrom(ComprehensiveTestScenario source)
        {
            Id = source.Id;
            Name = source.Name;
            Description = source.Description;
            Mnemonic = source.Mnemonic;
            InstructionClass = source.InstructionClass;
            DataType = source.DataType;
            VariantNumber = source.VariantNumber;
            Opcode = source.Opcode;
            Assembly = source.Assembly;
            ExpectedBytes = source.ExpectedBytes;
            ExpectedFlags = source.ExpectedFlags;
            ExpectedTrap = source.ExpectedTrap;
            ExpectedTrapBits = source.ExpectedTrapBits;
            StUnchecked = source.StUnchecked;
            ValidateNoTrap = source.ValidateNoTrap;
            Category = source.Category;
            RequiresCallContext = source.RequiresCallContext;
            MaxInstructions = source.MaxInstructions;

            foreach (var kvp in source.InitialRegisters)
                InitialRegisters[kvp.Key] = kvp.Value;
            foreach (var kvp in source.InitialMemory)
                InitialMemory[kvp.Key] = kvp.Value;
            foreach (var kvp in source.ExpectedRegisters)
                ExpectedRegisters[kvp.Key] = kvp.Value;
            foreach (var kvp in source.ExpectedMemory)
                ExpectedMemory[kvp.Key] = kvp.Value;
            InitialPgu = source.InitialPgu == null ? null : new Dictionary<uint, uint>(source.InitialPgu);
            InitialWip = source.InitialWip == null ? null : new Dictionary<uint, uint>(source.InitialWip);
            ExpectedPgu = source.ExpectedPgu == null ? null : new Dictionary<uint, uint>(source.ExpectedPgu);
            ExpectedWip = source.ExpectedWip == null ? null : new Dictionary<uint, uint>(source.ExpectedWip);
            foreach (var kvp in source.Nd100Memory)
                Nd100Memory[kvp.Key] = kvp.Value;
            foreach (var kvp in source.InitialProgramMemory)
                InitialProgramMemory[kvp.Key] = kvp.Value;
            foreach (var kvp in source.ExpectedProgramMemory)
                ExpectedProgramMemory[kvp.Key] = kvp.Value;
            foreach (var kvp in source.ExpectedNd100Memory)
                ExpectedNd100Memory[kvp.Key] = kvp.Value;
            foreach (var tag in source.Tags)
                Tags.Add(tag);
        }

        /// <summary>
        /// Generate unique ID from components
        /// </summary>
        public void GenerateId()
        {
            Id = $"{Mnemonic}_{DataType}_{VariantNumber}_{Category}_{Name}".Replace(" ", "_");
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // NEGATIVE TEST SCENARIO - For "expected-to-fail" tests
    // Verifies the test framework correctly detects validation failures
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Negative test scenario: an intentionally incorrect test that SHOULD fail.
    /// If the test framework reports this test as PASSED, there's a bug in the framework.
    /// Used to verify that test validation actually catches errors (prevents false positives).
    /// </summary>
    public class NegativeTestScenario : ComprehensiveTestScenario
    {
        /// <summary>Marks this as a negative test (expected to fail)</summary>
        public bool IsNegativeTest { get; set; } = true;

        /// <summary>
        /// Type of intentional error injected:
        /// - "wrong_flag": Expected flags are incorrect
        /// - "wrong_register": Expected register value is incorrect
        /// - "wrong_memory": Expected memory value is incorrect
        /// - "wrong_pc": Expected PC is incorrect
        /// </summary>
        public string NegativeTestType { get; set; }

        /// <summary>
        /// Which field should fail validation:
        /// - "st", "st:Z", "st:C", "st:S", "st:K", "st:O" for status register
        /// - "i1", "i2", "i3", "i4" for integer registers
        /// - "a1", "e1", etc. for float registers
        /// - "pc" for program counter
        /// - "ram:0x1000" for memory at specific address
        /// </summary>
        public string ExpectedValidationFailure { get; set; }

        /// <summary>
        /// The correct value that was intentionally changed
        /// Useful for debugging when negative tests unexpectedly pass
        /// </summary>
        public uint CorrectValue { get; set; }

        /// <summary>
        /// The wrong value that was injected
        /// </summary>
        public uint WrongValue { get; set; }
    }

    /// <summary>
    /// Helper class for generating negative tests from positive tests.
    /// Negative tests verify that the test framework correctly detects failures.
    /// </summary>
    public static class NegativeTestGenerator
    {
        private static readonly Random _random = new Random(42); // Fixed seed for reproducibility

        /// <summary>
        /// Generate negative test variants from a list of positive tests.
        /// Samples a percentage of tests and creates wrong-value variants.
        /// Ensures at least one negative test per unique instruction category.
        /// </summary>
        /// <param name="positiveTests">List of valid positive tests</param>
        /// <param name="sampleRate">Fraction of tests to convert (0.0 to 1.0)</param>
        /// <param name="ensurePerCategory">If true, ensures at least one negative test per mnemonic</param>
        /// <returns>List of negative tests that should fail validation</returns>
        public static List<NegativeTestScenario> GenerateNegativeTests(
            List<ComprehensiveTestScenario> positiveTests,
            double sampleRate = 0.1,
            bool ensurePerCategory = true)
        {
            var negatives = new List<NegativeTestScenario>();
            var coveredCategories = new HashSet<string>();

            // First pass: ensure at least one negative test per category
            // We track covered categories by NAME PREFIX to ensure each test name category gets coverage
            if (ensurePerCategory)
            {
                // Group tests by test name category (first part of name before underscore)
                // This is the primary grouping that matches what users see in test output
                var byNameCategory = positiveTests
                    .Where(t => !string.IsNullOrEmpty(t.Name))
                    .GroupBy(t => t.Name.Split('_')[0])
                    .ToDictionary(g => g.Key, g => g.ToList());

                foreach (var kvp in byNameCategory)
                {
                    string mnemonic = kvp.Key;
                    var testsForMnemonic = kvp.Value;

                    // Try to create at least one negative test for this mnemonic
                    bool createdNegative = false;

                    foreach (var test in testsForMnemonic)
                    {
                        // Try flag test first (preferred)
                        if (test.ExpectedRegisters.ContainsKey("st"))
                        {
                            var wrongFlagTest = CreateWrongFlagTest(test);
                            if (wrongFlagTest != null)
                            {
                                negatives.Add(wrongFlagTest);
                                coveredCategories.Add(mnemonic);
                                createdNegative = true;
                                break;
                            }
                        }
                    }

                    // If no flag test possible, try register test
                    if (!createdNegative)
                    {
                        foreach (var test in testsForMnemonic)
                        {
                            // Try various registers - comprehensive list covering all possible outputs
                            // NOTE: DO NOT use "pc" - PC is calculated separately and testing wrong PC is meaningless
                            // Priority order: commonly modified registers first
                            foreach (var reg in new[] { "i1", "i2", "i3", "i4", "a1", "a2", "a3", "a4",
                                                        "e1", "e2", "e3", "e4", "tos", "b", "l", "r",
                                                        "ll", "hl", "tha" })
                            {
                                if (test.ExpectedRegisters.ContainsKey(reg))
                                {
                                    var wrongRegTest = CreateWrongRegisterTest(test, reg);
                                    if (wrongRegTest != null)
                                    {
                                        negatives.Add(wrongRegTest);
                                        coveredCategories.Add(mnemonic);
                                        createdNegative = true;
                                        break;
                                    }
                                }
                            }
                            if (createdNegative) break;
                        }
                    }

                    // If still no test, try memory test
                    if (!createdNegative)
                    {
                        foreach (var test in testsForMnemonic)
                        {
                            if (test.ExpectedMemory != null && test.ExpectedMemory.Count > 0)
                            {
                                var firstAddr = test.ExpectedMemory.Keys.First();
                                var wrongMemTest = CreateWrongMemoryTest(test, firstAddr);
                                if (wrongMemTest != null)
                                {
                                    negatives.Add(wrongMemTest);
                                    coveredCategories.Add(mnemonic);
                                    createdNegative = true;
                                    break;
                                }
                            }
                        }
                    }
                }
            }

            // Second pass: sample additional tests at specified rate
            foreach (var test in positiveTests)
            {
                // Sample at specified rate
                if (_random.NextDouble() >= sampleRate)
                    continue;

                // Generate wrong flag variant if test validates flags
                if (test.ExpectedRegisters.ContainsKey("st"))
                {
                    var wrongFlagTest = CreateWrongFlagTest(test);
                    if (wrongFlagTest != null)
                        negatives.Add(wrongFlagTest);
                }

                // Generate wrong register variant if test validates I1
                if (test.ExpectedRegisters.ContainsKey("i1"))
                {
                    var wrongRegTest = CreateWrongRegisterTest(test, "i1");
                    if (wrongRegTest != null)
                        negatives.Add(wrongRegTest);
                }
            }

            return negatives;
        }

        /// <summary>
        /// Create a negative test by flipping one flag bit in the expected ST register.
        /// The test should fail because the actual flags won't match the (wrong) expected.
        /// </summary>
        public static NegativeTestScenario CreateWrongFlagTest(ComprehensiveTestScenario baseTest)
        {
            if (!baseTest.ExpectedRegisters.ContainsKey("st"))
                return null;

            var negative = CloneAsNegative(baseTest);
            uint correctSt = baseTest.ExpectedRegisters["st"];

            // Flip one flag bit to create incorrect expectation
            // Try Z, C, S, K, O in order, flip first one that gives different value
            uint[] flagBits = { FlagCalculator.ST_ZERO, FlagCalculator.ST_CARRY,
                               FlagCalculator.ST_SIGN, FlagCalculator.ST_K, FlagCalculator.ST_OVERFLOW };
            string[] flagNames = { "Z", "C", "S", "K", "O" };

            for (int i = 0; i < flagBits.Length; i++)
            {
                uint wrongSt = correctSt ^ flagBits[i]; // Flip this bit
                if (wrongSt != correctSt)
                {
                    negative.ExpectedRegisters["st"] = wrongSt;
                    negative.NegativeTestType = "wrong_flag";
                    negative.ExpectedValidationFailure = $"st:{flagNames[i]}";
                    negative.CorrectValue = correctSt;
                    negative.WrongValue = wrongSt;
                    negative.Name = $"{baseTest.Name}_NegativeTest_Wrong{flagNames[i]}Flag";
                    negative.Category = "NegativeTest";
                    negative.Tags.Add("negative_test");
                    negative.Tags.Add($"wrong_{flagNames[i].ToLower()}_flag");
                    negative.GenerateId();
                    return negative;
                }
            }

            return null;
        }

        /// <summary>
        /// Create a negative test by changing the expected register value.
        /// The test should fail because actual register won't match (wrong) expected.
        /// </summary>
        public static NegativeTestScenario CreateWrongRegisterTest(
            ComprehensiveTestScenario baseTest,
            string registerName)
        {
            if (!baseTest.ExpectedRegisters.ContainsKey(registerName))
                return null;

            var negative = CloneAsNegative(baseTest);
            uint correctValue = baseTest.ExpectedRegisters[registerName];

            // Create wrong value: XOR with pattern or increment
            uint wrongValue = correctValue ^ 0x12345678;
            if (wrongValue == correctValue)
                wrongValue = correctValue + 1;

            negative.ExpectedRegisters[registerName] = wrongValue;
            negative.NegativeTestType = "wrong_register";
            negative.ExpectedValidationFailure = registerName;
            negative.CorrectValue = correctValue;
            negative.WrongValue = wrongValue;
            negative.Name = $"{baseTest.Name}_NegativeTest_Wrong{registerName.ToUpper()}";
            negative.Category = "NegativeTest";
            negative.Tags.Add("negative_test");
            negative.Tags.Add($"wrong_{registerName}");
            negative.GenerateId();

            return negative;
        }

        /// <summary>
        /// Create a negative test by changing expected memory value.
        /// </summary>
        public static NegativeTestScenario CreateWrongMemoryTest(
            ComprehensiveTestScenario baseTest,
            uint address)
        {
            if (!baseTest.ExpectedMemory.ContainsKey(address))
                return null;

            var negative = CloneAsNegative(baseTest);
            uint correctValue = baseTest.ExpectedMemory[address];

            // Create wrong value
            uint wrongValue = (correctValue + 1) & 0xFF; // Keep in byte range

            negative.ExpectedMemory[address] = wrongValue;
            negative.NegativeTestType = "wrong_memory";
            negative.ExpectedValidationFailure = $"ram:0x{address:X8}";
            negative.CorrectValue = correctValue;
            negative.WrongValue = wrongValue;
            negative.Name = $"{baseTest.Name}_NegativeTest_WrongMem0x{address:X}";
            negative.Category = "NegativeTest";
            negative.Tags.Add("negative_test");
            negative.Tags.Add("wrong_memory");
            negative.GenerateId();

            return negative;
        }

        /// <summary>
        /// Clone a positive test scenario as a negative test scenario.
        /// </summary>
        private static NegativeTestScenario CloneAsNegative(ComprehensiveTestScenario source)
        {
            var negative = new NegativeTestScenario();
            negative.CopyFrom(source);
            negative.IsNegativeTest = true;
            return negative;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // VARIANT-DRIVEN GENERATOR BASE
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Base class for comprehensive variant-driven test generation
    /// Iterates ALL variants from instructions.json
    /// </summary>
    public abstract class VariantDrivenGenerator
    {
        /// <summary>Instruction class this generator handles</summary>
        public abstract string InstructionClass { get; }

        /// <summary>Default PC for test execution</summary>
        protected const uint DefaultPC = 0x1000;

        /// <summary>
        /// Integer data types supported for standard integer operations
        /// </summary>
        protected static readonly string[] IntegerDataTypes = { "BY", "H", "W" };

        /// <summary>
        /// Check if a data type is a supported integer type
        /// </summary>
        protected static bool IsIntegerDataType(string dataType)
        {
            string upper = dataType.ToUpperInvariant();
            return upper == "BY" || upper == "H" || upper == "W";
        }

        /// <summary>
        /// Get data type from variant number.
        /// Standard mapping: 0=BY, 1=H, 2=W, 3=F, 4=D
        /// Each opcode variant encodes a specific data type.
        /// </summary>
        protected static string GetDataTypeFromVariant(int variantNumber)
        {
            switch (variantNumber)
            {
                case 0: return "BY";
                case 1: return "H";
                case 2: return "W";
                case 3: return "F";
                case 4: return "D";
                default: return "W"; // Default to word for unknown variants
            }
        }

        /// <summary>
        /// The data type of a variant: its explicit dataType from instructions.json, or for an
        /// instruction without one the legacy VariantNumber table.
        /// </summary>
        protected static string DataTypeOf(InstructionSpec variant) =>
            !string.IsNullOrEmpty(variant.DataType) ? variant.DataType : GetDataTypeFromVariant(variant.VariantNumber);

        /// <summary>
        /// Calculate data type from position in the variants list.
        /// Variants are ordered: first N are BY, next N are H, etc.
        /// where N = variants.Count / TotalVariants (typically 4 for register variants).
        /// </summary>
        protected static string GetDataTypeFromListPosition(int listIndex, int variantsCount, int totalDataTypes)
        {
            if (totalDataTypes <= 0 || variantsCount <= 0)
                return "W"; // Default fallback

            // Calculate how many register variants per data type
            int registersPerType = variantsCount / totalDataTypes;
            if (registersPerType <= 0)
                registersPerType = 1;

            // Calculate which data type this variant belongs to
            int dataTypeIndex = listIndex / registersPerType;

            return GetDataTypeFromVariant(dataTypeIndex);
        }

        /// <summary>
        /// Generate test scenarios for ALL variants of a mnemonic.
        /// Each variant's opcode encodes a specific data type in VariantNumber field.
        /// 0=BY, 1=H, 2=W, 3=F, 4=D
        /// </summary>
        public virtual List<ComprehensiveTestScenario> GenerateForMnemonic(string mnemonic, List<InstructionSpec> variants)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            for (int v = 0; v < variants.Count; v++)
            {
                var variant = variants[v];

                string dataType = DataTypeOf(variant);

                // Skip non-integer types (F, D) - these need special handling
                if (!IsIntegerDataType(dataType))
                    continue;

                scenarios.AddRange(GenerateForVariant(variant, dataType));
            }

            return scenarios;
        }

        /// <summary>
        /// Generate test scenarios for a specific variant and data type
        /// Override in derived classes
        /// </summary>
        protected abstract List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec variant, string dataType);

        /// <summary>
        /// Generate edge case scenarios for all values
        /// </summary>
        protected List<ComprehensiveTestScenario> GenerateEdgeCaseScenarios(
            InstructionSpec variant,
            string dataType,
            Func<uint, ComprehensiveTestScenario> scenarioFactory)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            for (int i = 0; i < edgeCases.Length; i++)
            {
                var scenario = scenarioFactory(edgeCases[i]);
                if (scenario != null)
                {
                    scenario.DataType = dataType;
                    scenario.Mnemonic = variant.Mnemonic;
                    scenario.InstructionClass = variant.Class;
                    scenario.VariantNumber = variant.VariantNumber;
                    scenario.Opcode = variant.Opcode;
                    scenario.GenerateId();
                    scenarios.Add(scenario);
                }
            }

            return scenarios;
        }

        /// <summary>
        /// Create a basic scenario with common setup
        /// </summary>
        protected ComprehensiveTestScenario CreateScenario(
            string name,
            string category,
            string assembly,
            uint initialValue,
            uint expectedResult,
            uint expectedFlags,
            string dataType,
            TrapType expectedTrap = TrapType.None)
        {
            var scenario = new ComprehensiveTestScenario
            {
                Name = name,
                Category = category,
                Assembly = assembly,
                DataType = dataType,
                ExpectedFlags = expectedFlags,
                ExpectedTrap = expectedTrap,
                ValidateNoTrap = expectedTrap == TrapType.None,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialValue;

            if (expectedTrap == TrapType.None)
            {
                scenario.ExpectedRegisters["i1"] = expectedResult;
                scenario.ExpectedRegisters["st"] = expectedFlags;
            }

            return scenario;
        }

        #region Memory Setup Helpers

        /// <summary>
        /// Get byte count for a data type
        /// </summary>
        protected int GetBytesForDataType(string dataType)
        {
            switch (dataType.ToUpperInvariant())
            {
                case "BY": return 1;
                case "H": return 2;
                case "W": return 4;
                case "F": return 4;
                case "D": return 8;
                default: return 4;
            }
        }

        /// <summary>
        /// Setup initial memory with DEADBEEF pattern for store validation.
        /// This allows detecting if wrong number of bytes are written.
        /// </summary>
        protected void SetupInitialMemoryPattern(ComprehensiveTestScenario scenario, uint address, string dataType)
        {
            byte[] pattern = { 0xDE, 0xAD, 0xBE, 0xEF, 0xDE, 0xAD, 0xBE, 0xEF };
            int bytes = GetBytesForDataType(dataType);
            // Always setup 8 bytes so we can detect over-writes
            for (int i = 0; i < 8; i++)
            {
                scenario.InitialMemory[address + (uint)i] = pattern[i];
            }
        }

        /// <summary>
        /// Setup expected memory after store operation (BIG ENDIAN - high byte first).
        /// Only the bytes for the data type should change; rest stay as DEADBEEF.
        /// </summary>
        protected void SetupExpectedMemoryStore(ComprehensiveTestScenario scenario, uint address, uint value, string dataType)
        {
            int bytes = GetBytesForDataType(dataType);
            byte[] pattern = { 0xDE, 0xAD, 0xBE, 0xEF, 0xDE, 0xAD, 0xBE, 0xEF };

            // Write value bytes (big-endian: high byte first)
            for (int i = 0; i < bytes; i++)
            {
                int shift = (bytes - 1 - i) * 8;
                scenario.ExpectedMemory[address + (uint)i] = (value >> shift) & 0xFF;
            }

            // Remaining bytes should be unchanged (DEADBEEF pattern continues)
            for (int i = bytes; i < 8; i++)
            {
                scenario.ExpectedMemory[address + (uint)i] = pattern[i];
            }
        }

        /// <summary>
        /// Setup initial memory with specific value for load operation (BIG ENDIAN).
        /// </summary>
        protected void SetupInitialMemoryValue(ComprehensiveTestScenario scenario, uint address, uint value, string dataType)
        {
            int bytes = GetBytesForDataType(dataType);

            // Write value bytes (big-endian: high byte first)
            for (int i = 0; i < bytes; i++)
            {
                int shift = (bytes - 1 - i) * 8;
                scenario.InitialMemory[address + (uint)i] = (value >> shift) & 0xFF;
            }
        }

        /// <summary>
        /// Setup expected memory unchanged after load operation (memory should not change on read).
        /// </summary>
        protected void SetupExpectedMemoryUnchanged(ComprehensiveTestScenario scenario, uint address, uint value, string dataType)
        {
            int bytes = GetBytesForDataType(dataType);

            // Memory should be same as initial
            for (int i = 0; i < bytes; i++)
            {
                int shift = (bytes - 1 - i) * 8;
                scenario.ExpectedMemory[address + (uint)i] = (value >> shift) & 0xFF;
            }
        }

        #endregion

        #region Addressing Mode Test Helpers

        /// <summary>
        /// Default base address for memory tests (B register value)
        /// </summary>
        protected const uint DefaultBaseAddress = 0x10000;

        /// <summary>
        /// Default memory address for absolute addressing tests
        /// </summary>
        protected const uint DefaultAbsoluteAddress = 0x20000;

        /// <summary>
        /// Generate assembly syntax for an operand using a specific addressing mode.
        /// </summary>
        /// <param name="dataType">Data type prefix (BY, H, W, F, D)</param>
        /// <param name="regNum">Destination register number (1-4)</param>
        /// <param name="mode">Addressing mode info</param>
        /// <param name="displacement">Displacement value</param>
        /// <param name="indexReg">Index register number for post-indexed modes (1-4)</param>
        /// <param name="absoluteAddr">Absolute address for ABSOLUTE modes</param>
        /// <param name="constantValue">Constant value for CONSTANT modes</param>
        /// <returns>Assembly operand string</returns>
        protected string GenerateModeOperand(
            AddressingModeInfo mode,
            uint displacement = 0,
            int indexReg = 1,
            uint absoluteAddr = 0,
            uint constantValue = 0)
        {
            // Note: POST-INDEXED modes use trailing '+' syntax, not (rN) syntax
            // The index register is implicit from the instruction prefix (w1, w2, etc.)
            return mode.Name switch
            {
                "CONSTANT_SHORT" => $"${constantValue}",
                "CONSTANT" => $"${constantValue}",
                "REGISTER" => $"i{indexReg}",
                "LOCAL_SHORT" => $"b.{displacement}",
                "LOCAL" => $"b.{displacement}",
                "LOCAL_PI" => $"b.{displacement}+",  // Trailing + for post-indexed
                "LOCAL_IND" => $"@b.{displacement}",
                "LOCAL_IND_PI" => $"@b.{displacement}+",  // Trailing + for indirect post-indexed
                "RECORD_SHORT" => $"r.{displacement}",
                "RECORD" => $"r.{displacement}",
                "PREINDEXED" => $"r{indexReg}.({displacement})",  // Pre-indexed: r1.(N)
                // Absolute modes carry no displacement field (manual 8.10/8.11: ea = a, and
                // ea = a + p*(Rn)), so the address named here is the one the data was placed
                // at: CalculateEffectiveAddress puts it at base + displacement. The plain form
                // used "$0x..", which this assembler reads as a CONSTANT, not an address.
                "ABSOLUTE" => $"0x{absoluteAddr + displacement:X}",
                "ABSOLUTE_PI" => $"0x{absoluteAddr + displacement:X}+",  // Trailing + for post-indexed
                "DESCRIPTOR" => $"DESC(r{indexReg})",
                _ => $"${constantValue}"  // Default to constant
            };
        }

        /// <summary>
        /// Generate a load instruction assembly string with addressing mode
        /// Example: "w1 := b.0+" for LOCAL_PI mode (post-indexed, uses I1)
        /// </summary>
        protected string GenerateLoadAssembly(
            string dataType,
            int destReg,
            AddressingModeInfo mode,
            uint displacement = 0,
            int indexReg = 2,
            uint absoluteAddr = 0,
            uint constantValue = 0)
        {
            string prefix = dataType.ToLowerInvariant();
            string operand = GenerateModeOperand(mode, displacement, indexReg, absoluteAddr, constantValue);
            return $"{prefix}{destReg} := {operand}";
        }

        /// <summary>
        /// Generate a store instruction assembly string with addressing mode
        /// Example: "w1 =: b.0+" for LOCAL_PI mode (post-indexed, uses I1)
        /// </summary>
        protected string GenerateStoreAssembly(
            string dataType,
            int srcReg,
            AddressingModeInfo mode,
            uint displacement = 0,
            int indexReg = 2,
            uint absoluteAddr = 0)
        {
            string prefix = dataType.ToLowerInvariant();
            string operand = GenerateModeOperand(mode, displacement, indexReg, absoluteAddr, 0);
            return $"{prefix}{srcReg} =: {operand}";
        }

        /// <summary>
        /// Generate a binary operation assembly string with addressing mode operand
        /// Example: "w1 + b.0+" for ADD with LOCAL_PI operand (post-indexed, uses I1)
        /// </summary>
        protected string GenerateBinaryOpAssembly(
            string dataType,
            int destReg,
            string operation,
            AddressingModeInfo mode,
            uint displacement = 0,
            int indexReg = 2,
            uint absoluteAddr = 0,
            uint constantValue = 0)
        {
            string prefix = dataType.ToLowerInvariant();
            string operand = GenerateModeOperand(mode, displacement, indexReg, absoluteAddr, constantValue);
            return $"{prefix}{destReg} {operation} {operand}";
        }

        /// <summary>
        /// Setup CPU registers required for an addressing mode
        /// </summary>
        protected void SetupModeRegisters(
            ComprehensiveTestScenario scenario,
            AddressingModeInfo mode,
            uint baseAddress,
            int indexValue,
            int indexReg = 2)
        {
            if (mode.RequiresBaseRegister)
                scenario.InitialRegisters["b"] = baseAddress;

            if (mode.RequiresRecordRegister)
                scenario.InitialRegisters["r"] = baseAddress;

            if (mode.RequiresIndexRegister)
                scenario.InitialRegisters[$"i{indexReg}"] = (uint)indexValue;
        }

        /// <summary>
        /// Calculate effective address for an addressing mode
        /// </summary>
        protected uint CalculateEffectiveAddress(
            AddressingModeInfo mode,
            string dataType,
            uint baseAddress,
            uint displacement,
            int indexValue)
        {
            if (mode.IsIndirect)
            {
                // For indirect modes, the pointer at (base + displacement) contains the target base
                // We use DefaultAbsoluteAddress as the fixed pointer value
                uint targetBase = DefaultAbsoluteAddress;

                if (mode.IsPostIndexed)
                {
                    // Post-indexed: target = pointer_value + index * scale
                    return AddressingModeInfo.CalculateEffectiveAddress(
                        targetBase, 0, indexValue, dataType);
                }
                else
                {
                    // Plain indirect: target = pointer_value
                    return targetBase;
                }
            }
            else if (mode.IsPostIndexed)
            {
                // Direct post-indexed: base + displacement + index * scale
                return AddressingModeInfo.CalculateEffectiveAddress(
                    baseAddress, displacement, indexValue, dataType);
            }

            // Direct: base + displacement
            return baseAddress + displacement;
        }

        /// <summary>
        /// Calculate effective address and bit position for BIT addressing
        /// Returns (byte_address, bit_position) where bit_position = 7 - (index % 8)
        /// </summary>
        protected (uint byteAddr, int bitPos) CalculateBitEffectiveAddress(
            uint baseAddress,
            uint displacement,
            int indexValue)
        {
            return AddressingModeInfo.CalculateBitAddress(baseAddress, displacement, indexValue);
        }

        /// <summary>
        /// Setup initial memory for a load operation with specific value
        /// Handles indirect modes by setting up the pointer chain
        /// </summary>
        protected void SetupMemoryForLoad(
            ComprehensiveTestScenario scenario,
            AddressingModeInfo mode,
            string dataType,
            uint baseAddress,
            uint displacement,
            int indexValue,
            uint valueToLoad)
        {
            uint effectiveAddr = CalculateEffectiveAddress(mode, dataType, baseAddress, displacement, indexValue);

            if (mode.IsIndirect)
            {
                // For indirect modes, set up pointer at base+displacement
                uint pointerAddr = baseAddress + displacement;

                // The pointer value is the BASE address (before post-indexing)
                // For indirect post-indexed: CPU loads pointer, THEN adds index * scale
                uint pointerValue = DefaultAbsoluteAddress;

                // Calculate target address where the actual data will be
                uint targetAddr = DefaultAbsoluteAddress;
                if (mode.IsPostIndexed)
                {
                    // Post-indexed: target = pointer_value + index * scale
                    targetAddr = AddressingModeInfo.CalculateEffectiveAddress(
                        DefaultAbsoluteAddress, 0, indexValue, dataType);
                }

                // Store pointer value (the BASE address, not including index)
                SetupInitialMemoryValue(scenario, pointerAddr, pointerValue, "W");
                // Store actual value at final target address (including index offset)
                SetupInitialMemoryValue(scenario, targetAddr, valueToLoad, dataType);
            }
            else
            {
                // Direct memory access
                SetupInitialMemoryValue(scenario, effectiveAddr, valueToLoad, dataType);
            }
        }

        /// <summary>
        /// Get subset of addressing modes appropriate for an instruction.
        /// Filters out modes that don't make sense (e.g., CONSTANT for destinations)
        /// </summary>
        protected IEnumerable<AddressingModeInfo> GetApplicableModes(
            bool isSource,
            bool includeConstants = true,
            bool includeRegisters = false)  // Usually tested separately
        {
            var modes = isSource
                ? AddressingModeTestMatrix.GetSourceModes()
                : AddressingModeTestMatrix.GetDestinationModes();

            if (!includeConstants)
                modes = modes.Where(m => m.Name != "CONSTANT" && m.Name != "CONSTANT_SHORT");

            if (!includeRegisters)
                modes = modes.Where(m => m.Name != "REGISTER");

            return modes;
        }

        /// <summary>
        /// Get index values appropriate for a data type and mode
        /// BIT type uses more values to test all bit positions
        /// </summary>
        protected int[] GetIndexValuesForTest(string dataType, AddressingModeInfo mode)
        {
            if (!mode.IsPostIndexed)
                return new[] { 0 };  // Non-indexed modes don't use index

            return AddressingModeTestMatrix.GetIndexValuesForDataType(dataType);
        }

        /// <summary>
        /// Get displacement values to test for a mode
        /// Uses stratified sampling based on mode priority
        /// </summary>
        protected int[] GetDisplacementsForTest(AddressingModeInfo mode)
        {
            int count = AddressingModeTestMatrix.GetTestCountForPriority(mode.Priority);
            return mode.EdgeCaseDisplacements.Take(count).ToArray();
        }

        #endregion
    }
}
