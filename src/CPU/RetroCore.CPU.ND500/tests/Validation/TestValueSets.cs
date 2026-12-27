//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Predefined test value sets for ND-500 instruction testing
    /// Includes boundary values, edge cases, and typical values for each data type
    /// </summary>
    public static class TestValueSets
    {
        // ═══════════════════════════════════════════════════════════════════
        // STATUS REGISTER FLAGS (from InstructionValidatorRegistry.cs)
        // Per ND-500 Reference Manual Chapter 6.5
        // ═══════════════════════════════════════════════════════════════════
        public const uint ST_ZERO = 0x20;      // Bit 5: Zero flag
        public const uint ST_CARRY = 0x40;     // Bit 6: Carry/Borrow flag
        public const uint ST_SIGN = 0x80;      // Bit 7: Sign flag (negative)
        public const uint ST_OVERFLOW = 0x200; // Bit 9: Overflow flag

        // ═══════════════════════════════════════════════════════════════════
        // BYTE (BY) - 8-bit values
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Unsigned byte boundary values
        /// </summary>
        public static readonly uint[] ByteUnsigned = new uint[]
        {
            0,          // Minimum
            1,          // One (useful for increment tests)
            127,        // Max positive (signed)
            128,        // Min negative (signed) / mid unsigned
            254,        // Near max
            255         // Maximum (0xFF)
        };

        /// <summary>
        /// Signed byte boundary values (as uint for storage)
        /// </summary>
        public static readonly uint[] ByteSigned = new uint[]
        {
            0,          // Zero
            1,          // One
            127,        // Max positive
            0xFFFFFF80, // -128 (min signed)
            0xFFFFFFFF  // -1
        };

        // ═══════════════════════════════════════════════════════════════════
        // HALFWORD (H) - 16-bit values
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Unsigned halfword boundary values
        /// </summary>
        public static readonly uint[] HalfwordUnsigned = new uint[]
        {
            0,          // Minimum
            1,          // One
            32767,      // Max positive (signed) - 0x7FFF
            32768,      // Min negative (signed) - 0x8000
            65534,      // Near max - 0xFFFE
            65535       // Maximum - 0xFFFF
        };

        /// <summary>
        /// Signed halfword boundary values
        /// </summary>
        public static readonly uint[] HalfwordSigned = new uint[]
        {
            0,          // Zero
            1,          // One
            32767,      // Max positive - 0x7FFF
            0xFFFF8000, // -32768 (min signed)
            0xFFFFFFFF  // -1
        };

        // ═══════════════════════════════════════════════════════════════════
        // WORD (W) - 32-bit values
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Unsigned word boundary values
        /// </summary>
        public static readonly uint[] WordUnsigned = new uint[]
        {
            0,              // Minimum
            1,              // One
            0x7FFFFFFF,     // Max positive (signed)
            0x80000000,     // Min negative (signed)
            0xFFFFFFFE,     // Near max
            0xFFFFFFFF      // Maximum
        };

        /// <summary>
        /// Signed word boundary values
        /// </summary>
        public static readonly uint[] WordSigned = new uint[]
        {
            0,              // Zero
            1,              // One
            0x7FFFFFFF,     // Max positive (2,147,483,647)
            0x80000000,     // Min negative (-2,147,483,648)
            0xFFFFFFFF      // -1
        };

        /// <summary>
        /// Small positive values for arithmetic testing
        /// </summary>
        public static readonly uint[] WordSmallPositive = new uint[]
        {
            0, 1, 2, 5, 10, 50, 100, 255, 256, 1000
        };

        /// <summary>
        /// Power of 2 values for shift/logical testing
        /// </summary>
        public static readonly uint[] WordPowerOfTwo = new uint[]
        {
            1, 2, 4, 8, 16, 32, 64, 128, 256, 512, 1024,
            0x10000, 0x100000, 0x1000000, 0x10000000, 0x80000000
        };

        /// <summary>
        /// Alternating bit patterns for logical testing
        /// </summary>
        public static readonly uint[] WordBitPatterns = new uint[]
        {
            0x00000000,     // All zeros
            0xFFFFFFFF,     // All ones
            0x55555555,     // Alternating 01010101
            0xAAAAAAAA,     // Alternating 10101010
            0x0F0F0F0F,     // Nibble pattern
            0xF0F0F0F0,     // Inverse nibble
            0x00FF00FF,     // Byte pattern
            0xFF00FF00,     // Inverse byte
            0x0000FFFF,     // Lower half
            0xFFFF0000      // Upper half
        };

        // ═══════════════════════════════════════════════════════════════════
        // FLOAT (F) - 32-bit IEEE 754 single precision
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Float test values (as uint bit patterns)
        /// </summary>
        public static readonly uint[] FloatBitPatterns = new uint[]
        {
            0x00000000,     // +0.0
            0x80000000,     // -0.0
            0x3F800000,     // 1.0
            0xBF800000,     // -1.0
            0x40000000,     // 2.0
            0x40490FDB,     // PI (3.14159...)
            0x7F7FFFFF,     // Max finite positive
            0xFF7FFFFF,     // Max finite negative
            0x00800000,     // Min normalized positive
            0x7F800000,     // +Infinity
            0xFF800000,     // -Infinity
        };

        /// <summary>
        /// Float values as doubles for calculation
        /// </summary>
        public static readonly double[] FloatValues = new double[]
        {
            0.0, 1.0, -1.0, 2.0, 0.5, 10.0, 100.0,
            Math.PI, Math.E, 3.4028235E+38, 1.17549435E-38
        };

        // ═══════════════════════════════════════════════════════════════════
        // SHIFT/ROTATE COUNTS
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Shift counts for byte operations
        /// </summary>
        public static readonly int[] ShiftCountsByte = new int[] { 0, 1, 4, 7, 8 };

        /// <summary>
        /// Shift counts for halfword operations
        /// </summary>
        public static readonly int[] ShiftCountsHalfword = new int[] { 0, 1, 8, 15, 16 };

        /// <summary>
        /// Shift counts for word operations
        /// </summary>
        public static readonly int[] ShiftCountsWord = new int[] { 0, 1, 8, 16, 24, 31, 32 };

        // ═══════════════════════════════════════════════════════════════════
        // REGISTER INDICES
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Integer register names (I1-I4, also W1-W4, H1-H4, BY1-BY4)
        /// </summary>
        public static readonly string[] IntegerRegisters = new string[] { "I1", "I2", "I3", "I4" };

        /// <summary>
        /// Float accumulator register names (A1-A4, also F1-F4)
        /// </summary>
        public static readonly string[] FloatRegisters = new string[] { "A1", "A2", "A3", "A4" };

        /// <summary>
        /// Float extension register names (E1-E4, used with D1-D4)
        /// </summary>
        public static readonly string[] ExtensionRegisters = new string[] { "E1", "E2", "E3", "E4" };

        // ═══════════════════════════════════════════════════════════════════
        // HELPER METHODS
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Get test values for a specific data type
        /// </summary>
        public static uint[] GetValuesForDataType(string dataType)
        {
            switch (dataType.ToUpper())
            {
                case "BI":
                case "BY":
                    return ByteUnsigned;
                case "H":
                    return HalfwordUnsigned;
                case "W":
                    return WordUnsigned;
                case "F":
                    return FloatBitPatterns;
                case "D":
                    return WordUnsigned; // Use word values for double high/low
                default:
                    return WordUnsigned;
            }
        }

        /// <summary>
        /// Get type prefix for assembly (e.g., "W", "H", "BY")
        /// </summary>
        public static string GetTypePrefix(string dataType)
        {
            switch (dataType.ToUpper())
            {
                case "BI":
                    return "BI";
                case "BY":
                    return "BY";
                case "H":
                    return "H";
                case "W":
                    return "W";
                case "F":
                    return "F";
                case "D":
                    return "D";
                default:
                    return "W";
            }
        }

        /// <summary>
        /// Get register name for a data type and index (1-4)
        /// </summary>
        public static string GetRegisterName(string dataType, int index)
        {
            string prefix = GetTypePrefix(dataType);
            return $"{prefix}{index}";
        }

        /// <summary>
        /// Convert uint to signed int for display
        /// </summary>
        public static int ToSigned(uint value)
        {
            return unchecked((int)value);
        }

        /// <summary>
        /// Format value as decimal for ND-500 assembly ($ prefix)
        /// </summary>
        public static string FormatAsDecimal(uint value)
        {
            // ND-500 uses $ prefix for decimal values
            return $"${value}";
        }

        /// <summary>
        /// Get expected status flags for a result value
        /// </summary>
        public static uint GetExpectedFlags(uint result, bool checkZero = true, bool checkSign = true)
        {
            uint flags = 0;

            if (checkZero && result == 0)
                flags |= ST_ZERO;

            if (checkSign && (result & 0x80000000) != 0)
                flags |= ST_SIGN;

            return flags;
        }

        /// <summary>
        /// Get expected status flags for arithmetic operation with overflow check
        /// </summary>
        public static uint GetArithmeticFlags(uint result, bool overflow, bool carry)
        {
            uint flags = GetExpectedFlags(result);

            if (overflow)
                flags |= ST_OVERFLOW;

            if (carry)
                flags |= ST_CARRY;

            return flags;
        }
    }
}
