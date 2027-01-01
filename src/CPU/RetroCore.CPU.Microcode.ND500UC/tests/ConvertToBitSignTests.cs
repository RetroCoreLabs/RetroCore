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
    /// F BICONV and D BICONV to a register give 1 for a number that is not zero, with S off.
    /// </summary>
    /// <remarks>
    /// 002724B (002742B for D) tests the most significant word for zero, and 002761B makes the result as a byte: <c>C,ALU T,ADIR F,A+1 A,ZRO ORD TYP,BY ... ST,SAVA</c>,
    /// 0 or 0 + 1. The status is saved from that byte, whose bit 7 is 0, so S is off. With a bit in memory as the destination the microprogram clears S in a word of its
    /// own (005217B, <c>ALU,ANDCB A,XD,S1 B,BM#7 D,S1</c>). The reference manual lists "result.signbit" for S for all conversions (ND-05.009.4, page 269).
    /// </remarks>
    [TestFixture]
    public sealed class ConvertToBitSignTests
    {
        /// <summary>
        /// F BICONV F1, R2 and D BICONV D1, R2.
        /// </summary>
        /// <param name="second">
        /// The second byte of the instruction code.
        /// </param>
        /// <param name="most">
        /// The most significant word of the number.
        /// </param>
        /// <param name="words">
        /// The words of the microprogram that are passed, octal.
        /// </param>
        /// <param name="result">
        /// The byte in R2.
        /// </param>
        /// <param name="status">
        /// Z and S after the instruction.
        /// </param>
        [TestCase((byte)0x58, 0x40800000u, "420 2724 2761 ", 1u, 0u)]
        [TestCase((byte)0x58, 0u, "420 2724 2761 ", 0u, 0x20u)]
        [TestCase((byte)0x5D, 0xC0800000u, "425 2741 2742 2761 ", 1u, 0u)]
        public void ResultIsAByte(byte second, uint most, string words, uint result, uint status)
        {
            OracleState seed = new OracleState();
            seed.A[0] = most;
            seed.X[1] = 0x12345678;
            uint s1 = 0;
            StringBuilder path = new StringBuilder();
            OracleState after = OracleRunner.RunMicroOnly([0xFD, second, 0xD0, 0xD1], seed, [], [], out _, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 1000,
                microPerTick: cpu => path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' '));
            Assert.That((path.ToString(), (after.X[1] & 0xFF).ToString("X"), (s1 & 0xA0).ToString("X")), Is.EqualTo((words, result.ToString("X"), status.ToString("X"))));
        }
    }
}
