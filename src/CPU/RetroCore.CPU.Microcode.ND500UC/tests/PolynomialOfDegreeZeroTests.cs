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
    /// Fn POLY of degree 0 gives the one coefficient and sets floating overflow.
    /// </summary>
    /// <remarks>
    /// 002027B loads the degree into the loop counter. 002030B selects the condition "loop counter is zero", and 002033B jumps past the loop to 002040B when it holds.
    /// 002040B is <c>C,SEQ T,JSR F,NEXT ADDR=002045</c>: it is written to call the collector of underflow and overflow when the last multiplication of the loop reported
    /// one (002037B selects MFUFO). With degree 0 no word of the loop has run, the selected condition is still "loop counter is zero", and it holds, so the collector is
    /// called. 002045B finds no underflow and goes to 002047B, which sets bit 14 in AL#27; 002043B puts AL#27 into the status. The reference manual does not mention this
    /// (ND-05.009.4, section 12.3).
    /// </remarks>
    [TestFixture]
    public sealed class PolynomialOfDegreeZeroTests
    {
        private const uint Local = 0x6000;

        /// <summary>
        /// F1 POLY B.8, 0, B.16 with 2.0 as x and 3.0 as the coefficient.
        /// </summary>
        /// <param name="degree">
        /// The degree of the polynomial.
        /// </param>
        /// <param name="words">
        /// The words of the microprogram that are passed, octal.
        /// </param>
        /// <param name="result">
        /// F1 after the instruction.
        /// </param>
        /// <param name="status">
        /// Z, S, floating underflow and floating overflow after the instruction.
        /// </param>
        [TestCase(0, "244 2027 2030 2031 2032 2033 2040 2045 2047 2041 2042 2043 2044 2327 2325 ", 0x40600000u, 0x4000u)]
        public void OverflowIsSet(int degree, string words, uint result, uint status)
        {
            OracleState seed = new OracleState { B = Local };
            uint s1 = 0;
            StringBuilder path = new StringBuilder();
            // x = 2.0 at B.8, the coefficient 3.0 at B.16.
            OracleRunner.MemCell[] memory = [new OracleRunner.MemCell(Local + 8, 4, 0x40800000), new OracleRunner.MemCell(Local + 16, 4, 0x40600000)];
            OracleState after = OracleRunner.RunMicroOnly([0xFC, 0xE0, 0x42, (byte)degree, 0x44], seed, memory, [], out _, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 1000,
                microPerTick: cpu => path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' '));
            Assert.That((path.ToString(), after.A[0].ToString("X"), (s1 & 0x60A0).ToString("X")), Is.EqualTo((words, result.ToString("X"), status.ToString("X"))));
        }
    }
}
