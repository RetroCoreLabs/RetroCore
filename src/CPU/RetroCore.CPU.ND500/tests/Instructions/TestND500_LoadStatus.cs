//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Tests.Models;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// ND-05.009.4, 16.7 (ST1:=) and 15.1 (BMOVE): what the instruction leaves in the status register.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_LoadStatus
    {
        private static void Run(string name, int[] bytes, uint before, uint i2, uint after)
        {
            ND500Test test = new ND500Test
            {
                Name = name,
                Bytes = bytes,
                Initial = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1000, B = 0x2000, I2 = i2, ST = before },
                    Ram = [[0x2064, 0]],
                },
                Final = new ND500State
                {
                    Regs = new ND500RegisterState { ST = after, I2 = i2 },
                },
            };
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, name + ": " + r);
        }

        /// <summary>
        /// "The instruction ST1:= will load the data status bits from the operand." The old ones are gone.
        /// The bits 1, 4, 30 and 31 cannot be changed by a program and keep their value (ND-500 microprogram, 002652B).
        /// </summary>
        /// <param name="before">
        /// The status register before.
        /// </param>
        /// <param name="operand">
        /// What is loaded.
        /// </param>
        /// <param name="after">
        /// The status register after.
        /// </param>
        [TestCase(0u, 0x20u, 0x20u)]
        [TestCase(0u, 0x40u, 0x40u)]
        [TestCase(0u, 0x80u, 0x80u)]
        [TestCase(0u, 0x100u, 0x100u)]
        [TestCase(0u, 0x200u, 0x200u)]
        [TestCase(0x3E0u, 0u, 0u)]
        [TestCase(0x10000u, 0x10020u, 0x10020u)]
        [TestCase(2u, 0x80u, 0x82u)]
        [TestCase(0u, 0xC000001Fu, 0u)]
        public void LoadStatus_TakesTheOperand(uint before, uint operand, uint after)
        {
            Run("ST1:= R2", [0xFD, 0xB9, 0xD1], before, operand, after);
        }

        /// <summary>
        /// "Data status bits: All cleared." W BMOVE 0, B.100, 1 with Z, C, S, K and O on.
        /// </summary>
        [Test]
        public void BlockMove_ClearsAllDataStatusBits()
        {
            Run("W BMOVE", [0xFE, 0x79, 0x00, 0x59, 0x01], 0x3E0, 0, 0);
        }
    }
}
