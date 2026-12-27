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
    /// BMOVE in FILL mode (Manual 15.1: a constant or register source fills the destination
    /// with count copies of the value), ticked on both engines through the macro oracle.
    /// </summary>
    /// <remarks>
    /// Rung 13 of the octobus swapper ladder (ND5000UC, 2026-09-09). CPU-STAT's PLANC runtime
    /// fills its fresh stack with the pattern 0xF0F0F0F0:
    /// <code>
    ///   0800467F: FE 79 CF F0 F0 F0 F0 F4 00 D1   w bmove $0xF0F0F0F0,r1.(0),r2
    /// </code>
    /// (constant source, register-indexed destination, count in R2). The macro round writes
    /// dest upward (page fault at dest, then runs); the microword round went BMOVEW+3 -> +4 -> +5
    /// -> BMOVEWF_FR (0o6154) and computed the address 0xFFF70010 - a protect violation SINTRAN
    /// reported and that killed the program. The word at 0o1224 branches to BMOVEWF_F (the fill
    /// loop) only when TESTOBJ 38 is FALSE; with the count in a register our model answers true.
    /// These fixtures pin what the instruction must do for both count kinds.
    /// </remarks>
    [TestFixture]
    public class BmoveFillModeTests
    {
        private const uint B = 0x2000;
        private const uint Dest = 0x3000;

        private static MacroInstructionOracle.Result RunFill(byte[] op, uint countInR2)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.B = B;
            seed.X[0] = Dest;        // R1 = destination address (r1.(0))
            seed.X[1] = countInR2;   // R2 = element count (register-count case)
            MacroInstructionOracle.MemCell[] memSeed =
            {
                new MacroInstructionOracle.MemCell(Dest, 4, 0x11111111),
                new MacroInstructionOracle.MemCell(Dest + 4, 4, 0x22222222),
                new MacroInstructionOracle.MemCell(Dest + 8, 4, 0x33333333),
                new MacroInstructionOracle.MemCell(Dest + 12, 4, 0x44444444),   // one past the block: must stay
            };
            MacroInstructionOracle.MemCell[] memCheck =
            {
                new MacroInstructionOracle.MemCell(Dest, 4, 0),
                new MacroInstructionOracle.MemCell(Dest + 4, 4, 0),
                new MacroInstructionOracle.MemCell(Dest + 8, 4, 0),
                new MacroInstructionOracle.MemCell(Dest + 12, 4, 0),
            };
            return MacroInstructionOracle.RunBoth(op, seed, B, memSeed, memCheck);
        }

        private static void AssertFilled(MacroInstructionOracle.Result r, string label)
        {
            Assert.That(r.MicroMem[0], Is.EqualTo(0xF0F0F0F0u), label + ": dest[0] filled (functional=" + r.FunctionalMem[0].ToString("X8") + ")");
            Assert.That(r.MicroMem[1], Is.EqualTo(0xF0F0F0F0u), label + ": dest[1] filled");
            Assert.That(r.MicroMem[2], Is.EqualTo(0xF0F0F0F0u), label + ": dest[2] filled");
            Assert.That(r.MicroMem[3], Is.EqualTo(0x44444444u), label + ": the word past the block is untouched");
            Assert.That(r.Match, Is.True, label + ": engines differ: " + r.Diff);
        }

        /// <summary>CPU-STAT's exact instruction: constant source, count in R2.</summary>
        [Test]
        public void WordFill_ConstantSource_CountInRegister_FillsDestUpward()
        {
            byte[] op = { 0xFE, 0x79, 0xCF, 0xF0, 0xF0, 0xF0, 0xF0, 0xF4, 0x00, 0xD1 };
            AssertFilled(RunFill(op, 3), "w bmove $F0F0F0F0,r1.(0),r2 (count 3 in R2)");
        }

        /// <summary>The same fill with the count as a short constant (0xCD 3).</summary>
        [Test]
        public void WordFill_ConstantSource_ConstantCount_FillsDestUpward()
        {
            byte[] op = { 0xFE, 0x79, 0xCF, 0xF0, 0xF0, 0xF0, 0xF0, 0xF4, 0x00, 0xCD, 0x03 };
            AssertFilled(RunFill(op, 0), "w bmove $F0F0F0F0,r1.(0),$3 (constant count)");
        }
    }
}
