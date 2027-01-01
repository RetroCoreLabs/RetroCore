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
    /// A negative byte or halfword divided by 0 gives the largest positive number.
    /// </summary>
    /// <remarks>
    /// The microprogram turns the dividend into a floating number in AD#20 (001206B), and for a divisor of zero it comes back to make the largest number in AM#30
    /// (001207B for a byte: <c>C,ALU T,FZRO F,A-1 A,BM#7</c>, 7F hexadecimal). 001214B then tests the sign of AM#20 with the data type of the instruction
    /// (<c>ALU,ADIR A,AM#20 ORT SET COND,MSGN</c>), and AM#20 is by now the upper word of the floating number. Its sign is bit 31; a byte test looks at bit 7 and a
    /// halfword test at bit 15, which are fraction bits. For -100 and -10000 they are 0, so 001215B takes the positive number. For a word the test is right.
    /// The reference manual gives no result for a divisor of 0.
    /// </remarks>
    [TestFixture]
    public sealed class ByteDivideByZeroTests
    {
        /// <summary>
        /// BY1 / 0 and H1 / 0 with a negative number in R1.
        /// </summary>
        /// <param name="second">
        /// The second byte of the instruction code.
        /// </param>
        /// <param name="dividend">
        /// The number in R1.
        /// </param>
        /// <param name="entry">
        /// The words of the microprogram that are passed, octal.
        /// </param>
        /// <param name="result">
        /// R1 after the instruction.
        /// </param>
        [TestCase((byte)0x4C, 0x9Cu, "63 1206 1217 1220 1221 1207 1214 1215 5221 266 ", 0x7Fu)]
        [TestCase((byte)0x50, 0xD8F0u, "64 1210 1217 1220 1221 1211 1214 1215 5221 266 ", 0x7FFFu)]
        public void NegativeDividendGivesTheLargestPositiveNumber(byte second, uint dividend, string entry, uint result)
        {
            OracleState seed = new OracleState();
            seed.X[0] = dividend;
            uint s1 = 0;
            StringBuilder path = new StringBuilder();
            OracleState after = OracleRunner.RunMicroOnly([0xFC, second, 0x00], seed, [], [], out _, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 1000,
                microPerTick: cpu => path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' '));
            Assert.That((path.ToString(), after.X[0].ToString("X"), (s1 & 0x10A0).ToString("X")), Is.EqualTo((entry, result.ToString("X"), "1000")));
        }
    }
}
