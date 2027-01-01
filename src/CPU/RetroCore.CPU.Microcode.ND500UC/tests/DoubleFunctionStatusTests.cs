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
    /// After Dn ACOS the flags Z and S are those of A1 less 1, not those of the result.
    /// </summary>
    /// <remarks>
    /// The routine ends in 007004B: <c>ALU,A-1 A,A#0/A,AM#0 ORD JMPMAP K,ZRO PRF,EOP SLOW2 W,EXT ST,SAVA</c>. K,ZRO with ST,SAVA is the command "save floating status",
    /// but the word has no TYP,F. On the trap board the signal SF is on only for that command together with TYP,F (21G and 22E, 5109 sheet 3); without it zero and sign
    /// come from the ALU. The ALU fields of the word are all 0, which is the function A - 1 on AM#0, the most significant word of register 1. So Z is on when A1 holds 1,
    /// and S when A1 holds 0, whatever the result is. The reference manual has "result = 0 -> Z" (ND-05.009.4, chapter 12).
    /// </remarks>
    [TestFixture]
    public sealed class DoubleFunctionStatusTests
    {
        /// <summary>
        /// D2 ACOS of the byte constant 1, which gives 0 in D2.
        /// </summary>
        /// <param name="first">
        /// The most significant word of register 1 before the instruction.
        /// </param>
        /// <param name="status">
        /// Z and S after the instruction.
        /// </param>
        [TestCase(0u, 0x80u)]
        [TestCase(1u, 0x20u)]
        [TestCase(0x40800000u, 0u)]
        public void FlagsFollowTheFirstRegister(uint first, uint status)
        {
            OracleState seed = new OracleState();
            seed.A[0] = first;
            seed.A[1] = 0x40800000;
            seed.E[1] = 0x12345678;
            uint s1 = 0;
            StringBuilder path = new StringBuilder();
            OracleState after = OracleRunner.RunMicroOnly([0xFF, 0x91, 0x01], seed, [], [], out _, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 3000,
                microPerTick: cpu => path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' '));
            Assert.That(path.ToString(), Does.EndWith(" 7121 7122 7004 "));
            Assert.That((after.A[1].ToString("X"), after.E[1].ToString("X"), after.A[0].ToString("X"), (s1 & 0xA0).ToString("X")),
                Is.EqualTo(("0", "0", first.ToString("X"), status.ToString("X"))));
        }
    }
}
