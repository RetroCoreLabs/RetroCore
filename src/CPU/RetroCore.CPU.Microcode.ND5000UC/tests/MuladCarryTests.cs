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
    /// Locks the MULAD (multiply-add) carry flag: C is the carry OUT of the datatype-width addition
    /// (product-truncated-to-width + addend), NOT the multiply's excess.
    /// </summary>
    /// <remarks>
    /// MULAD computes reg = reg*op1 + op2. The microcode multiplies in the AAP (product truncated to
    /// the datatype width, its overflow saved by ST,SAVM), then adds the second operand and saves the
    /// add's status with ST,ACCA (overflow ORed = sticky). C is a property of that width-wide binary
    /// addition. So a BY MULAD whose truncated-product + addend exceeds 255 sets C=1, while a W MULAD
    /// whose 32-bit product+addend does not overflow bit 31 sets C=0 (the multiply's excess is reported
    /// through O, not C). The functional CpuND500 and the microword agree on this; these cases cross-
    /// check them live (the old golden folded the multiply excess into W carry and never set BY carry -
    /// it was stale and has been regenerated). [MULAD carry 2026-07-27]
    /// </remarks>
    [TestFixture]
    public class MuladCarryTests
    {
        // BY1 mulad r1,r2 (bytes 252 232 208 209) and W1 mulad r1,r2 (bytes 168 208 209).
        // result = i1*i1 + i2 (op1 = r1 = I1, op2 = r2 = I2).
        private static readonly byte[] ByMulad = { 252, 232, 208, 209 };
        private static readonly byte[] WMulad = { 168, 208, 209 };

        // BY: 10*10=100, +200 = 300 -> byte add carries out (300 > 255) -> C=1.
        // BY: 10*10=100, +127 = 227 -> no byte carry -> C=0.
        [TestCase(true, 10u, 200u, 1, TestName = "Mulad_BY_byteAddCarries_C1")]
        [TestCase(true, 10u, 127u, 0, TestName = "Mulad_BY_noByteCarry_C0")]
        // W: 100000*100000 truncated to 32 bits + 1 -> no carry out of bit 31 -> C=0 (excess is O).
        [TestCase(false, 100000u, 1u, 0, TestName = "Mulad_W_multiplyExcessNotCarry_C0")]
        public void Mulad_Carry_IsAddCarryOut(bool byteType, uint i1, uint i2, int expectC)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = i1; seed.X[1] = i2; seed.B = 8192;
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(byteType ? ByMulad : WMulad, seed, 8192, null, null);

            Assert.That(r.Micro.Cry, Is.EqualTo(expectC), $"C for {(byteType ? "BY" : "W")} mulad i1={i1} i2={i2}");
            Assert.That(r.Micro.Cry, Is.EqualTo(r.Functional.Cry), "C must match functional");
            Assert.That(r.Micro.X[0], Is.EqualTo(r.Functional.X[0]), "result must match functional");
        }
    }
}
