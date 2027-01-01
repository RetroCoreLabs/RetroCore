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
    /// D HCONV adds one to the last bit of the 64-bit number before it cuts the fraction off.
    /// </summary>
    /// <remarks>
    /// 002746B adds 1 to the least significant half (<c>ALU,A+B A,BM#0 D,AL#20 ORB SET COND,MCRY JSR 2760</c>) and 002760B adds the carry to the most significant half
    /// (<c>C,ALU T,A+B F,ADIR A,AM#20 B,BM#0 D,AM#20 POPRET</c>). 002747B then converts without rounding (EX,CTI). A number one last bit below an integer becomes that
    /// integer. The table of Norsk Data's test program shows the same one: for 5FDCE0E9 A53831E4 it expects E500 hexadecimal from D HCONV and E400 from D HCONR
    /// (DESMODUR, FLOAT-CONV-F and FLOAT-CONR; those cases are in <see cref="FloatTablesOfTheTestProgramTests"/>).
    /// </remarks>
    [TestFixture]
    public sealed class DoubleToIntegerAddsOneTests
    {
        /// <summary>
        /// D HCONV D1, R2.
        /// </summary>
        /// <param name="most">
        /// The most significant half of D1.
        /// </param>
        /// <param name="least">
        /// The least significant half of D1.
        /// </param>
        /// <param name="result">
        /// The halfword in R2.
        /// </param>
        /// <param name="overflow">
        /// O after the instruction.
        /// </param>
        [TestCase(0x43FFFFFFu, 0xFFFFFFFFu, 0x8000u, true)]    // 32768 less one last bit
        [TestCase(0x43FFFFFFu, 0xFFFFFFFEu, 0x7FFFu, false)]   // 32768 less two last bits
        [TestCase(0x43FFFF00u, 0x00000000u, 0x7FFFu, false)]   // 32767
        public void LastBitCarriesIntoTheInteger(uint most, uint least, uint result, bool overflow)
        {
            OracleState seed = new OracleState();
            seed.A[0] = most;
            seed.E[0] = least;
            uint s1 = 0;
            StringBuilder path = new StringBuilder();
            OracleState after = OracleRunner.RunMicroOnly([0xFD, 0x5F, 0xD0, 0xD1], seed, [], [], out _, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 1000,
                microPerTick: cpu =>
                {
                    if (path.Length < 26)
                    {
                        path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' ');
                    }
                });
            Assert.That((path.ToString(), (after.X[1] & 0xFFFF).ToString("X"), (s1 & 0x200) != 0),
                Is.EqualTo(("427 2746 2760 2747 2732 2733 ", result.ToString("X"), overflow)));
        }
    }
}
