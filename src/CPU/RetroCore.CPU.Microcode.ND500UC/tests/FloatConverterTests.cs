//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The conversions between whole numbers and floating numbers, run as instructions through the microprogram.
    /// </summary>
    /// <remarks>
    /// What is expected is read from the boards 5008, 5009 and 5014 (drawings 324152, 324162 and 324155) and from ND-05.009.4, 10.34, 10.35, 15.2 and
    /// 15.3. A floating number is written as its exponent field and its 54 bits of fraction.
    /// </remarks>
    [TestFixture]
    public class FloatConverterTests
    {
        private const uint Unused = 0x55555555;

        private static (uint Most, uint Least) Number(bool negative, int exponent, ulong fraction)
        {
            return ((negative ? 0x80000000u : 0u) | ((uint)exponent << 22) | (uint)(fraction >> 32), (uint)fraction);
        }

        private static OracleState Run(byte[] code, uint most, uint least)
        {
            OracleState seed = new OracleState();
            seed.X[0] = most;
            seed.A[0] = most;
            seed.E[0] = least;
            seed.X[1] = Unused;
            seed.A[1] = Unused;
            return OracleRunner.RunMicroOnly(code, seed, null, null, out _, budgetOverride: 512);
        }

        /// <summary>
        /// Floating number to integer. CONV cuts the fraction off. CONR adds the bit below the units to the size of the number (CTIC, 5009 sheet 3), so
        /// a half goes away from zero for both signs. The bus takes the low 32 bits, and there is overflow when bits 31 to 63 are not all equal to the
        /// sign (5014 sheet 2). The sign is that of the whole number, not of the 32 bits.
        /// </summary>
        /// <param name="second">
        /// The second byte of the operation code.
        /// </param>
        /// <param name="first">
        /// The first byte of the operation code.
        /// </param>
        /// <param name="negative">
        /// The sign.
        /// </param>
        /// <param name="exponent">
        /// The exponent field; 256 is for numbers from 0.5 up to 1.
        /// </param>
        /// <param name="fraction">
        /// The 54 bits of the fraction. An F instruction takes the 22 highest.
        /// </param>
        /// <param name="result">
        /// The integer.
        /// </param>
        /// <param name="sign">
        /// Data status S. It is the sign of the integer that is stored, also after an overflow (ND-05.009.4, 6.5.1; trap board 5109 sheet 3, 23B).
        /// </param>
        /// <param name="overflow">
        /// Data status O.
        /// </param>
        [TestCase(0xFD, 0x5B, false, 258, 0x10000000000000ul, 2u, false, false)]            // F WCONV 2.5
        [TestCase(0xFD, 0x5B, true, 258, 0x10000000000000ul, 0xFFFFFFFEu, true, false)]     // -2.5
        [TestCase(0xFE, 0x74, false, 258, 0x10000000000000ul, 3u, false, false)]            // F WCONR 2.5
        [TestCase(0xFE, 0x74, true, 258, 0x10000000000000ul, 0xFFFFFFFDu, true, false)]     // -2.5
        [TestCase(0xFE, 0x74, false, 256, 0ul, 1u, false, false)]                           // 0.5
        [TestCase(0xFE, 0x74, false, 255, 0x3FFFFF00000000ul, 0u, false, false)]            // the number below 0.5
        [TestCase(0xFE, 0x72, true, 258, 0x10000000000000ul, 0xFFFFFFFDu, true, false)]     // F HCONR -2.5
        [TestCase(0xFE, 0x70, true, 258, 0x10000000000000ul, 0xFFFFFFFDu, true, false)]     // F BYCONR -2.5
        [TestCase(0xFE, 0x75, false, 258, 0x0FFFFFFFFFFFFFul, 2u, false, false)]            // D WCONR, the number below 2.5
        [TestCase(0xFE, 0x75, false, 258, 0x10000000000000ul, 3u, false, false)]            // D WCONR 2.5
        [TestCase(0xFE, 0x73, false, 258, 0x10000000000000ul, 3u, false, false)]            // D HCONR 2.5
        [TestCase(0xFE, 0x71, false, 258, 0x10000000000000ul, 3u, false, false)]            // D BYCONR 2.5
        [TestCase(0xFE, 0x75, false, 287, 0x3FFFFFFF800000ul, 0x80000000u, true, true)]    // D WCONR 2147483647.5: the rounding overflows
        [TestCase(0xFD, 0x60, false, 287, 0x3FFFFFFF800000ul, 0x7FFFFFFFu, false, false)]   // D WCONV 2147483647.5
        [TestCase(0xFD, 0x5B, false, 288, 0ul, 0x80000000u, true, true)]                   // F WCONV 2 to the 31st
        [TestCase(0xFD, 0x5B, true, 288, 0ul, 0x80000000u, true, false)]                    // the lowest integer
        [TestCase(0xFD, 0x5B, false, 289, 0ul, 0u, false, true)]                            // 2 to the 32nd
        [TestCase(0xFD, 0x5B, false, 289, 0x20000000000000ul, 0x80000000u, true, true)]    // 1.5 times that
        [TestCase(0xFD, 0x5B, true, 290, 0x08000000000000ul, 0xC0000000u, true, true)]      // -9 times 2 to the 30th
        public void ToInteger(int first, int second, bool negative, int exponent, ulong fraction, uint result, bool sign, bool overflow)
        {
            (uint most, uint least) = Number(negative, exponent, fraction);
            OracleState after = Run([(byte)first, (byte)second, 0xD0, 0xD1], most, least);
            uint width = second is 0x72 or 0x73 ? 0xFFFFu : second is 0x70 or 0x71 ? 0xFFu : uint.MaxValue;
            Assert.That((after.X[1] & width, after.Sgn != 0, after.Ovfl != 0), Is.EqualTo((result & width, sign, overflow)), $"0x{after.X[1]:X8}");
        }

        /// <summary>
        /// The integer part, still a floating number. INT cuts and INTR rounds as CONR does. All 55 bits are kept.
        /// </summary>
        /// <param name="operation">
        /// The second byte of the operation code; the result goes to register 2.
        /// </param>
        /// <param name="negative">
        /// The sign.
        /// </param>
        /// <param name="exponent">
        /// The exponent field.
        /// </param>
        /// <param name="fraction">
        /// The fraction.
        /// </param>
        /// <param name="resultExponent">
        /// The exponent field of the result.
        /// </param>
        /// <param name="resultFraction">
        /// The fraction of the result.
        /// </param>
        [TestCase(0x61, false, 258, 0x10000000000000ul, 258, 0ul)]                          // F INT 2.5
        [TestCase(0x69, false, 258, 0x10000000000000ul, 258, 0x20000000000000ul)]           // F INTR 2.5
        [TestCase(0x69, true, 258, 0x10000000000000ul, 258, 0x20000000000000ul)]            // F INTR -2.5
        [TestCase(0x69, false, 258, 0x38000000000000ul, 259, 0ul)]                          // F INTR 3.75
        [TestCase(0x61, true, 400, 0x12345600000000ul, 400, 0x12345600000000ul)]            // no fraction left
        [TestCase(0x65, false, 310, 1ul, 310, 0ul)]                                         // D INT 2 to the 53rd + 0.5
        [TestCase(0x65, true, 310, 3ul, 310, 2ul)]                                          // -(2 to the 53rd + 1.5)
        [TestCase(0x6D, false, 310, 1ul, 310, 2ul)]                                         // D INTR 2 to the 53rd + 0.5
        [TestCase(0x6D, false, 310, 0x3FFFFFFFFFFFFFul, 311, 0ul)]                          // carry to the next power of two
        [TestCase(0x6D, true, 311, 0x3FFFFFFFFFFFFFul, 311, 0x3FFFFFFFFFFFFFul)]            // the last bit is worth 1
        [TestCase(0x65, false, 511, 0x3FFFFFFFFFFFFFul, 511, 0x3FFFFFFFFFFFFFul)]           // the largest number
        public void IntegerPart(int operation, bool negative, int exponent, ulong fraction, int resultExponent, ulong resultFraction)
        {
            bool isDouble = (operation & 4) != 0;
            (uint most, uint least) = Number(negative, exponent, fraction);
            (uint expectedMost, uint expectedLeast) = Number(negative, resultExponent, resultFraction);
            OracleState after = Run([0xFE, (byte)operation, 0xD0], most, least);
            Assert.That((after.A[1], after.Zro != 0, after.Sgn != 0, after.Ovfl != 0), Is.EqualTo((expectedMost, false, negative, false)), $"0x{after.A[1]:X8}");
            if (isDouble)
            {
                Assert.That(after.E[1], Is.EqualTo(expectedLeast));
            }
        }

        /// <summary>
        /// To a 32-bit number. FCONV does not round (ND-05.009.4, 15.2): W FCONV is a SINGLE convert of its own and D FCONV stores the most significant
        /// half of a 64-bit number. FCONR goes through function 20B, which rounds as a sum does: a half to the even number.
        /// </summary>
        /// <param name="first">
        /// The first byte of the operation code.
        /// </param>
        /// <param name="second">
        /// The second byte of the operation code.
        /// </param>
        /// <param name="most">
        /// The integer, or the most significant half of the floating number.
        /// </param>
        /// <param name="least">
        /// The least significant half of the floating number.
        /// </param>
        /// <param name="result">
        /// The 32-bit number.
        /// </param>
        [TestCase(0xFD, 0x56, 0x01000003u, 0u, 0x46400000u)]            // W FCONV: 25 bits, two do not fit
        [TestCase(0xFE, 0x83, 0x01000003u, 0u, 0x46400001u)]            // W FCONR
        [TestCase(0xFE, 0x83, 0x01000002u, 0u, 0x46400000u)]            // a half, to the even number
        [TestCase(0xFE, 0x83, 0x01000006u, 0u, 0x46400002u)]
        [TestCase(0xFE, 0x83, 0xFFFFFFFFu, 0u, 0xC0400000u)]            // -1
        [TestCase(0xFD, 0x61, 0x40400000u, 0xFFFFFFFEu, 0x40400000u)]   // D FCONV
        [TestCase(0xFD, 0x61, 0x40400000u, 0xFFFFFFFFu, 0x40400001u)]   // the microprogram adds 1 to the last bit first (002756B)
        [TestCase(0xFE, 0x84, 0x40400000u, 0x80000000u, 0x40400000u)]   // D FCONR, a half
        [TestCase(0xFE, 0x84, 0x40400001u, 0x80000000u, 0x40400002u)]
        [TestCase(0xFE, 0x84, 0x40400000u, 0x80000001u, 0x40400001u)]
        public void ToSingle(int first, int second, uint most, uint least, uint result)
        {
            OracleState after = Run([(byte)first, (byte)second, 0xD0, 0xD1], most, least);
            Assert.That(after.A[1], Is.EqualTo(result), $"0x{after.A[1]:X8}");
        }
    }
}
