//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Tests.Models;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// ND-05.009.4 6.5.1, DZ: "A division with zero will leave the largest possible value in the
    /// destination with the sign of the dividend, unless the dividend is also zero. Zero divided by
    /// zero gives a result of zero." An operand with exponent field 0 is zero (7.2.5). The largest
    /// float is exponent field 511 with an all-ones mantissa (7FFFFFFFH, 7FFFFFFF FFFFFFFFH for D).
    /// F1 / A2 is 7CH D1H, D1 / A2 is E8H D1H. The manual does not say what a floating divide by
    /// zero does to C and O, so the cases leave them out of the compare (stUnchecked = C | O) and
    /// each case runs twice, once with C and O clear before and once with both set. Every other
    /// ST bit is compared.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_FloatDivideByZeroResult
    {
        private const uint ZBit = 1u << 5;
        private const uint SBit = 1u << 7;
        private const uint DzBit = 1u << 12;
        private const uint CBit = 1u << 6;
        private const uint OBit = 1u << 9;

        // name, opcode byte, double, dividend high, dividend low, expected high, expected low, ST
        private static readonly object[] Cases =
        {
            new object[] { "F 1.0 / 0", 0x7C, false, 0x40400000u, 0u, 0x7FFFFFFFu, 0u, DzBit },
            new object[] { "F -1.0 / 0", 0x7C, false, 0xC0400000u, 0u, 0xFFFFFFFFu, 0u, SBit | DzBit },
            new object[] { "F 0 / 0", 0x7C, false, 0u, 0u, 0u, 0u, ZBit | DzBit },
            new object[] { "D 1.0 / 0", 0xE8, true, 0x40400000u, 0u, 0x7FFFFFFFu, 0xFFFFFFFFu, DzBit },
            new object[] { "D -1.0 / 0", 0xE8, true, 0xC0400000u, 0u, 0xFFFFFFFFu, 0xFFFFFFFFu, SBit | DzBit },
        };

        [TestCaseSource(nameof(Cases))]
        public void FloatDivideByZero_StoresLargestWithDividendSign(string name, int opcode, bool isDouble,
            uint aHigh, uint aLow, uint wantHigh, uint wantLow, uint wantSt)
        {
            Run(name + ", C and O clear before", opcode, isDouble, 0u, aHigh, aLow, wantHigh, wantLow, wantSt);
            Run(name + ", C and O set before", opcode, isDouble, CBit | OBit, aHigh, aLow, wantHigh, wantLow, wantSt);
        }

        private static void Run(string name, int opcode, bool isDouble, uint initialSt,
            uint aHigh, uint aLow, uint wantHigh, uint wantLow, uint wantSt)
        {
            ND500Test test = new ND500Test
            {
                Name = name,
                Bytes = new[] { opcode, 0xD1 },
                Initial = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1000, ST = initialSt, A1 = aHigh, A2 = 0 },
                },
                Final = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1002, A1 = wantHigh, ST = wantSt },
                },
                ExpectedTrap = "DivisionByZero",
                ExpectedTrapBits = DzBit,
                StUnchecked = CBit | OBit,
            };
            if (isDouble)
            {
                test.Initial.Regs.E1 = aLow;
                test.Initial.Regs.E2 = 0;
                test.Final.Regs.E1 = wantLow;
            }
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, name + ": " + r);
        }
    }
}
