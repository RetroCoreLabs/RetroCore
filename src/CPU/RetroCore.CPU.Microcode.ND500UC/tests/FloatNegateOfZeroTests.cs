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
    /// Fn NEG of a register whose upper word is 0 leaves the register as it is and sets C.
    /// </summary>
    /// <remarks>
    /// 000041B copies the upper word of the register to AM#20 and tests it for zero (<c>ALU,ADIR ... SET COND,MZRO</c>). 001143B inverts bit 31 when it is not zero
    /// (<c>C,ALU T,ADIR F,XOR ... B,BM#37</c>) and ends the instruction; when it is zero the word passes unchanged and the microprogram goes on to 001144B, which sets bit 6
    /// of the status, C (<c>ALU,OR A,XD,S1 B,BM#6 D,S1</c>). The reference manual says that carry is zero except when integer zero is negated (ND-05.009.4, page 148);
    /// the microprogram sets it for a floating zero too. Only the upper word is tested, so the lower word of a 64-bit register does not count.
    /// </remarks>
    [TestFixture]
    public sealed class FloatNegateOfZeroTests
    {
        /// <summary>
        /// F1 NEG.
        /// </summary>
        /// <param name="upper">
        /// The upper word of the register.
        /// </param>
        /// <param name="lower">
        /// The lower word of the register.
        /// </param>
        /// <param name="words">
        /// The words of the microprogram that are passed, octal.
        /// </param>
        /// <param name="result">
        /// The upper word after the instruction.
        /// </param>
        /// <param name="status">
        /// Z, C and S after the instruction.
        /// </param>
        [TestCase(0u, 0u, "41 1143 1144 266 ", 0u, 0x60u)]
        [TestCase(0u, 0x12345678u, "41 1143 1144 266 ", 0u, 0x60u)]
        [TestCase(0x40400000u, 0u, "41 1143 266 ", 0xC0400000u, 0x80u)]
        public void UpperWordDecides(uint upper, uint lower, string words, uint result, uint status)
        {
            OracleState seed = new OracleState();
            seed.A[0] = upper;
            seed.E[0] = lower;
            uint s1 = 0;
            StringBuilder path = new StringBuilder();
            OracleState after = OracleRunner.RunMicroOnly([0x94], seed, [], [], out _, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 1000,
                microPerTick: cpu => path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' '));
            Assert.That((path.ToString(), after.A[0].ToString("X"), after.E[0].ToString("X"), (s1 & 0xE0).ToString("X")),
                Is.EqualTo((words, result.ToString("X"), lower.ToString("X"), status.ToString("X"))));
        }
    }
}
