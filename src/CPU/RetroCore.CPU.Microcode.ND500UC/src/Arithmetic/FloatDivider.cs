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
    /// one unit of SP times those bits falls.
    /// <para><b>The correcting bits of the last step: CALCULATED, not read from the chip</b></para>
    /// Nobody has read the PROM. In the last step its address is the 3 highest bits of the product, the highest bit of B below the leading 1, the two bits of B
    /// below the table address, and SINGLE (5009 sheet 4). Those are the numbers that the error of the method depends on: it is largest at the ends of a table step, and NEC-01 says
    /// that it always goes the same way "and therefore compensation has been introduced". So an entry here is the largest error there is at its address, rounded up:
    ///  - the missing unit of SP, which is one more than the 3 bits of the product in units of bit 5.
    ///  - the error of the method, the quotient times the distance from 1 of SP, squared once (32 bits, units of bit 33) or twice (64 bits, units of bit 5).
    /// Norsk Data's own quotients (test program DESMODUR) limit nine of the entries, and the calculated ones are inside all nine. Other amounts are inside them
    /// too, so the last bit of a 64-bit quotient can still be another than that of the machine.
    /// </remarks>
    public static class FloatDivider
    {
        // The exponent field of the numbers from 1.0 up to 2.0.
        private const int OneExponent = Float500.ExpBias + 1;

        // SA and SP have 56 bits.
        private const ulong SavedBits = 0xFFFF_FFFF_FFFF_FF00;

        private static readonly ushort[] s_table = CreateTable();

        // What the last step adds: bits 0 to 2 of the index are bits 60 to 62 of the product, 3 and 4 the bits of B below the table address, 5 the highest bit of B, 6 SINGLE.
        private static readonly ulong[] s_lastStep = CreateLastStep();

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
        /// <param name="bMost">
        /// B, most significant half.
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
        public static FloatResult Last(ulong a, ulong p, uint bMost, bool negative, int exponent, bool single)
        {
            ulong product = FloatMultiplier.Product(~p & SavedBits, a, out bool sticky);
            uint address = (uint)(product >> 60) & 7 | (bMost >> 7 & 3) << 3 | (bMost >> 21 & 1) << 5 | (single ? 0x40u : 0);
            product += s_lastStep[address];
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

        private static ulong[] CreateLastStep()
        {
            ulong[] table = new ulong[128];
            for (int address = 0; address < table.Length; address++)
            {
                int product = address & 7;
                if (product == 0)
                {
                    continue;                       // only 0 divided by something: any other product is at least a quarter
                }

                // The largest quotient at this address is (product + 1) / 4. SP is at most 2 to the minus 14th from 1 at the ends of a table step when B is 1.0, and half that
                // in the two quarters round the middle. It goes down with B, which is at least 1.5 when its highest bit is on.
                bool ends = ((address >> 3) & 3) is 0 or 3;
                bool single = (address & 0x40) != 0;
                double distance = (ends ? 1.0 : 0.5) / ((address & 0x20) != 0 ? 1.5 : 1.0);
                double squared = distance * distance;
                double method = (product + 1) * 0.5 * (single ? squared : squared * squared);
                table[address] = single
                    ? ((ulong)Math.Ceiling(method) << 33) + ((ulong)(product + 1) << 5)
                    : (ulong)Math.Ceiling(product + 1 + method) << 5;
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
            ulong product = FloatMultiplier.Product(~p & SavedBits, saved, out sticky);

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
