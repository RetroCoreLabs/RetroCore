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
    /// Floating results that are too large or too small for the format: what is stored and which status bits are on.
    /// </summary>
    /// <remarks>
    /// The rule of the reference manual (ND-05.009.4, FU and FO in the chapter on the status register): an overflow stores the largest number, an underflow stores
    /// zero, both with the sign the result would have had. The zero bit stays off after an underflow: its gate looks at the sum before the shift, and the underflow
    /// gate needs that sum to be more than 0 (drawing 5014 sheet 2, 29G and 9B).
    ///  - compare is one microword that hands both numbers to the adder and saves the status (<c>EX,DIFF</c> with <c>ST,SAVA</c> at 000024B, 001125B, 001131B
    ///    and 001134B), so it gives overflow and underflow like a subtraction.
    ///  - add, multiply and divide with two operands save the status in the word that stores the result (001110B for 32 bits, 001106B for 64 bits).
    ///  - the remainder instruction saves the status once, at the last subtraction (002124B). The divide before it (002113B to 002117B) has no <c>ST,SAVA</c>.
    ///  - the square root squares its estimate (001762B and 001767B). For the largest number the square is too large, the largest number comes back, the
    ///    difference from the operand is 0 and the estimate is never corrected.
    /// </remarks>
    [TestFixture]
    public sealed class FloatingLimitsTests
    {
        private const uint Local = 0x2000;

        /// <summary>
        /// A compare whose difference is too large or too small: overflow or underflow, the sign of the difference, and no zero.
        /// </summary>
        /// <param name="code">
        /// The instruction: F1 COMP (38), D1 COMP (3C), F COMP2 (2F) or D COMP2 (40), with the operands at B.8 and B.16.
        /// </param>
        /// <param name="register">
        /// The upper and the lower word of register 1.
        /// </param>
        /// <param name="first">
        /// The two words at B.8.
        /// </param>
        /// <param name="second">
        /// The two words at B.16.
        /// </param>
        /// <param name="status">
        /// The whole status register afterwards, hexadecimal: sign 80, underflow 2000, overflow 4000.
        /// </param>
        [TestCase(new byte[] { 0x38, 0x42 }, new uint[] { 0x7FFFFFFF, 0 }, new uint[] { 0xFFFFFFFF, 0 }, new uint[] { 0, 0 }, 0x4000u)]
        [TestCase(new byte[] { 0x38, 0x42 }, new uint[] { 0xFFFFFFFF, 0 }, new uint[] { 0x7FFFFFFF, 0 }, new uint[] { 0, 0 }, 0x4080u)]
        [TestCase(new byte[] { 0x3C, 0x42 }, new uint[] { 0x7FFFFFFF, 0xFFFFFFFF }, new uint[] { 0xFFFFFFFF, 0xFFFFFFFF }, new uint[] { 0, 0 }, 0x4000u)]
        [TestCase(new byte[] { 0x38, 0x42 }, new uint[] { 0x00800000, 0 }, new uint[] { 0x00800001, 0 }, new uint[] { 0, 0 }, 0x2080u)]
        [TestCase(new byte[] { 0x38, 0x42 }, new uint[] { 0x00800001, 0 }, new uint[] { 0x00800000, 0 }, new uint[] { 0, 0 }, 0x2000u)]
        [TestCase(new byte[] { 0x3C, 0x42 }, new uint[] { 0x00800000, 0 }, new uint[] { 0x00800000, 1 }, new uint[] { 0, 0 }, 0x2080u)]
        [TestCase(new byte[] { 0x2F, 0x42, 0x44 }, new uint[] { 0, 0 }, new uint[] { 0x7FFFFFFF, 0 }, new uint[] { 0xFFFFFFFF, 0 }, 0x4000u)]
        [TestCase(new byte[] { 0x40, 0x42, 0x44 }, new uint[] { 0, 0 }, new uint[] { 0x7FFFFFFF, 0xFFFFFFFF }, new uint[] { 0xFFFFFFFF, 0xFFFFFFFF }, 0x4000u)]
        [TestCase(new byte[] { 0x2F, 0x42, 0x44 }, new uint[] { 0, 0 }, new uint[] { 0x00800000, 0 }, new uint[] { 0x00800001, 0 }, 0x2080u)]
        public void Compare(byte[] code, uint[] register, uint[] first, uint[] second, uint status)
        {
            OracleState after = Run(code, register, [0, 0], first, second, out uint s1, out _);
            Assert.That((s1.ToString("X"), after.A[0], after.E[0]), Is.EqualTo((status.ToString("X"), register[0], register[1])));
        }

        /// <summary>
        /// A sum, a product or a quotient that is too small: zero with the sign is stored, underflow is on, and zero is off.
        /// </summary>
        /// <param name="second">
        /// The second byte of the instruction code after FC: ADD2 (56, 57), MUL2 (60, 61) or DIV2 (65, 66), the first of each for 32 bits.
        /// </param>
        /// <param name="one">
        /// The two words of register 1, the destination.
        /// </param>
        /// <param name="two">
        /// The two words of register 2.
        /// </param>
        /// <param name="most">
        /// The upper word stored in register 1.
        /// </param>
        /// <param name="status">
        /// The whole status register afterwards, hexadecimal.
        /// </param>
        [TestCase(0x56, new uint[] { 0x00800000, 0 }, new uint[] { 0x80800001, 0 }, 0x80000000u, 0x2080u)]
        [TestCase(0x60, new uint[] { 0x00800000, 0 }, new uint[] { 0x00800000, 0 }, 0u, 0x2000u)]
        [TestCase(0x65, new uint[] { 0x00800000, 0 }, new uint[] { 0x7FFFFFFF, 0 }, 0u, 0x2000u)]
        [TestCase(0x57, new uint[] { 0x00800000, 0 }, new uint[] { 0x80800000, 1 }, 0x80000000u, 0x2080u)]
        [TestCase(0x61, new uint[] { 0x00800000, 0 }, new uint[] { 0x80800000, 0 }, 0x80000000u, 0x2080u)]
        [TestCase(0x66, new uint[] { 0x80800000, 0 }, new uint[] { 0x7FFFFFFF, 0 }, 0x80000000u, 0x2080u)]
        public void TooSmall(int second, uint[] one, uint[] two, uint most, uint status)
        {
            OracleState after = Run([0xFC, (byte)second, 0xD0, 0xD1], one, two, [0, 0], [0, 0], out uint s1, out _);
            Assert.That((s1.ToString("X"), after.A[0].ToString("X"), after.E[0]), Is.EqualTo((status.ToString("X"), most.ToString("X"), 0u)));
        }

        /// <summary>
        /// D4 REM with a quotient that is too large: the largest number is stored as the quotient, the remainder is the dividend, and no status bit is on.
        /// </summary>
        /// <remarks>
        /// The largest number over the smallest. The quotient passes no word that saves the status. The last word subtracts quotient times divisor, about one half,
        /// from the dividend, which changes nothing.
        /// </remarks>
        [Test]
        public void Remainder_QuotientTooLarge()
        {
            OracleState after = Run([0xFE, 0x5F, 0x42, 0x44, 0x46], [0, 0], [0, 0], [0x7FFFFFFF, 0xFFFFFFFF], [0x00400000, 0], out uint s1, out uint[] quotient);
            Assert.That((s1, after.A[3], after.E[3], quotient[0], quotient[1]), Is.EqualTo((0u, 0x7FFFFFFFu, 0xFFFFFFFFu, 0x7FFFFFFFu, 0xFFFFFFFFu)));
        }

        /// <summary>
        /// D1 SQRT: exact for 2.0 and for a large power of two, and only the two first steps for the largest number.
        /// </summary>
        /// <param name="operand">
        /// The two words of the operand at B.8.
        /// </param>
        /// <param name="root">
        /// The two words of the result.
        /// </param>
        [TestCase(new uint[] { 0x40800000, 0 }, new uint[] { 0x405A8279, 0x99FCEF32 })]
        [TestCase(new uint[] { 0x7F800000, 0 }, new uint[] { 0x5FDA8279, 0x99FCEF32 })]
        [TestCase(new uint[] { 0x7FFFFFFF, 0xFFFFFFFF }, new uint[] { 0x601A827F, 0xC0000000 })]
        public void SquareRoot(uint[] operand, uint[] root)
        {
            OracleState after = Run([0xFC, 0xD8, 0x42], [0, 0], [0, 0], operand, [0, 0], out uint s1, out _);
            Assert.That((s1, after.A[0].ToString("X"), after.E[0].ToString("X")), Is.EqualTo((0u, root[0].ToString("X"), root[1].ToString("X"))));
        }

        // Runs one instruction with registers 1 and 2 and two 64-bit numbers at B.8 and B.16 set; gives the status and the two words at B.24.
        private static OracleState Run(byte[] code, uint[] one, uint[] two, uint[] first, uint[] second, out uint status, out uint[] third)
        {
            OracleState seed = new OracleState { B = Local };
            seed.A[0] = one[0];
            seed.E[0] = one[1];
            seed.A[1] = two[0];
            seed.E[1] = two[1];
            uint s1 = 0;
            OracleState after = OracleRunner.RunMicroOnly(code, seed,
                [new OracleRunner.MemCell(Local + 8, 4, first[0]), new OracleRunner.MemCell(Local + 12, 4, first[1]),
                    new OracleRunner.MemCell(Local + 16, 4, second[0]), new OracleRunner.MemCell(Local + 20, 4, second[1])],
                [new OracleRunner.MemCell(Local + 24, 4, 0), new OracleRunner.MemCell(Local + 28, 4, 0)], out third, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 400);
            status = s1;
            return after;
        }
    }
}
