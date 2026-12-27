//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Locks the single-precision float COMP (opcode 0x38) sign flag as a TRUE COMPARISON:
    /// S = sign XOR overflow (32-bit-width), NOT the raw sign bit.
    /// </summary>
    /// <remarks>
    /// <para><b>The bug this exists to catch.</b></para>
    /// F COMP dispatches to the SHARED INTEGER compare microcode (DispatchMapB30 opcode 56-59 ->
    /// entry 161 = the W COMP cell @000241, "ALU,B-A ... ST,SAVC"), so the 32-bit float words are
    /// subtracted AS INTEGERS and the sign flag gets the SAME true-comparison overflow correction as
    /// W COMP: S = bit31(reg-op) XOR word-overflow. The functional CpuND500 + nd500x formerly
    /// special-cased float to raw bit31 (an explicit "overflow=0 for the compare sign" assumption),
    /// which diverged from the traced real microcode on opposite-sign compares - e.g. -1.0 (0xBF800000)
    /// vs a large +float (0x5FC00000): raw bit31=0 gave S=0, but the real B30 ST,SAVC yields MSgn=0,
    /// MOvfl=1 -> S=1. ADJUDICATED microword-right (Ronny 2026-07-27, same authority-rule pattern as
    /// SLOCA/string-move/CHAIN); the functional + nd500x were corrected to treat F as W in the
    /// overflow term, and the COMPARE_comp golden regenerated. This test pins S with the functional
    /// CpuND500 as the live cross-check.
    /// </remarks>
    [TestFixture]
    public class FloatCompSignTests
    {
        // F1 COMP <memory float at B+0>: 38 40. reg = A1 (F1), operand = the memory float.
        private static readonly byte[] FCompMemB0 = { 0x38, 0x40 };

        // reg vs operand bit patterns, expected true-comparison sign.
        //   same-sign, reg>op  : positive result, no overflow -> S=0
        //   opposite-sign (neg reg, pos op): word-subtract overflows -> S = 0 XOR 1 = 1
        //   equal              : zero -> S=0, Z=1
        [TestCase(0x3F800000u, 0x1FC00000u, 0, TestName = "FComp_1p0_vs_tiny_pos_Szero")]
        [TestCase(0xBF800000u, 0x5FC00000u, 1, TestName = "FComp_neg1_vs_bigpos_trueComparison_Sone")]
        [TestCase(0x00000000u, 0x00000000u, 0, TestName = "FComp_zero_vs_zero_Szero")]
        [TestCase(0x40000000u, 0x3F800000u, 0, TestName = "FComp_2p0_vs_1p0_Szero")]
        public void FComp_Sign_IsTrueComparison(uint reg, uint operand, int expectS)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.A[0] = reg;   // A1 = F1
            seed.B = 8192;
            MacroInstructionOracle.MemCell[] mem = { new MacroInstructionOracle.MemCell(8192, 4, operand) };

            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(FCompMemB0, seed, 8192, mem, null);

            Assert.That(r.Micro.Sgn, Is.EqualTo(expectS), $"S for F COMP 0x{reg:X8} vs 0x{operand:X8}");
            Assert.That(r.Micro.Sgn, Is.EqualTo(r.Functional.Sgn), "S must match functional");
            Assert.That(r.Micro.Zro, Is.EqualTo(r.Functional.Zro), "Z must match functional");
        }
    }
}
