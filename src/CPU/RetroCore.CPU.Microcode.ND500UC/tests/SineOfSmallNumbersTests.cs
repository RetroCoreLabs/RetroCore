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
    /// Dn SIN and Dn TAN of a very small number give the number itself or the number less two of its last bits.
    /// </summary>
    /// <remarks>
    /// Both routines multiply the argument by a constant to count quarter turns and multiply the rest back. For the sine the constants are 2/pi,
    /// 40117CC1 B727220A hexadecimal (006524B and 006525B, used by 006526B), and pi/2, 406487ED 5110B461 (006605B and 006606B, used by 006607B). For the tangent
    /// they are 1/pi, 3FD17CC1 B727220A (006652B and 006653B, used by 006665B), and pi, 40A487ED 5110B461 (006654B and 006655B, used by 006676B). The product of the
    /// two constants of a pair is 1 less 1.05 last bits, and each multiplication rounds its own result, so the argument does not always come back.
    /// <para><b>The two arguments by hand, with whole numbers</b></para>
    /// Fraction of 2AAAAAAA 00000000 times 2/pi: 2A83E7F6 56A4EF69 and a rest of 0.46 of the last bit, rounded down. Times pi/2: 2AAAAAA9 FFFFFFFE and a rest
    /// of 0.40, rounded down. Two last bits are lost.
    /// Fraction of 12345678 00000000 times 2/pi: 120A101B C51820D8 and a rest of 0.62, rounded up to D9. Times pi/2: 12345677 FFFFFFFF and a rest of 0.65,
    /// rounded up to 12345678 00000000. The argument comes back.
    /// The tangent ends on the same two numbers.
    /// </remarks>
    [TestFixture]
    public sealed class SineOfSmallNumbersTests
    {
        /// <summary>
        /// D1 SIN and D1 TAN of a word constant, which is the most significant word of the argument.
        /// </summary>
        /// <param name="second">
        /// The second byte of the instruction code.
        /// </param>
        /// <param name="argument">
        /// The most significant word of the argument; the least significant word is 0.
        /// </param>
        /// <param name="words">
        /// Words of the microprogram that must be passed, octal.
        /// </param>
        /// <param name="most">
        /// The most significant word of the result.
        /// </param>
        /// <param name="least">
        /// The least significant word of the result.
        /// </param>
        [TestCase((byte)0x84, 0x12345678u, " 6605 6606 6607 6641 ", 0x12345678u, 0x00000000u)]
        [TestCase((byte)0x84, 0xAAAAAAAAu, " 6605 6606 6607 6641 ", 0xAAAAAAA9u, 0xFFFFFFFEu)]
        [TestCase((byte)0x94, 0x12345678u, " 6652 6653 6654 6655 ", 0x12345678u, 0x00000000u)]
        [TestCase((byte)0x94, 0xAAAAAAAAu, " 6652 6653 6654 6655 ", 0xAAAAAAA9u, 0xFFFFFFFEu)]
        public void TwoConstantsDoNotGiveOne(byte second, uint argument, string words, uint most, uint least)
        {
            StringBuilder path = new StringBuilder(" ");
            OracleState after = OracleRunner.RunMicroOnly([0xFF, second, 0xCF, (byte)(argument >> 24), (byte)(argument >> 16), (byte)(argument >> 8), (byte)argument],
                new OracleState(), [], [], out _, budgetOverride: 3000, microPerTick: cpu => path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' '));
            Assert.That(path.ToString(), Does.Contain(words));
            Assert.That((after.A[0].ToString("X8"), after.E[0].ToString("X8")), Is.EqualTo((most.ToString("X8"), least.ToString("X8"))));
        }
    }
}
