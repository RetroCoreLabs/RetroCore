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
    /// Dn ASIN and Dn ATAN of a very small number give the number less five of its last bits.
    /// </summary>
    /// <remarks>
    /// The arctangent routine ends its polynomial with the constant 403FFFFF FFFFFFFA hexadecimal, loaded by 007126B (<c>LARG=10017777777 D,AM#20</c>) and 007127B
    /// (<c>LARG=37777777772 D,AL#20</c>): 1.0 less six last bits. 007131B adds it to the terms in the square of the argument, which are all 0 for a very small number,
    /// and 007132B multiplies by the argument. The product of a fraction of 0.909 and that constant is the fraction less 5.45 last bits, rounded to less 5.
    /// </remarks>
    [TestFixture]
    public sealed class ArctangentOfSmallNumbersTests
    {
        /// <summary>
        /// D1 ASIN and D1 ATAN of a word constant, which is the most significant word of the argument.
        /// </summary>
        /// <param name="second">
        /// The second byte of the instruction code.
        /// </param>
        /// <param name="argument">
        /// The most significant word of the argument; the least significant word is 0.
        /// </param>
        /// <param name="most">
        /// The most significant word of the result.
        /// </param>
        /// <param name="least">
        /// The least significant word of the result.
        /// </param>
        [TestCase((byte)0x88, 0x12345678u, 0x12345677u, 0xFFFFFFFBu)]
        [TestCase((byte)0x88, 0xAAAAAAAAu, 0xAAAAAAA9u, 0xFFFFFFFBu)]
        [TestCase((byte)0x98, 0x12345678u, 0x12345677u, 0xFFFFFFFBu)]
        [TestCase((byte)0x98, 0xAAAAAAAAu, 0xAAAAAAA9u, 0xFFFFFFFBu)]
        public void LastCoefficientIsBelowOne(byte second, uint argument, uint most, uint least)
        {
            StringBuilder path = new StringBuilder(" ");
            OracleState after = OracleRunner.RunMicroOnly([0xFF, second, 0xCF, (byte)(argument >> 24), (byte)(argument >> 16), (byte)(argument >> 8), (byte)argument],
                new OracleState(), [], [], out _, budgetOverride: 3000, microPerTick: cpu => path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' '));
            Assert.That(path.ToString(), Does.Contain(" 7126 7127 7130 7131 7132 7143 7144 7120 7121 7122 7004 "));
            Assert.That((after.A[0].ToString("X8"), after.E[0].ToString("X8")), Is.EqualTo((most.ToString("X8"), least.ToString("X8"))));
        }
    }
}
