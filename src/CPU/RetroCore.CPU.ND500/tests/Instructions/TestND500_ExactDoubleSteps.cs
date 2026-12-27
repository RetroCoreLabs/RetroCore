//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Linq;
using RetroCore.CPU.ND500.Tests.Models;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// D POLY (12.3), D REM (10.33), D INCR (10.19) and D ENTIER (10.37) on operands whose lowest
    /// mantissa bits decide the result. A D value has 55 significant bits (7.2.6: sign, 9-bit
    /// exponent field, 54 stored mantissa bits after the leading 1); a host double has 53. Until
    /// 2026-11-24 all four went through a host double, so each case below came out wrong.
    /// </summary>
    /// <remarks>
    /// D format, worked by hand from 7.2.6: value = 2**(e - 256) * 0.1mmm..., e the exponent field.
    /// 1.0 = 4040000000000000H (e = 257), its last mantissa bit is worth 2**-54; 0.5 =
    /// 4000000000000000H (e = 256, last bit 2**-55); 2.0 = 4080000000000000H (e = 258, last bit
    /// 2**-53). 2**-54 alone is e = 203 (0.5 * 2**-53): 32C0000000000000H. The sign is bit 63
    /// (sign and magnitude, 7.2.5). The same cases are in nd500x test/test_exact_double_steps.c.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_ExactDoubleSteps
    {
        private const uint SBit = 1u << 7;

        // 1 + 2**-54: one more than 1.0 in the last mantissa bit.
        private const ulong OnePlusUlp = 0x4040000000000001ul;
        private const ulong One = 0x4040000000000000ul;
        private const ulong MinusOne = 0xC040000000000000ul;
        private const ulong TwoPowMinus54 = 0x32C0000000000000ul;

        private static uint Hi(ulong d) => (uint)(d >> 32);   // the A register: high word

        private static uint Lo(ulong d) => (uint)(d & 0xFFFFFFFFul);   // the E register: low word

        private static ND500Test Case(string name, string assembly)
        {
            var assembled = RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(assembly);
            Assert.That(assembled.Success, Is.True, assembly + ": " + string.Join("; ", assembled.Errors));
            return Case(name, assembled.Bytes.Select(b => (int)b).ToArray());
        }

        // For the two instructions the assembler does not take in this form (ENTIER, an '87
        // extension it does not know; POLY with a register x and more than one coefficient).
        // Operand bytes (Appendix A): 0D0H + y is register y + 1 of the operand's type; 00H..3FH
        // is a short constant.
        private static ND500Test Case(string name, int[] bytes)
        {
            return new ND500Test
            {
                Name = name,
                Bytes = bytes,
                Initial = new ND500State { Regs = new ND500RegisterState { PC = 0x1000, ST = 0 } },
                Final = new ND500State { Regs = new ND500RegisterState { PC = 0x1000u + (uint)bytes.Length } },
            };
        }

        private static void Run(ND500Test test)
        {
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, test.Name + ": " + r);
        }

        /// <summary>
        /// 12.3: 1.0 * x + (-1.0) with x = 1 + 2**-54 is 2**-54 exactly, which D holds. A host
        /// double rounds x to 1.0 and gives 0.
        /// </summary>
        [Test]
        public void D_Poly_LastBitOfX_Survives()
        {
            // D1 POLY 0FCE4H; x = D2 (0D1H), <m> = short constant 1, c1 = D3 (0D2H), c0 = D4 (0D3H)
            ND500Test t = Case("D1 POLY D2, 1, D3, D4 with x = 1 + 2**-54", new[] { 0xFC, 0xE4, 0xD1, 0x01, 0xD2, 0xD3 });
            t.Initial.Regs.A2 = Hi(OnePlusUlp);
            t.Initial.Regs.E2 = Lo(OnePlusUlp);
            t.Initial.Regs.A3 = Hi(One);
            t.Initial.Regs.E3 = Lo(One);
            t.Initial.Regs.A4 = Hi(MinusOne);
            t.Initial.Regs.E4 = Lo(MinusOne);
            t.Final.Regs.A1 = Hi(TwoPowMinus54);
            t.Final.Regs.E1 = Lo(TwoPowMinus54);
            t.Final.Regs.ST = 0;
            Run(t);
        }

        /// <summary>
        /// 10.33: x = 1 + 2**-54, y = 1.0: x/y = x, int(x/y) = 1.0 -> q, x - q*y = 2**-54 -> Rn,
        /// every step exact in D. A host double gives remainder 0 (and Z).
        /// </summary>
        [Test]
        public void D_Rem_LastBitOfX_IsTheRemainder()
        {
            ND500Test t = Case("D1 REM D2, D3, D4 with x = 1 + 2**-54, y = 1", "D1 REM A2, A3, A4");
            t.Initial.Regs.A2 = Hi(OnePlusUlp);
            t.Initial.Regs.E2 = Lo(OnePlusUlp);
            t.Initial.Regs.A3 = Hi(One);
            t.Initial.Regs.E3 = Lo(One);
            t.Final.Regs.A1 = Hi(TwoPowMinus54);
            t.Final.Regs.E1 = Lo(TwoPowMinus54);
            t.Final.Regs.A4 = Hi(One);
            t.Final.Regs.E4 = Lo(One);
            t.Final.Regs.ST = 0;
            Run(t);
        }

        /// <summary>
        /// 10.19: -(0.5 + 2**-55) + 1 = 0.5 - 2**-55 = 2**-1 * (1 - 2**-54), exact in D: e = 255
        /// (3FC00000H in the high word) with the 54 stored mantissa bits all ones but the last:
        /// 3FFFFFFFFFFFFFFEH. A host double rounds the operand to -0.5 and gives 0.5.
        /// </summary>
        [Test]
        public void D_Incr_LastBitOfOperand_Survives()
        {
            ND500Test t = Case("D INCR D1 with -(0.5 + 2**-55)", "D INCR A1");
            t.Initial.Regs.A1 = 0xC0000000u;
            t.Initial.Regs.E1 = 0x00000001u;
            t.Final.Regs.A1 = 0x3FFFFFFFu;
            t.Final.Regs.E1 = 0xFFFFFFFEu;
            t.Final.Regs.ST = 0;
            Run(t);
        }

        /// <summary>
        /// 10.37: ENTIER of 4 - 2**-53 (40BFFFFFFFFFFFFFH: e = 258, all mantissa bits set) is 3.
        /// A host double rounds the source to 4.0 and gives 4.
        /// </summary>
        [Test]
        public void D_Entier_JustBelowFour_IsThree()
        {
            // D ENTIER 0FDC8H; source D1 (0D0H), destination W2 (0D1H)
            ND500Test t = Case("D ENTIER D1, W2 with 4 - 2**-53", new[] { 0xFD, 0xC8, 0xD0, 0xD1 });
            t.Initial.Regs.A1 = 0x40BFFFFFu;
            t.Initial.Regs.E1 = 0xFFFFFFFFu;
            t.Final.Regs.I2 = 3;
            t.Final.Regs.ST = 0;
            Run(t);
        }

        /// <summary>
        /// 10.37: ENTIER of -(1 + 2**-54) (C040000000000001H): int(source) = -1 is greater than the
        /// source, so the result is -2 (S). A host double rounds the source to -1.0 and gives -1.
        /// </summary>
        [Test]
        public void D_Entier_JustBelowMinusOne_IsMinusTwo()
        {
            ND500Test t = Case("D ENTIER D1, W2 with -(1 + 2**-54)", new[] { 0xFD, 0xC8, 0xD0, 0xD1 });
            t.Initial.Regs.A1 = 0xC0400000u;
            t.Initial.Regs.E1 = 0x00000001u;
            t.Final.Regs.I2 = 0xFFFFFFFEu;
            t.Final.Regs.ST = SBit;
            Run(t);
        }
    }
}
