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
    /// BI TEST sets C, whatever the bit is.
    /// </summary>
    /// <remarks>
    /// The reference manual has "1 to C (integer)" for TEST (ND-05.009.4, page 133). The microprogram does it in three words:
    ///  - 000033B takes the bit out of the byte with the bit mask and notes whether it is 0 (<c>ALU,AND A,BMR ORB TYP,BY SET COND,MZRO</c>).
    ///  - 001135B puts 0 or 1 in AM#20 (<c>C,ALU T,ADIR F,A+1 A,ZRO D,AM#20</c>).
    ///  - 001136B adds it to -1 with a carry in, as a byte, and saves the status (<c>ALU,A+B CRY,ONE A,AL#37 B,AM#20 TYP,BY ST,SAVA</c>): FF plus 0 or 1 plus 1 is
    ///    100 or 101 hexadecimal, so the byte is the bit and there is always a carry out.
    /// </remarks>
    [TestFixture]
    public sealed class BitTestCarryTests
    {
        private const uint Local = 0x2000;
        private const uint Carry = 0x40;
        private const uint Zero = 0x20;

        /// <summary>
        /// BI TEST of bit 0 of a byte in memory.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <param name="zero">
        /// Z after the instruction.
        /// </param>
        [TestCase(0x56u, true)]
        [TestCase(0x55u, false)]
        public void CarryIsSetForBoth(uint value, bool zero)
        {
            OracleState seed = new OracleState { B = Local };
            uint s1 = 0;
            StringBuilder path = new StringBuilder();
            OracleRunner.RunMicroOnly([0x41, 0xC1, 0x55], seed, [new OracleRunner.MemCell(Local + 0x55, 1, value)], [], out _, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 1000,
                microPerTick: cpu => path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' '));
            Assert.That((path.ToString(), (s1 & Zero) != 0, (s1 & Carry) != 0), Is.EqualTo(("33 1135 1136 ", zero, true)));
        }
    }
}
