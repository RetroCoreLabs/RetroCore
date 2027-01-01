//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// W UDIV by 0 gives a quotient of all ones, also when the dividend is 0.
    /// </summary>
    /// <remarks>
    /// The reference manual gives no quotient for a divisor of 0 (ND-05.009.4, page 178). The signed divide chooses between 0 and the largest number with the dividend
    /// (<c>C,ALU T,FZRO F,ORCA</c>). The unsigned divide has no such choice: 001412B goes to 001407B for a divisor of zero, and that word writes all ones
    /// (<c>ALU,FONE ... ORD MEM,WR4 ... ST,SAVA</c>) whatever the dividend is. 001410B puts 0 in the remainder and goes to 005221B, which sets the divide by zero bit.
    /// </remarks>
    [TestFixture]
    public sealed class UnsignedDivideByZeroTests
    {
        private const uint Zero = 0x20;
        private const uint Negative = 0x80;
        private const uint DivideByZero = 0x1000;

        /// <summary>
        /// W1 UDIV R1, R2, R3 with 0 in R2.
        /// </summary>
        /// <param name="dividend">
        /// The number in R1.
        /// </param>
        [TestCase(0u)]
        [TestCase(0x186A0u)]
        public void QuotientIsAllOnes(uint dividend)
        {
            OracleState seed = new OracleState();
            seed.X[0] = dividend;
            seed.X[2] = 0x12345678;
            uint s1 = 0;
            StringBuilder path = new StringBuilder();
            OracleState after = OracleRunner.RunMicroOnly([0xFE, 0x48, 0xD0, 0xD1, 0xD2], seed, [], [], out _, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 1000,
                microPerTick: cpu => path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' '));
            Assert.That(path.ToString(), Is.EqualTo("134 1402 1403 1404 1411 1412 1407 1410 5221 266 "));
            Assert.That((after.X[2].ToString("X8"), after.X[0].ToString("X8"), (s1 & (Zero | Negative | DivideByZero)).ToString("X")), Is.EqualTo(("FFFFFFFF", "00000000", (Negative | DivideByZero).ToString("X"))));
        }
    }
}
