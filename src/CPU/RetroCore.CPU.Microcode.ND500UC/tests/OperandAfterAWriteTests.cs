//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// An operand whose address needs what the instruction just before it writes: B, R, an index register or a word in memory.
    /// </summary>
    /// <remarks>
    /// The prefetch works out that address while the last word of the instruction before still runs. The board holds it back (5018 sheet 4): gate 14H finds that the step writes
    /// B, R or the index register that the address needs and waits for the write; gate 9A lets the memory request of the word go first.
    /// </remarks>
    [TestFixture]
    public sealed class OperandAfterAWriteTests
    {
        private const uint Local = 0x2000;
        private const uint Mark = 0xAA000000;               // a word in memory holds this and its own address

        /// <summary>
        /// Two instructions; the second is <c>W2 :=</c> with an address that the first one changes.
        /// </summary>
        /// <param name="first">
        /// The first instruction.
        /// </param>
        /// <param name="operand">
        /// The operand of the second.
        /// </param>
        /// <param name="r1">
        /// R1 at the start.
        /// </param>
        /// <param name="expected">
        /// W2 at the end.
        /// </param>
        [TestCase(new byte[] { 0x0C, 0x05 }, new byte[] { 0xD4, 0x20 }, 2u, Mark + 0x2034, Description = "W1 := 5; B.32(R1)")]
        [TestCase(new byte[] { 0x84 }, new byte[] { 0xD4, 0x20 }, 2u, Mark + 0x2020, Description = "W1 CLR; B.32(R1)")]
        [TestCase(new byte[] { 0x4F, 0xD0 }, new byte[] { 0xD4, 0x20 }, 2u, Mark + 0x202C, Description = "W INCR R1; B.32(R1)")]
        [TestCase(new byte[] { 0x54, 0x03 }, new byte[] { 0xD4, 0x20 }, 2u, Mark + 0x2034, Description = "W1 + 3; B.32(R1)")]
        [TestCase(new byte[] { 0x52, 0xD0, 0xD3 }, new byte[] { 0xD4, 0x20 }, 2u, Mark + 0x2034, Description = "W SWAP R1,R4; B.32(R1)")]
        [TestCase(new byte[] { 0xBF, 0xD0, 0x1F, 0x04 }, new byte[] { 0xD4, 0x20 }, 2u, Mark + 0x202C, Description = "W LOOPI R1,31 to the next; B.32(R1)")]
        [TestCase(new byte[] { 0xFC, 0x08, 0xC1, 0x10 }, new byte[] { 0xC1, 0x20 }, 2u, Mark + 0x2120, Description = "B := B.16; B.32")]
        [TestCase(new byte[] { 0xFD, 0x63, 0xC1, 0x10 }, new byte[] { 0xC1, 0x20 }, 2u, Mark + 0x2030, Description = "W BLADDR B.16; B.32")]
        [TestCase(new byte[] { 0x18, 0xC1, 0x10 }, new byte[] { 0xC9, 0x20 }, 2u, Mark + 0x2120, Description = "R := B.16; R.32")]
        [TestCase(new byte[] { 0xBE, 0xC1, 0x10 }, new byte[] { 0xC9, 0x20 }, 2u, Mark + 0x2030, Description = "W RLADDR B.16; R.32")]
        [TestCase(new byte[] { 0x20, 0xC1, 0x20 }, new byte[] { 0xC1, 0x20 }, 2u, 2u, Description = "W1 =: B.32; B.32")]
        [TestCase(new byte[] { 0x20, 0xC1, 0x14 }, new byte[] { 0xC5, 0x14 }, 0x2080u, Mark + 0x2080, Description = "W1 =: B.20; IND(B.20)")]
        public void TheNewValueCounts(byte[] first, byte[] operand, uint r1, uint expected)
        {
            byte[] code = [.. first, 0x0D, .. operand];
            List<OracleRunner.MemCell> memory = new List<OracleRunner.MemCell>();
            for (uint at = Local; at < Local + 0x200; at += 4)
            {
                memory.Add(new OracleRunner.MemCell(at, 4, at == Local + 0x10 ? Local + 0x100 : Mark + at));
            }

            OracleState seed = new OracleState { B = Local, R = Local + 0x40 };
            seed.X[0] = r1;
            seed.X[3] = 5;
            OracleState end = OracleRunner.RunMicroOnly(code, seed, memory.ToArray(), null, out _, microCompletions: 2, budgetOverride: 500);

            Assert.That(end.X[1], Is.EqualTo(expected), $"{end.X[1]:X8}");
            Assert.That(end.P, Is.EqualTo(OracleRunner.Program + (uint)code.Length));
        }
    }
}
