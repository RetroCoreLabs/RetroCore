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
    /// The divide steps of the floating point unit: a table value for 1/B, and multiplications that make the quotient better.
    /// </summary>
    /// <remarks>
    /// <para><b>The numbers between the steps</b></para>
    /// Read from 5014 sheets 4 and 5 (drawing 324155) and 5008 sheets 1 to 3 (324152). In a step that ends in SA or SP the priority encoder is off
    /// (INTERM) and the product always goes 2 places left. The bus takes bits 9 to 64 of the round adder. So SA and SP hold 56 bits without an exponent,
    /// and the highest is worth 1. Here they lie in bits 8 to 63, as the multiplier takes them. The exponent of the quotient waits in a latch of 5014.
    /// INFERRED: a SINGLE function rounds SA and SP to the same 56 bits. The course gives the rounding of a 32-bit quotient as 16 times the error of
    /// the method, half a unit of the result, which leaves no room for steps rounded to 32 bits.
    /// <para><b>The table</b></para>
    /// 8192 entries of 16 bits, addressed by the 13 bits below the leading 1 of B (5008 sheet 3). The course NEC-01 gives the rule: 1/d, where the first
    /// bit that is not in the address is 1 and the rest 0. The entry goes to the 16 highest bits of the multiplier, so it is 4/d in units of 2 to the
    /// minus 14th. INFERRED: rounded to the nearest, "the best guess" of the course. The PROMs (300-00 to 300-31) are not printed.
    /// <para><b>The correcting bits</b></para>
    /// SP is used with every bit turned round, which is the two's complement less one unit. The course says that the two's complement is used, and the
    /// PROM 038-00 on 5009 sheet 4 adds what is missing: its address has the 4 highest bits of the multiplier, and bits 5 to 8 of the product are where
    /// one unit of SP times those bits falls. NOT KNOWN: what it adds in the last step to make up for the error of the method. That is left out here, and the
    /// last bit of a quotient can be wrong for it.
    /// </remarks>
    public static class FloatDivider
    {
        // The exponent field of the numbers from 1.0 up to 2.0.
        private const int OneExponent = Float500.ExpBias + 1;

        private static readonly ushort[] s_table = CreateTable();

        /// <summary>
        /// Steps 1 and 2: a number times the table value for 1/B.
        /// </summary>
        /// <param name="most">
        /// The number, most significant half.
        /// </param>
        /// <param name="least">
        /// The number, least significant half; 0 in a SINGLE function.
        /// </param>
        /// <param name="bMost">
        /// B, most significant half.
        /// </param>
        /// <returns>
        /// What the bus has for SA or SP.
        /// </returns>
        public static ulong TimesTable(uint most, uint least, uint bMost)
        {
            ulong product = FloatMultiplier.Product(Operand(most, least), Entry(bMost), out bool sticky);
            return Intermediate(product, sticky);
        }

        /// <summary>
        /// Steps 3 and 4: a saved number times the two's complement of SP.
        /// </summary>
        /// <param name="saved">
        /// SA or SP.
        /// </param>
        /// <param name="p">
        /// SP.
        /// </param>
        /// <returns>
        /// What the bus has for SA or SP.
        /// </returns>
        public static ulong Refine(ulong saved, ulong p)
        {
            ulong product = TimesComplement(saved, p, out bool sticky);
            return Intermediate(product, sticky);
        }

        /// <summary>
        /// The last step: SA times the two's complement of SP, as a floating number.
        /// </summary>
        /// <param name="a">
        /// SA.
        /// </param>
        /// <param name="p">
        /// SP.
        /// </param>
        /// <param name="negative">
        /// The sign.
        /// </param>
        /// <param name="exponent">
        /// The exponent of A less that of B.
        /// </param>
        /// <param name="single">
        /// True to round to 32 bits.
        /// </param>
        /// <returns>
        /// The quotient and its status.
        /// </returns>
        public static FloatResult Last(ulong a, ulong p, bool negative, int exponent, bool single)
        {
            ulong product = TimesComplement(a, p, out bool sticky);
            return Normalize(product, sticky, negative, exponent, single);
        }

        /// <summary>
        /// EX,TORMULA: A times the table value for 1/B, as a floating number. It is right to about 14 bits, and the square root of the microprogram
        /// takes care of the rest itself (001762B to 001764B).
        /// </summary>
        /// <param name="aMost">
        /// A, most significant half.
        /// </param>
        /// <param name="aLeast">
        /// A, least significant half; 0 in a SINGLE function.
        /// </param>
        /// <param name="bMost">
        /// B, most significant half. The table looks at no more of it.
        /// </param>
        /// <param name="single">
        /// True to round to 32 bits.
        /// </param>
        /// <returns>
        /// The result and its status.
        /// </returns>
        public static FloatResult Estimate(uint aMost, uint aLeast, uint bMost, bool single)
        {
            ulong product = FloatMultiplier.Product(Operand(aMost, aLeast), Entry(bMost), out bool sticky);
            return Normalize(product, sticky, ((aMost ^ bMost) & Float500.Sign) != 0, Difference(aMost, bMost), single);
        }

        /// <summary>
        /// The exponent that waits in the latch from the first step to the last.
        /// </summary>
        /// <param name="aMost">
        /// A, most significant half.
        /// </param>
        /// <param name="bMost">
        /// B, most significant half.
        /// </param>
        /// <returns>
        /// The exponent of A less that of B.
        /// </returns>
        public static int Difference(uint aMost, uint bMost)
        {
            return (int)((aMost & Float500.Exp) >> 22) - (int)((bMost & Float500.Exp) >> 22);
        }

        private static ushort[] CreateTable()
        {
            ushort[] table = new ushort[8192];
            for (int address = 0; address < table.Length; address++)
            {
                uint d = (uint)((1 << 14) | (address << 1) | 1);            // 1 to 2 in units of 2 to the minus 14th
                table[address] = (ushort)(((2u << 30) + d) / (2 * d));      // 4/d in the same units, rounded
            }

            return table;
        }

        private static ulong Entry(uint bMost)
        {
            return (ulong)s_table[(bMost >> 9) & 0x1FFF] << 48;
        }

        // Exponent 0 is exactly 0 (ND-05.009.4, 7.2.5).
        private static ulong Operand(uint most, uint least)
        {
            return (most & Float500.Exp) == 0 ? 0 : FloatMultiplier.Mantissa(most, least);
        }

        private static ulong TimesComplement(ulong saved, ulong p, out bool sticky)
        {
            const ulong Bits = 0xFFFF_FFFF_FFFF_FF00;
            ulong product = FloatMultiplier.Product(~p & Bits, saved, out sticky);

            // One unit of SP times the 4 highest bits of the other number falls in bits 4 to 7. The PROM has bit 5 as its lowest.
            return product + ((((saved >> 60) + 1) >> 1) << 5);
        }

        // 1.0 is bit 62 of the product. Two places up it is bit 64, above the round adder, which is why SA and SP have the carry as their highest bit.
        private static ulong Intermediate(ulong product, bool sticky)
        {
            const ulong Half = 0x40;
            ulong kept = product >> 7;
            bool up = (product & Half) != 0 && ((kept & 1) != 0 || (product & (Half - 1)) != 0 || sticky);
            return (up ? kept + 1 : kept) << 8;
        }

        private static FloatResult Normalize(ulong product, bool sticky, bool negative, int exponent, bool single)
        {
            if (product == 0)
            {
                return new FloatResult(0, 0, true, false, false, false);
            }

            int up = BitOperations.LeadingZeroCount(product);
            return FloatRounder.Round(negative, exponent + OneExponent + 1 - up, product << up, sticky, single);
        }
    }
}
