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
    /// `bi set1 $abs+` - a BIT-typed SET1 whose operand is an ABSOLUTE address POST-INDEXED by a
    /// register (the bit number). Rung 15 of the octobus swapper ladder (ND5000UC, 2026-09-09):
    /// CPU-STAT's runtime marks a segment in a bit array right after its stack fill,
    /// <code>
    ///   080046D5: 0C C4 08 00 0E 8C        w1 :=    $0x8000E8C
    ///   080046DB: FC AA D0 25              w shl    r1,$0x25          (r1 := segment number)
    ///   080046DF: FC 86 E0 08 00 0B 8C     bi set1  $0x8000B8C+       (set bit r1 of the array)
    /// </code>
    /// and on the microword round the CPU ended in CLTR_ERR (0o14325, the self-looping
    /// control-store error) at that instruction (run694). Both engines through the macro oracle,
    /// on flat memory: the bit lands where the functional engine puts it and nothing traps.
    /// </summary>
    [TestFixture]
    public class BitSetPostIndexedTests
    {
        private const uint B = 0x2000;
        private const uint Array = 0x3000;

        private static MacroInstructionOracle.Result Run(uint bitNumber)
        {
            // bi set1 $Array+  (FC 86 = BI SET1; E0 = absolute, post-indexed; then the 4-byte address)
            byte[] op = { 0xFC, 0x86, 0xE0, (byte)(Array >> 24), (byte)((Array >> 16) & 0xFF), (byte)((Array >> 8) & 0xFF), (byte)(Array & 0xFF) };
            MacroOracleState seed = new MacroOracleState();
            seed.B = B;
            seed.X[0] = bitNumber;   // R1 = the bit index
            MacroInstructionOracle.MemCell[] memSeed =
            {
                new MacroInstructionOracle.MemCell(Array, 4, 0),
                new MacroInstructionOracle.MemCell(Array + 4, 4, 0),
            };
            MacroInstructionOracle.MemCell[] memCheck =
            {
                new MacroInstructionOracle.MemCell(Array, 4, 0),
                new MacroInstructionOracle.MemCell(Array + 4, 4, 0),
            };
            return MacroInstructionOracle.RunBoth(op, seed, B, memSeed, memCheck);
        }

        [Test]
        public void BitSet_AbsolutePostIndexed_Bit13_MatchesFunctional()
        {
            MacroInstructionOracle.Result r = Run(13);
            Assert.That(r.Match, Is.True, "engines differ: " + r.Diff);
            Assert.That(r.MicroMem[0] | r.MicroMem[1], Is.Not.EqualTo(0u), "some bit of the array must be set (functional word0=" + r.FunctionalMem[0].ToString("X8") + " word1=" + r.FunctionalMem[1].ToString("X8") + ")");
        }

        [Test]
        public void BitSet_AbsolutePostIndexed_Bit1_MatchesFunctional()
        {
            MacroInstructionOracle.Result r = Run(1);
            Assert.That(r.Match, Is.True, "engines differ: " + r.Diff);
            Assert.That(r.MicroMem[0] | r.MicroMem[1], Is.Not.EqualTo(0u), "some bit of the array must be set");
        }
    }
}
