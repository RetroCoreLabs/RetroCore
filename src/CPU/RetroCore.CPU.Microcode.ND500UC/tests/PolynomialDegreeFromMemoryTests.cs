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
    /// Fn POLY with a degree that is not a constant reads the operand before it refuses it.
    /// </summary>
    /// <remarks>
    /// 002027B takes the degree into the loop counter (<c>D,LC ORB ... SET COND,CONOP ... W,PMEM</c>), so the operand is fetched whatever kind it is. 002030B then goes to
    /// 002352B when it was not a constant, and that word sets bit 2 of status register 2, illegal operand specifier. When the operand is the word at address 0, the fetch
    /// is a data request at address zero, and the trap board sets bit 24 of status register 1 for it (26F, 5109 sheet 4).
    /// </remarks>
    [TestFixture]
    public sealed class PolynomialDegreeFromMemoryTests
    {
        /// <summary>
        /// F1 POLY B.8, the word at an absolute address, B.16.
        /// </summary>
        /// <param name="address">
        /// The address of the word given as the degree.
        /// </param>
        /// <param name="addressZero">
        /// Bit 24 of status register 1 when the microprogram reaches 002352B.
        /// </param>
        [TestCase(0u, true)]
        [TestCase(0x2010u, false)]
        public void OperandIsFetchedFirst(uint address, bool addressZero)
        {
            OracleState seed = new OracleState { B = 0x2000 };
            uint s1 = 0;
            uint s2 = 0;
            StringBuilder path = new StringBuilder();
            byte[] code = [0xFC, 0xE0, 0x42, 0xC4, (byte)(address >> 24), (byte)(address >> 16), (byte)(address >> 8), (byte)address, 0x44];

            // No trap handler is set up, so the trap ends as a message to the ND-100, which this bench does not have.
            Assert.Throws<NotImplementedException>(() => OracleRunner.RunMicroOnly(code, seed, [], [], out _, budgetOverride: 300,
                microPerTick: cpu =>
                {
                    if (path.Length < 24)
                    {
                        path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' ');
                        s1 = cpu.Regs.S1;
                        s2 = cpu.Regs.S2;
                    }
                }));
            Assert.That((path.ToString(), (s1 & 0x01000000) != 0, s2 & 4), Is.EqualTo(("244 2027 2030 2352 627 11022 ", addressZero, 4u)));
        }
    }
}
