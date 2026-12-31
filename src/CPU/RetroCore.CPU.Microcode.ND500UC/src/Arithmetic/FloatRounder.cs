//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The last stage of the floating point unit, board 5014 (drawing 324155), sheets 3 to 5: the round adder and the limits of the exponent.
    /// </summary>
    public static class FloatRounder
    {
        private const int LargestExponent = 511;

        /// <summary>
        /// Rounds a normalised number and puts it together.
        /// </summary>
        /// <remarks>
        /// The shifter gives 64 bits, V, with the leading 1 in bit 63. The last bit of a 64-bit number is V9 and of a 32-bit number V41. The adder adds
        /// 1 to V8 when V9 or anything below V8 is 1 (RDF), and in a SINGLE function also 1 to V40 when V41 or anything below V40 is 1 (RSF). That is
        /// the rule of ND-05.009.4, 7.2.7. All of R9 to R62 goes to the floating bus, so the least significant half of a SINGLE result has what the
        /// addition left there.
        /// </remarks>
        /// <param name="sign">
        /// True when the number is negative.
        /// </param>
        /// <param name="exponent">
        /// The exponent field.
        /// </param>
        /// <param name="v">
        /// The number, with its leading 1 in bit 63.
        /// </param>
        /// <param name="sticky">
        /// True when something below bit 0 is lost (STICKM and STICKS).
        /// </param>
        /// <param name="single">
        /// True to round to 32 bits.
        /// </param>
        /// <returns>
        /// The result and its status.
        /// </returns>
        public static FloatResult Round(bool sign, int exponent, ulong v, bool sticky, bool single)
        {
            ulong add = (v & 0x2FF) != 0 || sticky ? 1UL << 8 : 0;
            if (single && ((v & 0x2FF_FFFF_FFFF) != 0 || sticky))
            {
                add += 1UL << 40;
            }

            ulong r = v + add;
            if (r < v)
            {
                exponent++;             // carry out of bit 63: the fraction is 0
            }

            uint signBit = sign ? Float500.Sign : 0u;
            if (exponent > LargestExponent)
            {
                // The round adder is set to all ones, the least significant half too (the table on sheet 5).
                return new FloatResult(signBit | Float500.Exp | Float500.Mant, uint.MaxValue, false, sign, true, false);
            }

            if (exponent < 1)
            {
                // The only -0 there is comes from an underflow (7.2.5). The zero status is off: its gate looks at the sum before the shift, and the
                // underflow gate needs that sum to be more than 0 (5014 sheet 2, 29G and 9B).
                return new FloatResult(signBit, 0, false, sign, false, true);
            }

            return new FloatResult(signBit | ((uint)exponent << 22) | ((uint)(r >> 41) & Float500.Mant), (uint)(r >> 9), false, sign, false, false);
        }
    }
}
