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
    /// A :B / :H constant operand of a W instruction is SIGN-EXTENDED (ND-500 Reference Manual
    /// Table 13), both engines through the macro oracle.
    /// </summary>
    /// <remarks>
    /// Rung 17 of the octobus swapper ladder (ND5000UC, 2026-09-09, run700). CPU-STAT's runtime:
    /// <code>
    ///   08004625: 53 C4 08 00 0D F8 CE F7 FF    w add2 $0x8000DF8,$0xF7FF     ([DF8] = 0x20801 -> 0x20000)
    ///   0800464D: 53 C4 08 00 0D F8 3C          w add2 $0x8000DF8,$0x3C       (:S = -4 -> 0x1FFFC)
    ///   0800465B: 0C C4 08 00 0D F8             w1 := $0x8000DF8
    ///   0800467F: FE 79 CF F0 F0 F0 F0 F4 00 D1 w bmove $0xF0F0F0F0,r1.(0),r2  (count = 0x1FFFC>>2)
    /// </code>
    /// The microword engine read CE F7 FF as +0xF7FF, so the stack top became 0x30000, the fill
    /// count 0xBFFF words, and the fill ran off the 128 KB stack segment: SINTRAN printed
    /// "ADDRESS OUTSIDE DATA SEGMENT ... Logical address 0 410000B, Physical segment 13D". The
    /// macro control's fill stopped at 0x1F800.
    /// </remarks>
    [TestFixture]
    public class ConstantSignExtensionTests
    {
        private const uint B = 0x2000;
        private const uint Cell = 0x3000;

        private static MacroInstructionOracle.Result Run(byte[] op, uint cellSeed)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.B = B;
            MacroInstructionOracle.MemCell[] memSeed = { new MacroInstructionOracle.MemCell(Cell, 4, cellSeed) };
            MacroInstructionOracle.MemCell[] memCheck = { new MacroInstructionOracle.MemCell(Cell, 4, 0) };
            return MacroInstructionOracle.RunBoth(op, seed, B, memSeed, memCheck);
        }

        /// <summary>CPU-STAT's exact instruction: a halfword constant 0xF7FF added to a word cell.</summary>
        [Test]
        public void WordAdd2_HalfwordConstant_IsSignExtended()
        {
            byte[] op = { 0x53, 0xC4, 0x00, 0x00, 0x30, 0x00, 0xCE, 0xF7, 0xFF };   // w add2 $Cell,$0xF7FF
            MacroInstructionOracle.Result r = Run(op, 0x00020801);
            Assert.That(r.MicroMem[0], Is.EqualTo(0x00020000u), "0x20801 + (-0x801) (functional=" + r.FunctionalMem[0].ToString("X8") + ")");
            Assert.That(r.FunctionalMem[0], Is.EqualTo(0x00020000u), "the functional engine agrees");
            AssertEnginesAgree(r);
        }

        /// <summary>
        /// Both engines must now AGREE on the word add2 whose addend is negative (0x20801 +
        /// 0xFFFFF7FF), with the constant supplied as :H OR as a full :W. The C flag is the UNSIGNED
        /// carry out of the MSB (Ref 11.5), which the microcode ADD2 (@0o272 ALU,A+B ST,SAVA) latches
        /// and CpuND5000UC computes; CpuND500 used to compute it from the SIGNED sum (bit 32 of a
        /// signed long), giving C=0 where the hardware gives C=1 - fixed in Add2.cs (ND5000UC B23,
        /// 2026-09-10). These fixtures pin the value AND the (now agreeing) carry.
        /// </summary>
        private static void AssertEnginesAgree(MacroInstructionOracle.Result r)
        {
            Assert.That(r.Match, Is.True, "engines must agree after the B23 carry fix: " + r.Diff);
        }

        /// <summary>
        /// Control for the carry flag: the same add with the negative addend as a full :W constant
        /// (no extension involved). Tells a sign-extension defect apart from an ALU carry one.
        /// </summary>
        [Test]
        public void WordAdd2_WordConstantNegative_Control()
        {
            byte[] op = { 0x53, 0xC4, 0x00, 0x00, 0x30, 0x00, 0xCF, 0xFF, 0xFF, 0xF7, 0xFF };   // w add2 $Cell,$0xFFFFF7FF
            MacroInstructionOracle.Result r = Run(op, 0x00020801);
            Assert.That(r.MicroMem[0], Is.EqualTo(0x00020000u));
            AssertEnginesAgree(r);
        }

        /// <summary>A byte constant 0x80 loaded into a word register is -128.</summary>
        [Test]
        public void WordLoad_ByteConstant_IsSignExtended()
        {
            byte[] op = { 0x0C, 0xCD, 0x80 };   // w1 := $0x80
            MacroInstructionOracle.Result r = Run(op, 0);
            Assert.That(r.Micro.X[0], Is.EqualTo(0xFFFFFF80u), "r1 (functional=" + r.Functional.X[0].ToString("X8") + ")");
            Assert.That(r.Match, Is.True, "engines differ: " + r.Diff);
        }

        /// <summary>A positive halfword constant is unchanged.</summary>
        [Test]
        public void WordLoad_PositiveHalfwordConstant_IsUnchanged()
        {
            byte[] op = { 0x0C, 0xCE, 0x12, 0x34 };   // w1 := $0x1234
            MacroInstructionOracle.Result r = Run(op, 0);
            Assert.That(r.Micro.X[0], Is.EqualTo(0x1234u));
            Assert.That(r.Match, Is.True, "engines differ: " + r.Diff);
        }
    }
}
