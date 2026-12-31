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
    /// The functions of the floating point unit with one operand: integer part and the conversions between integer and floating number.
    /// </summary>
    /// <remarks>
    /// Read from the boards 5008 sheet 4 (drawing 324152), 5009 sheets 2 and 3 (324162) and 5014 sheets 2 to 5 (324155). A fixed exponent, 319, is put
    /// on the A side (ONEOP). The right shifter moves the operand by the difference, so that the units are in bit 0 of the adder. When the exponent of
    /// the operand is not smaller, nothing is shifted and its own exponent is kept.
    /// </remarks>
    public static class FloatConverter
    {
        // The leading 1 of a number is in bit 62 of the operand, so bit 0 is worth 1 when the exponent field is 256 + 63.
        private const int UnitsExponent = Float500.ExpBias + 63;
        private const int LeadingBit = 62;

        /// <summary>
        /// EX,INT and EX,INTR: the integer part, as a floating number.
        /// </summary>
        /// <param name="most">
        /// The operand, most significant half.
        /// </param>
        /// <param name="least">
        /// The operand, least significant half; 0 for a 32-bit number.
        /// </param>
        /// <param name="round">
        /// True for EX,INTR.
        /// </param>
        /// <param name="single">
        /// True for a 32-bit result.
        /// </param>
        /// <returns>
        /// The result and its status.
        /// </returns>
        public static FloatResult IntegerPart(uint most, uint least, bool round, bool single)
        {
            ulong size = Align(most, least, round, out int exponent, out bool lost);
            if (size == 0)
            {
                return new FloatResult(0, 0, true, false, false, false);
            }

            int leading = BitOperations.Log2(size);
            return FloatRounder.Round((most & Float500.Sign) != 0, exponent + leading - LeadingBit, size << (63 - leading), lost, single);
        }

        /// <summary>
        /// EX,CTI and EX,CTIR: a floating number to an integer.
        /// </summary>
        /// <remarks>
        /// The bus takes bits 0 to 31 of the adder. There is overflow when the bits from the sign of the data type and up are not all 0, or for a negative
        /// result not all 1. For a halfword the circuit looks no higher than bit 31 (30 when negative), and for a byte no higher than bit 15 (14).
        /// </remarks>
        /// <param name="most">
        /// The operand, most significant half.
        /// </param>
        /// <param name="least">
        /// The operand, least significant half; 0 for a 32-bit number.
        /// </param>
        /// <param name="round">
        /// True for EX,CTIR.
        /// </param>
        /// <param name="typ">
        /// The data type of the microword: 2 halfword, 3 byte, otherwise word.
        /// </param>
        /// <returns>
        /// The integer in <see cref="FloatResult.Most"/>, what the bus has below it in <see cref="FloatResult.Least"/>, and the status.
        /// </returns>
        public static FloatResult ToInteger(uint most, uint least, bool round, int typ)
        {
            ulong sum = Align(most, least, round, out _, out _);
            bool negative = sum != 0 && (most & Float500.Sign) != 0;
            ulong looked = typ switch
            {
                2 => negative ? 0x7FFF_8000UL : 0xFFFF_8000UL,
                3 => negative ? 0x7F80UL : 0xFF80UL,
                _ => 0xFFFF_FFFF_8000_0000UL,
            };
            if (negative)
            {
                sum = 0 - sum;
            }

            bool overflow = (sum & looked) != (negative ? looked : 0);
            return new FloatResult((uint)sum, (uint)(sum << 23), sum == 0, negative, overflow, false);
        }

        /// <summary>
        /// EX,CTF and EX,UCTF: an integer to a floating number of 64 bits. It always fits.
        /// </summary>
        /// <remarks>
        /// The most significant half is the 32-bit number of a SINGLE convert, with the bits that do not fit cut off. INFERRED: the PROM that gives
        /// SINGLE to the round adder (034-00) is not printed, but ND-05.009.4, 15.2 and 15.3, says that W FCONV does not round and W FCONR does, and the
        /// microprogram has W FCONR go through a DOUBLE convert and function 20B (000432B, 002762B).
        /// </remarks>
        /// <param name="value">
        /// The integer.
        /// </param>
        /// <returns>
        /// The result and its status.
        /// </returns>
        public static FloatResult FromInteger(long value)
        {
            if (value == 0)
            {
                return new FloatResult(0, 0, true, false, false, false);
            }

            ulong size = value < 0 ? 0 - (ulong)value : (ulong)value;
            int leading = BitOperations.Log2(size);
            return FloatRounder.Round(value < 0, Float500.ExpBias + 1 + leading, size << (63 - leading), false, false);
        }

        // The size of the number with the units in bit 0. A round function adds the bit below the units (CTIC = IROUND AND M99, 5009 sheet 3; the
        // carry is turned round when the adder subtracts, so it always makes the size larger).
        private static ulong Align(uint most, uint least, bool round, out int exponent, out bool lost)
        {
            int own = (int)((most & Float500.Exp) >> 22);
            exponent = Math.Max(own, UnitsExponent);
            int shift = exponent - own;

            // From 64 places on the shift count is held at 60 to 63 (RES69). INFERRED: the PAL that is told about it (036-00) clears the operand. An
            // exponent of 0 is the number 0 and is here too.
            if (shift > 63)
            {
                lost = own != 0;
                return 0;
            }

            ulong operand = (1UL << LeadingBit) | ((ulong)(most & Float500.Mant) << 40) | ((ulong)least << 8);
            ulong size = operand >> shift;
            lost = size << shift != operand;
            if (round && shift != 0)
            {
                size += (operand >> (shift - 1)) & 1;
            }

            return size;
        }
    }
}
