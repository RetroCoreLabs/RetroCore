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
    /// Locks the BYTE / HALFWORD COMP sign convention at the sub-word overflow BOUNDARY, where the
    /// microword previously diverged from the functional CpuND500.
    ///
    /// <para>The ND-500 "true comparison" corrects the sign for overflow: S = signbit XOR overflow
    /// (Reference Manual Ch 10.9; functional <see cref="RetroCore.CPU.ND500.CpuND500"/>
    /// COMPARE/Comp.cs). That overflow MUST be taken at the DATATYPE width (byte = bit 7, half =
    /// bit 15), which the functional CPU does via DetectSubOverflow.</para>
    ///
    /// <para>The microword's ST,SAVC (CpuND5000UC.cs status case 5) used to XOR in the ALU's full
    /// 32-bit overflow (MOvfl). For most values the 32-bit and sub-word overflow agree, so BY/H COMP
    /// matched; but at the exact sign boundary (byte 0x80 vs 1, half 0x8000 vs 1) a byte/half
    /// subtract overflows the sub-word while the 32-bit subtract does NOT, so S disagreed
    /// (func S=1, micro S=0). The fix latches a parallel WIDTH-correct overflow (Registers.MOvflWidth,
    /// taken at the DATATYPE sign bit) that only ST,SAVC consumes - leaving the 32-bit MOvfl that the
    /// internal microcode loops read (COND,MOVFL) untouched. This test proves both engines now agree
    /// at the boundary AND that the corrected sign equals the width-correct rule.</para>
    /// </summary>
    [TestFixture]
    public class CompByteHalfBoundaryTests
    {
        // Width-correct signed overflow of (a - b), mirroring functional DetectSubOverflow:
        // overflow when the operands differ in sign at the width sign bit AND the result's sign
        // differs from a's sign.
        private static int SubOverflowAtWidth(uint a, uint b, uint signBit)
        {
            uint result = (a - b);
            bool aSign = (a & signBit) != 0;
            bool bSign = (b & signBit) != 0;
            bool rSign = (result & signBit) != 0;
            return (aSign != bSign) && (aSign != rSign) ? 1 : 0;
        }

        // Raw sign of the width-masked subtract result at the width sign bit.
        private static int RawSignAtWidth(uint a, uint b, uint signBit) => ((a - b) & signBit) != 0 ? 1 : 0;

        // BYTE COMP register variant: opcode 0x30 (BY1 COMP), operand 0xD1 (register R2 direct).
        // Register values are bounded to a byte by the compare, so only the low 8 bits matter.
        [TestCase(0x80u, 0x01u, TestName = "ByComp_0x80_minus_1_boundary")]   // -128 - 1 => byte overflow, S must be 1
        [TestCase(0x7Fu, 0xFFu, TestName = "ByComp_0x7F_minus_0xFF_boundary")] // 127 - (-1) => byte overflow
        [TestCase(0x05u, 0x03u, TestName = "ByComp_5_minus_3")]                 // positive, no overflow
        [TestCase(0xFBu, 0x01u, TestName = "ByComp_neg5_minus_1")]              // -5 - 1, no overflow
        [TestCase(0x03u, 0x03u, TestName = "ByComp_3_minus_3_zero")]            // zero
        public void ByteComp_BoundaryFlags_MatchFunctional(uint x1, uint x2)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = x1;
            seed.X[1] = x2;
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(new byte[] { 0x30, 0xD1 }, seed);   // COMP BY1 R2

            int corrected = RawSignAtWidth(x1, x2, 0x80) ^ SubOverflowAtWidth(x1, x2, 0x80);

            Assert.That(r.Match, Is.True, $"BY COMP must agree on both engines; got {r.Diff}");
            Assert.That(r.Micro.Sgn, Is.EqualTo(corrected), "micro S = byte sign XOR byte overflow");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(0), "micro COMP clears O");
            Assert.That(r.Functional.Sgn, Is.EqualTo(corrected), "functional S = byte sign XOR byte overflow");
        }

        // BYTE COMP with DIRTY HIGH BITS in the register operands. The single-operand COMP word
        // @000241 (ALU,B-A CRY,ONE TYP,DR A,ALU,REG37 ORB,IN ST,SAVC) subtracts the operand (A) from the
        // instruction register (B=i1). A byte compare must look ONLY at the low 8 bits: the carry is the
        // UNSIGNED byte no-borrow (byte(i1) >= byte(operand)). The microword previously did the B-A on the
        // FULL 32-bit register, so garbage high bits (here 0x555555xx / 0xFFFFFFxx - a byte op normally
        // clears them, but a raw-loaded register does not) flipped the carry. This locks the datatype-width
        // input mask (CpuND5000UC ORB,IN ST,SAVC path). Manual (Ref Ch 10.9 / functional Comp.cs):
        //   C = 1 iff byte(reg) >= byte(op) unsigned;  S = byteSign(reg-op) XOR byteOverflow;  Z = byte==0.
        // Columns: dirtyReg (i1 with garbage high bits), op byte, expected C, S, Z.
        [TestCase(0x55555555u, 0x56u, 0, 1, 0, TestName = "ByComp_dirty_0x55_lt_0x56_borrow")]      // 0x55 < 0x56 -> C=0, S=1
        [TestCase(0x55555557u, 0x56u, 1, 0, 0, TestName = "ByComp_dirty_0x57_ge_0x56_noborrow")]    // 0x57 >= 0x56 -> C=1, S=0
        [TestCase(0xFFFFFF56u, 0x56u, 1, 0, 1, TestName = "ByComp_dirty_0x56_eq_0x56_equal")]       // 0x56 == 0x56 -> C=1, Z=1
        [TestCase(0x555555AAu, 0x56u, 1, 1, 0, TestName = "ByComp_dirty_0xAA_ge_0x56_overflow")]    // 0xAA >= 0x56 unsigned, signed overflow -> S=1
        public void ByteComp_DirtyHighBits_CarryFromLowByte(uint dirtyReg, uint opByte, int expC, int expS, int expZ)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = dirtyReg;   // i1 - garbage in the high 24 bits
            seed.X[1] = opByte;     // R2 operand (byte value in low 8 bits)
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(new byte[] { 0x30, 0xD1 }, seed);   // COMP BY1 R2

            Assert.That(r.Match, Is.True, $"BY COMP must agree on both engines; got {r.Diff}");
            // Hard-assert the MANUAL-derived flags on the microword (not just cross-engine agreement).
            Assert.That(r.Micro.Cry, Is.EqualTo(expC), "micro C = byte(reg) >= byte(op) unsigned (no borrow)");
            Assert.That(r.Micro.Sgn, Is.EqualTo(expS), "micro S = byte sign XOR byte overflow");
            Assert.That(r.Micro.Zro, Is.EqualTo(expZ), "micro Z = (byte result == 0)");
            Assert.That(r.Functional.Cry, Is.EqualTo(expC), "functional C matches the manual byte no-borrow");
        }

        // HALFWORD COMP register variant: two-byte opcode 0xFC1C (H1 COMP), operand 0xD1 (register R2).
        [TestCase(0x8000u, 0x0001u, TestName = "HComp_0x8000_minus_1_boundary")]   // -32768 - 1 => half overflow, S must be 1
        [TestCase(0x7FFFu, 0xFFFFu, TestName = "HComp_0x7FFF_minus_0xFFFF_boundary")] // 32767 - (-1) => half overflow
        [TestCase(0x0005u, 0x0003u, TestName = "HComp_5_minus_3")]                    // positive, no overflow
        [TestCase(0xFFFBu, 0x0001u, TestName = "HComp_neg5_minus_1")]                 // -5 - 1, no overflow
        [TestCase(0x0003u, 0x0003u, TestName = "HComp_3_minus_3_zero")]               // zero
        public void HalfComp_BoundaryFlags_MatchFunctional(uint x1, uint x2)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = x1;
            seed.X[1] = x2;
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(new byte[] { 0xFC, 0x1C, 0xD1 }, seed);   // COMP H1 R2

            int corrected = RawSignAtWidth(x1, x2, 0x8000) ^ SubOverflowAtWidth(x1, x2, 0x8000);

            Assert.That(r.Match, Is.True, $"H COMP must agree on both engines; got {r.Diff}");
            Assert.That(r.Micro.Sgn, Is.EqualTo(corrected), "micro S = half sign XOR half overflow");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(0), "micro COMP clears O");
            Assert.That(r.Functional.Sgn, Is.EqualTo(corrected), "functional S = half sign XOR half overflow");
        }
    }
}
