//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The multiplier of the floating point unit, board 5011 (drawing 322511): 34 multipliers of 8 by 8 bits and the adders behind them.
    /// </summary>
    /// <remarks>
    /// <para><b>The missing part</b></para>
    /// SA and SB have 7 bytes each, 49 products. The 15 that lie lowest have no multiplier. Of the next 6 only the upper byte is added, and the
    /// lower goes to the gates on sheet 5 (STICKM). So a 64-bit product can be a little too small, and now and then the last bit is one lower than
    /// the exact product gives. A 32-bit number has only its 3 upper bytes, and all their products are there.
    /// <para><b>The correcting bits</b></para>
    /// A PROM on 5009 (038-00) can add bits 5 to 8 and 33 to 36, for the divide steps that use the inverted P. INFERRED: it gives 0 in an ordinary
    /// multiply. Bit 5 or 6 is the first bit that is rounded away, so anything else would change a number that is multiplied by 1.0. For the divide
    /// see <see cref="FloatDivider"/>.
    /// </remarks>
    public static class FloatMultiplier
    {
        private const int FractionBits = 54;

        /// <summary>
        /// Multiplies two numbers. A 32-bit number is given with 0 as its least significant half.
        /// </summary>
        /// <param name="aMost">
        /// The first operand, most significant half.
        /// </param>
        /// <param name="aLeast">
        /// The first operand, least significant half.
        /// </param>
        /// <param name="bMost">
        /// The second operand, most significant half.
        /// </param>
        /// <param name="bLeast">
        /// The second operand, least significant half.
        /// </param>
        /// <param name="single">
        /// True to round to 32 bits.
        /// </param>
        /// <returns>
        /// The result and its status.
        /// </returns>
        public static FloatResult Multiply(uint aMost, uint aLeast, uint bMost, uint bLeast, bool single)
        {
            int aExponent = (int)((aMost & Float500.Exp) >> 22);
            int bExponent = (int)((bMost & Float500.Exp) >> 22);
            if (aExponent == 0 || bExponent == 0)
            {
                return new FloatResult(0, 0, true, false, false, false);        // exponent 0 is exactly 0 (ND-05.009.4, 7.2.5)
            }

            ulong product = Product(Mantissa(aMost, aLeast), Mantissa(bMost, bLeast), out bool sticky);

            // 1.0 times 1.0 is bit 60, and a product of two mantissas is less than four times that.
            int shift = product >> 61 != 0 ? 2 : 3;
            bool sign = ((aMost ^ bMost) & Float500.Sign) != 0;
            return FloatRounder.Round(sign, aExponent + bExponent - Float500.ExpBias + 2 - shift, product << shift, sticky, single);
        }

        // SA and SB: the leading 1 in bit 62 and the 54 bits of the fraction from bit 61 down to 8.
        internal static ulong Mantissa(uint most, uint least)
        {
            return (1UL << (FractionBits + 8)) | ((ulong)(most & Float500.Mant) << 40) | ((ulong)least << 8);
        }

        // One row is one byte of SA times the bytes of SB that it has multipliers for. The lowest byte of every row has the weight of bits -8 to -1.
        internal static ulong Product(ulong sa, ulong sb, out bool sticky)
        {
            ulong row1 = ((sa >> 8) & 0xFF) * (sb >> 48);
            ulong row2 = ((sa >> 16) & 0xFF) * (sb >> 40);
            ulong row3 = ((sa >> 24) & 0xFF) * (sb >> 32);
            ulong row4 = ((sa >> 32) & 0xFF) * (sb >> 24);
            ulong row5 = ((sa >> 40) & 0xFF) * (sb >> 16);
            ulong row6 = ((sa >> 48) & 0xFF) * (sb >> 8);
            ulong row7 = (sa >> 56) * (sb >> 8);                    // SB has no byte below bit 8

            // Row 7 has no multiplier for bits -8 to -1: it begins at bit 0.
            sticky = ((row1 | row2 | row3 | row4 | row5 | row6) & 0xFF) != 0;
            return (row1 >> 8) + (row2 >> 8) + (row3 >> 8) + (row4 >> 8) + (row5 >> 8) + (row6 >> 8) + row7;
        }
    }
}
