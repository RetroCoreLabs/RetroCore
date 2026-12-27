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
    /// Locks the single-precision float TEST (opcode 0x45, IMAP dataType 1) Z/S flags.
    /// </summary>
    /// <remarks>
    /// <para><b>The bug this exists to catch.</b></para>
    /// The float TEST decides zero by ANDing the operand against the float magnitude mask held in
    /// SRF4 (<c>003001 TESTF+1: ALU,AND A,SRF4 B,SC1</c>), then a later XOR/ST,SAVC sets Z. SRF4 is a
    /// cold-boot INIT_REG constant (0x7FC00000) that the bare oracle harness never loaded, so it read
    /// 0: <c>0 AND operand = 0</c> and EVERY nonzero float wrongly reported Z=1 (and lost its sign).
    /// The fix seeds the real INIT_REG SRF constant table into the harness CPU (see MicroSrfConstants);
    /// this test pins the corrected flags with MANUAL-derived expected values (float 1.0 is nonzero
    /// positive; -1.0 nonzero negative; 0.0 zero) AND cross-checks the functional CpuND500.
    /// </remarks>
    [TestFixture]
    public class FloatTestFlagTests
    {
        // TEST <float constant>: 45 CF <4 big-endian bytes>. 0xCF = constant operand specifier.
        private static byte[] TestConst(uint bits) => new byte[]
        {
            0x45, 0xCF,
            (byte)(bits >> 24), (byte)(bits >> 16), (byte)(bits >> 8), (byte)bits,
        };

        [TestCase(0x3F800000u, 0, 0, TestName = "FloatTest_1p0_nonzero_positive")]   // +1.0f
        [TestCase(0xBF800000u, 0, 1, TestName = "FloatTest_neg1p0_nonzero_negative")] // -1.0f
        [TestCase(0x00000000u, 1, 0, TestName = "FloatTest_0p0_zero")]                // +0.0f
        [TestCase(0x40000000u, 0, 0, TestName = "FloatTest_2p0_nonzero_positive")]    // +2.0f
        public void FloatTest_Constant_SetsZandS(uint bits, int expectZ, int expectS)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.B = 8192;

            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(TestConst(bits), seed, 8192, null, null);

            // Hard MANUAL-derived expectation.
            Assert.That(r.Micro.Zro, Is.EqualTo(expectZ), $"Z for float 0x{bits:X8}");
            Assert.That(r.Micro.Sgn, Is.EqualTo(expectS), $"S for float 0x{bits:X8}");
            // And it must agree with the functional CpuND500 (the golden authority).
            Assert.That(r.Micro.Zro, Is.EqualTo(r.Functional.Zro), "Z must match functional");
            Assert.That(r.Micro.Sgn, Is.EqualTo(r.Functional.Sgn), "S must match functional");
        }

        /// <summary>
        /// Single float TEST of -0.0 (<c>0x80000000</c>): Z=1 and <b>S=0</b> - the sign is FORCED to
        /// zero, so -0.0 tests as NON-negative.
        /// </summary>
        /// <remarks>
        /// <para><b>This pins CORRECT behaviour. It is not a divergence.</b></para>
        /// It was labelled "KNOWN DIVERGENCE #50" and marked <c>[Explicit]</c> while the cause was
        /// unknown. Carved from the raw B30 on 2026-08-30 and adjudicated by Ronny: the microcode is
        /// FAITHFUL here and the functional core was the divergent side, so <c>Test.cs</c> was changed
        /// to match. Both engines now report S=0.
        ///
        /// <para><b>The mechanism</b></para>
        /// <c>0o3001</c> does <c>ALU,AND A,SRF4 B,SC1</c> into <c>D,NONE</c> - it only sets the
        /// micro-flags. <c>0o3171</c> then tests <c>COND,MZRO</c> (one-word condition delay) and:
        ///  - masked value ZERO     -> <c>ALU,FZRO</c> forces the ALU output to 0, and <c>ST,SAVC</c>
        ///    saves the sign FROM THAT ZERO, giving S=0.
        ///  - masked value non-zero -> <c>XOR(SC1,SC14)</c>, and the sign survives.
        ///
        /// The mask is SRF4 = <c>0x7FC00000</c> - exponent and top mantissa bits, NOT a full magnitude
        /// mask. The chain predicts both measured operands:
        ///  - <c>-0.0</c> = <c>0x80000000 AND 0x7FC00000</c> = 0 -> S=0.
        ///  - <c>-1.0</c> = <c>0xBF800000 AND 0x7FC00000</c> = <c>0x3F800000</c> -> S=1 (see the
        ///    TestCase above, which is what refuted the older explanation).
        ///
        /// <para><b>The wrong explanation this replaces</b></para>
        /// The previous comment said the sign is "read off that zeroed result instead of the original
        /// bit 31". That is refutable in one line: the mask CLEARS bit 31, so every negative float
        /// would report S=0 - and the -1.0 case does not. It named the mask correctly and described
        /// the derivation wrongly, which is why it survived so long.
        /// </remarks>
        [Test]
        public void FloatTest_NegZero_SignIsForcedZero_BothEnginesAgree()
        {
            MacroOracleState seed = new MacroOracleState { B = 8192 };
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(TestConst(0x80000000u), seed, 8192, null, null);

            Assert.Multiple(() =>
            {
                Assert.That(r.Micro.Zro, Is.EqualTo(1), "float -0.0: Z=1 (magnitude zero)");
                Assert.That(r.Micro.Sgn, Is.EqualTo(0),
                    "float -0.0: S=0 - the B30 forces the ALU output to zero (ALU,FZRO on COND,MZRO) "
                    + "and saves the sign from that");
                Assert.That(r.Micro.Zro, Is.EqualTo(r.Functional.Zro), "Z must match functional");
                Assert.That(r.Micro.Sgn, Is.EqualTo(r.Functional.Sgn),
                    "S must match functional - Test.cs was changed to follow the microcode");
            });
        }
    }
}
