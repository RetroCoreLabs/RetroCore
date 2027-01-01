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
    /// Dn SIN and Dn COS of 1.0 give what the polynomial of the microprogram gives when every step is rounded to the nearest last bit.
    /// </summary>
    /// <remarks>
    /// The routine multiplies the argument by 2/pi (006526B), takes 1 less that (006540B), squares it (006555B or 006611B) and runs a polynomial of six
    /// constants in the square: one multiplication (006560B or 006614B, then 006643B) and one addition (006642B) for each constant.
    /// <para><b>The last steps with whole numbers</b></para>
    /// Sine: the polynomial ends with 403FFFFF FFFFFFFE plus BF912AB7 0F6F311D at 006637B. The sum is 402BB552 3C2433B6 and 0.75 of the last bit, rounded up
    /// to 402BB552 3C2433B7.
    /// Cosine: the polynomial ends with 406487ED 5110B461 plus BF55EE83 4CCF4822 at 006603B, which is 405F2905 1C43BFDF. 006604B multiplies it by
    /// 3FDD067C 91B1BBEC: 400528A0 3ED41A2F and 0.11 of the last bit, rounded down.
    /// </remarks>
    [TestFixture]
    public sealed class SineAndCosineOfOneTests
    {
        /// <summary>
        /// D1 SIN and D1 COS of the short constant 1, which is 1.0.
        /// </summary>
        /// <param name="second">
        /// The second byte of the instruction code.
        /// </param>
        /// <param name="words">
        /// The last words of the microprogram that must be passed, octal.
        /// </param>
        /// <param name="most">
        /// The most significant word of the result.
        /// </param>
        /// <param name="least">
        /// The least significant word of the result.
        /// </param>
        [TestCase((byte)0x84, " 6634 6635 6636 6637 6641 ", 0x402BB552u, 0x3C2433B7u)]
        [TestCase((byte)0x8C, " 6600 6601 6602 6603 6604 6641 ", 0x400528A0u, 0x3ED41A2Fu)]
        public void PolynomialIsRoundedAtEveryStep(byte second, string words, uint most, uint least)
        {
            StringBuilder path = new StringBuilder(" ");
            OracleState after = OracleRunner.RunMicroOnly([0xFF, second, 0x01], new OracleState(), [], [], out _, budgetOverride: 3000,
                microPerTick: cpu => path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' '));
            Assert.That(path.ToString(), Does.EndWith(words));
            Assert.That((after.A[0].ToString("X8"), after.E[0].ToString("X8")), Is.EqualTo((most.ToString("X8"), least.ToString("X8"))));
        }
    }
}
