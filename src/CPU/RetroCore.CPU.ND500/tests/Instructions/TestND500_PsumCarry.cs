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
    /// ND-05.009.4 11.20 PSUM, "x * y + Rn -> Rn", data status bits: "carry from most significant
    /// bit -> C (integer)". The carry out of the top bit of the add is set by the low bits of the
    /// two addends only. BY1 PSUM R1, R2 (0FCF8H, operands D0 D1): R1 = R1 * R2 + R1.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_PsumCarry
    {
        private const uint ZBit = 1u << 5;
        private const uint CBit = 1u << 6;
        private const uint OBit = 1u << 9;

        // name, I1, I2, expected I1, expected ST
        private static readonly object[] Cases =
        {
            // 10 * -1 = 0xF6, 0xF6 + 0x0A = 0x100: the byte add carries, result 0.
            new object[] { "10 * -1 + 10", 0x0Au, 0xFFu, 0x00u, ZBit | CBit },
            // 10 * 0x55 = 0x352, low byte 0x52; 0x52 + 0x0A = 0x5C: no carry; product overflows.
            new object[] { "10 * 0x55 + 10", 0x0Au, 0x55555555u, 0x5Cu, OBit },
        };

        [TestCaseSource(nameof(Cases))]
        public void ByPsum_CarryFromTopBit(string name, uint i1, uint i2, uint wantI1, uint wantSt)
        {
            ND500Test test = new ND500Test
            {
                Name = name,
                Bytes = new[] { 0xFC, 0xF8, 0xD0, 0xD1 },
                Initial = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1000, I1 = i1, I2 = i2 },
                },
                Final = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1004, I1 = wantI1, ST = wantSt },
                },
            };
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, name + ": " + r);
        }
    }
}
