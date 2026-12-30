//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Instructions with two and three operands on the new fetch unit. Expected values follow from the
    /// descriptions in ND-05.009.4, chapters 10 to 12 and 15.
    /// </summary>
    [TestFixture]
    public sealed class SeveralOperandsTests
    {
        private const uint Local = 0x2000;

        // Float values: the 64-bit ones have zero in the least significant half.
        private const uint F1 = 0x40400000;
        private const uint F2 = 0x40800000;
        private const uint F3 = 0x40A00000;
        private const uint F7 = 0x40F00000;

        // Address codes: B.8, B.12, B.16, B.24, and registers 1 to 3.
        private const byte M8 = 0x42;
        private const byte M12 = 0x43;
        private const byte M16 = 0x44;
        private const byte M24 = 0x46;
        private const byte R1 = 0xD0;
        private const byte R2 = 0xD1;
        private const byte R3 = 0xD2;

        private static OracleState Run(byte[] code, OracleState seed, uint[] cells, out uint[] after)
        {
            seed.B = Local;
            OracleRunner.MemCell[] memory = new OracleRunner.MemCell[cells.Length];
            for (int i = 0; i < memory.Length; i++)
            {
                memory[i] = new OracleRunner.MemCell(Local + 8 + (uint)(4 * i), 4, cells[i]);
            }

            long taken = 0;
            OracleState state = OracleRunner.RunMicroOnly(code, seed, memory, memory, out after,
                microInspect: cpu => taken = cpu.Prefetch.Board.OperandInstructionsTaken);
            Assert.That(taken, Is.EqualTo(1), "instructions with an operand on the new unit");
            return state;
        }

        /// <summary>
        /// Word instructions. Before: B.8 = 7, B.12 = 3, B.16 = 100, R1 = 10, R2 = 2. After: the three cells, R1 and R2.
        /// </summary>
        /// <param name="code">The instruction.</param>
        /// <param name="b8">B.8 after.</param>
        /// <param name="b12">B.12 after.</param>
        /// <param name="b16">B.16 after.</param>
        /// <param name="r1">R1 after.</param>
        /// <param name="r2">R2 after.</param>
        [TestCase(new byte[] { 0x1A, M8, M12 }, 7, 7, 100, 10, 2, Description = "MOVE")]
        [TestCase(new byte[] { 0x1A, R1, R2 }, 7, 3, 100, 10, 10, Description = "MOVE R1,R2")]
        [TestCase(new byte[] { 0x1A, M8, R2 }, 7, 3, 100, 10, 7, Description = "MOVE B.8,R2")]
        [TestCase(new byte[] { 0x1A, 0x05, M16 }, 7, 3, 5, 10, 2, Description = "MOVE 5,B.16")]
        [TestCase(new byte[] { 0x52, M8, M12 }, 3, 7, 100, 10, 2, Description = "SWAP")]
        [TestCase(new byte[] { 0x52, R1, M8 }, 10, 3, 100, 7, 2, Description = "SWAP R1,B.8")]
        [TestCase(new byte[] { 0x52, M8, R1 }, 10, 3, 100, 7, 2, Description = "SWAP B.8,R1")]
        [TestCase(new byte[] { 0x52, R1, R2 }, 7, 3, 100, 2, 10, Description = "SWAP R1,R2")]
        [TestCase(new byte[] { 0x53, M8, M12 }, 10, 3, 100, 10, 2, Description = "ADD2")]
        [TestCase(new byte[] { 0x53, R1, M8 }, 7, 3, 100, 17, 2, Description = "ADD2 R1,B.8")]
        [TestCase(new byte[] { 0x53, M8, R1 }, 17, 3, 100, 10, 2, Description = "ADD2 B.8,R1")]
        [TestCase(new byte[] { 0x53, M8, 0x05 }, 12, 3, 100, 10, 2, Description = "ADD2 B.8,5")]
        [TestCase(new byte[] { 0xE0, M8, M12 }, 4, 3, 100, 10, 2, Description = "SUB2")]
        [TestCase(new byte[] { 0xFC, 0x5F, R1, M12 }, 7, 3, 100, 30, 2, Description = "MUL2 R1,B.12")]
        [TestCase(new byte[] { 0xFC, 0x64, M16, M12 }, 7, 3, 33, 10, 2, Description = "DIV2 B.16,B.12")]
        [TestCase(new byte[] { 0xFC, 0x69, M8, M12, M16 }, 7, 3, 10, 10, 2, Description = "ADD3")]
        [TestCase(new byte[] { 0xFC, 0x69, M8, R1, R2 }, 7, 3, 100, 10, 17, Description = "ADD3 B.8,R1,R2")]
        [TestCase(new byte[] { 0xFC, 0x6E, R1, M12, M8 }, 7, 3, 100, 10, 2, Description = "SUB3 R1,B.12,B.8")]
        [TestCase(new byte[] { 0xFC, 0x73, M8, M12, R2 }, 7, 3, 100, 10, 21, Description = "MUL3")]
        [TestCase(new byte[] { 0xFC, 0x78, M16, M8, M12 }, 7, 14, 100, 10, 2, Description = "DIV3")]
        [TestCase(new byte[] { 0xFC, 0x7C, M16, M8, M12 }, 7, 14, 100, 2, 2, Description = "DIV4: the remainder to R1")]
        [TestCase(new byte[] { 0xFC, 0x7C, M16, M8, R2 }, 7, 3, 100, 2, 14, Description = "DIV4 to a register")]
        [TestCase(new byte[] { 0xA8, M8, M12 }, 7, 3, 100, 73, 2, Description = "MULAD: R1 * 7 + 3")]
        [TestCase(new byte[] { 0xFD, 0x00, M8, M12 }, 7, 3, 100, 31, 2, Description = "PSUM: 7 * 3 + R1")]
        [TestCase(new byte[] { 0xFC, 0xD0, M8, M12 }, 7, 3, 100, 343, 2, Description = "IXI: 7 to the third")]
        [TestCase(new byte[] { 0xFC, 0xAA, M8, 0x04 }, 112, 3, 100, 10, 2, Description = "SHL B.8,4")]
        [TestCase(new byte[] { 0xFC, 0xAA, R1, 0x04 }, 7, 3, 100, 160, 2, Description = "SHL R1,4")]
        [TestCase(new byte[] { 0xFD, 0xD0, M8, 0x01 }, 7, 3, 100, 1, 2, Description = "GETBI bit 1")]
        [TestCase(new byte[] { 0xFD, 0xDC, M8, 0x01 }, 5, 3, 100, 10, 2, Description = "PUTBI: bit 0 of R1 to bit 1")]
        [TestCase(new byte[] { 0xFE, 0x7F, M8, 0x01 }, 5, 3, 100, 10, 2, Description = "CLEBI bit 1")]
        [TestCase(new byte[] { 0xFE, 0x82, M8, 0x04 }, 23, 3, 100, 10, 2, Description = "SETBI bit 4")]
        [TestCase(new byte[] { 0xFD, 0xE8, M8, 0x01, 0x02 }, 7, 3, 100, 3, 2, Description = "GETBF: bits 1 and 2")]
        [TestCase(new byte[] { 0xFD, 0xF4, M8, 0x04, 0x04 }, 167, 3, 100, 10, 2, Description = "PUTBF: R1 to bits 4 to 7")]
        public void Word(byte[] code, int b8, int b12, int b16, int r1, int r2)
        {
            OracleState seed = new OracleState();
            seed.X[0] = 10;
            seed.X[1] = 2;
            OracleState after = Run(code, seed, [7, 3, 100], out uint[] cells);
            Assert.That((cells[0], cells[1], cells[2], after.X[0], after.X[1]),
                Is.EqualTo(((uint)b8, (uint)b12, (uint)b16, (uint)r1, (uint)r2)));
        }

        /// <summary>
        /// 64-bit instructions. Before: B.8 = 1, B.16 = 2, B.24 = 7, D1 = 3. Every destination must get both halves.
        /// </summary>
        /// <param name="code">The instruction.</param>
        /// <param name="b8">B.8 after.</param>
        /// <param name="b16">B.16 after.</param>
        /// <param name="b24">B.24 after.</param>
        /// <param name="d1">D1 after.</param>
        [TestCase(new byte[] { 0x2C, M8, M16 }, F1, F1, F7, F3, Description = "MOVE")]
        [TestCase(new byte[] { 0x2C, M8, R1 }, F1, F2, F7, F1, Description = "MOVE B.8,D1")]
        [TestCase(new byte[] { 0x2C, 0x01, R1 }, F1, F2, F7, F1, Description = "MOVE 1,D1")]
        [TestCase(new byte[] { 0xFC, 0xDD, M8, M16 }, F2, F1, F7, F3, Description = "SWAP")]
        [TestCase(new byte[] { 0xFC, 0xDD, R1, M8 }, F3, F2, F7, F1, Description = "SWAP D1,B.8")]
        [TestCase(new byte[] { 0xFC, 0xDD, M8, R1 }, F3, F2, F7, F1, Description = "SWAP B.8,D1")]
        [TestCase(new byte[] { 0xFC, 0x57, M8, M16 }, F3, F2, F7, F3, Description = "ADD2")]
        [TestCase(new byte[] { 0xFC, 0x57, M8, 0x01 }, F2, F2, F7, F3, Description = "ADD2 B.8,1")]
        [TestCase(new byte[] { 0xFC, 0x5C, R1, M8 }, F1, F2, F7, F2, Description = "SUB2 D1,B.8")]
        [TestCase(new byte[] { 0xFC, 0x6B, M8, M16, M24 }, F1, F2, F3, F3, Description = "ADD3")]
        [TestCase(new byte[] { 0xFC, 0x6B, M8, M8, R1 }, F1, F2, F7, F2, Description = "ADD3 B.8,B.8,D1")]
        [TestCase(new byte[] { 0xFC, 0x6B, 0x01, 0x02, R1 }, F1, F2, F7, F3, Description = "ADD3 1,2,D1")]
        [TestCase(new byte[] { 0xFC, 0x75, M8, M24, R1 }, F1, F2, F7, F7, Description = "MUL3 B.8,B.24,D1")]
        [TestCase(new byte[] { 0xFC, 0xF4, M16, M8 }, F1, F2, F7, F7, Description = "MULAD: 3 * 2 + 1")]
        [TestCase(new byte[] { 0xFD, 0x08, M16, M16 }, F1, F2, F7, F7, Description = "PSUM: 2 * 2 + 3")]
        public void Double(byte[] code, uint b8, uint b16, uint b24, uint d1)
        {
            OracleState seed = new OracleState();
            seed.A[0] = F3;
            OracleState after = Run(code, seed, [F1, 0, F2, 0, F7, 0], out uint[] cells);
            Assert.That(cells, Is.EqualTo(new[] { b8, 0u, b16, 0u, b24, 0u }));
            Assert.That((after.A[0], after.E[0]), Is.EqualTo((d1, 0u)));
        }

        /// <summary>The halves of a 64-bit swap and move do not change places, also between two registers.</summary>
        [Test]
        public void Double_EachHalfToItsPlace()
        {
            OracleState seed = new OracleState();
            seed.A[0] = 1;
            seed.E[0] = 2;
            seed.A[1] = 3;
            seed.E[1] = 4;
            OracleState after = Run([0xFC, 0xDD, R1, R2], seed, [5, 6], out _);
            Assert.That((after.A[0], after.E[0], after.A[1], after.E[1]), Is.EqualTo((3u, 4u, 1u, 2u)));
            after = Run([0xFC, 0xDD, M8, R2], seed, [5, 6], out uint[] cells);
            Assert.That((cells[0], cells[1], after.A[1], after.E[1]), Is.EqualTo((3u, 4u, 5u, 6u)));
            after = Run([0x2C, R2, R3], seed, [5, 6], out _);
            Assert.That((after.A[2], after.E[2]), Is.EqualTo((3u, 4u)));
        }

        /// <summary>32-bit float instructions, with constants that are converted as the first and as the second operand.</summary>
        /// <param name="code">The instruction.</param>
        /// <param name="b8">B.8 after; 1 before.</param>
        /// <param name="a1">A1 after; 3 before.</param>
        [TestCase(new byte[] { 0xFC, 0x56, R1, M8 }, F1, 0x40C00000u, Description = "ADD2 A1,B.8")]
        [TestCase(new byte[] { 0xFC, 0x56, M8, 0x01 }, F2, F3, Description = "ADD2 B.8,1")]
        [TestCase(new byte[] { 0xFC, 0x6A, 0x01, 0x02, R1 }, F1, F3, Description = "ADD3 1,2,A1")]
        [TestCase(new byte[] { 0xFC, 0x6F, 0x02, M8, R1 }, F1, F1, Description = "SUB3 2,B.8,A1")]
        [TestCase(new byte[] { 0xFC, 0xC0, M8, 0x05 }, F1, F1, Description = "AXI: 1 to the fifth, the exponent is a word")]
        public void Float(byte[] code, uint b8, uint a1)
        {
            OracleState seed = new OracleState();
            seed.A[0] = F3;
            OracleState after = Run(code, seed, [F1], out uint[] cells);
            Assert.That((cells[0], after.A[0]), Is.EqualTo((b8, a1)));
        }

        /// <summary>
        /// Conversions: the result has the type of the destination. A 64-bit sum that goes to a 32-bit register is
        /// one word (002755B).
        /// </summary>
        [Test]
        public void Convert()
        {
            OracleState seed = new OracleState();
            seed.E[1] = 0x55;
            OracleState after = Run([0xFD, 0x56, M8, R1], seed, [7], out _);
            Assert.That(after.A[0], Is.EqualTo(F7), "W FCONV");
            after = Run([0xFD, 0x57, M8, R2], seed, [7], out _);
            Assert.That((after.A[1], after.E[1]), Is.EqualTo((F7, 0u)), "W DCONV");
            after = Run([0xFD, 0x61, M8, R2], seed, [F7, 0], out _);
            Assert.That(after.A[1], Is.EqualTo(F7), "D FCONV");
            after = Run([0xFD, 0x60, M8, R1], seed, [F7, 0], out _);
            Assert.That(after.X[0], Is.EqualTo(7), "D WCONV");
        }

        /// <summary>Both operands of COMP2 reach the comparison.</summary>
        /// <param name="code">The instruction.</param>
        /// <param name="zero">Z after.</param>
        [TestCase(new byte[] { 0x2E, M8, M8 }, true)]
        [TestCase(new byte[] { 0x2E, M8, M12 }, false)]
        [TestCase(new byte[] { 0x2E, M8, 0x07 }, true)]
        [TestCase(new byte[] { 0x2E, 0x07, R1 }, false)]
        public void Compare(byte[] code, bool zero)
        {
            OracleState after = Run(code, new OracleState(), [7, 3], out _);
            Assert.That(after.Zro != 0, Is.EqualTo(zero));
        }

        /// <summary>
        /// Descriptors as first, later and only destination operand. B.8 describes three words at B + 100B, which hold
        /// 20, 21 and 22; the index is R3 = 1 and is stepped once for each use.
        /// </summary>
        /// <param name="code">The instruction.</param>
        /// <param name="r1">R1 after; 10 before.</param>
        /// <param name="element1">Element 1 after.</param>
        /// <param name="index">R3 after.</param>
        [TestCase(new byte[] { 0x53, R1, 0xF2, M8 }, 31, 21, 2, Description = "ADD2 R1,DESC: the later operand is read")]
        [TestCase(new byte[] { 0x53, 0xF2, M8, R1 }, 10, 31, 2, Description = "ADD2 DESC,R1: read and written")]
        [TestCase(new byte[] { 0x1A, 0xF2, M8, R1 }, 21, 21, 2, Description = "MOVE DESC,R1")]
        [TestCase(new byte[] { 0x1A, R1, 0xF2, M8 }, 10, 10, 2, Description = "MOVE R1,DESC: a later operand that is written")]
        [TestCase(new byte[] { 0xFC, 0x69, R1, 0xF2, M8, R1 }, 31, 21, 2, Description = "ADD3 R1,DESC,R1")]
        [TestCase(new byte[] { 0xFC, 0x69, R1, R1, 0xF2, M8 }, 10, 20, 2, Description = "ADD3 R1,R1,DESC")]
        [TestCase(new byte[] { 0xFC, 0x69, 0xF2, M8, 0xF2, M8, R1 }, 43, 21, 3, Description = "ADD3 with two elements: 21 + 22")]
        public void ThroughADescriptor(byte[] code, int r1, int element1, int index)
        {
            OracleState seed = new OracleState();
            seed.X[0] = 10;
            seed.X[2] = 1;
            uint[] cells = new uint[17];
            cells[0] = 3;
            cells[1] = Local + 0x40;
            cells[14] = 20;
            cells[15] = 21;
            cells[16] = 22;
            OracleState after = Run(code, seed, cells, out uint[] result);
            Assert.That((after.X[0], result[15], after.X[2]), Is.EqualTo(((uint)r1, (uint)element1, (uint)index)));
            Assert.That((result[14], result[16]), Is.EqualTo((20u, 22u)), "the elements beside it");
        }

        /// <summary>
        /// A 64-bit array element as a later operand: D1 := D1 op element, or the element := D1. Element 1 is
        /// 2 + 2^-50 (least significant half 16). Where the second operand is read, the microcode takes its least
        /// significant half from EA1 + 4.
        /// </summary>
        /// <param name="code">The instruction.</param>
        /// <param name="most">D1 after, most significant half; 1 before.</param>
        /// <param name="least">D1 after, least significant half; 0 before.</param>
        /// <param name="element">The least significant half of the element after.</param>
        [TestCase(new byte[] { 0x2C, R1, 0xF2, M8 }, F1, 0u, 0u, Description = "MOVE D1,DESC")]
        [TestCase(new byte[] { 0x2C, 0xF2, M8, R1 }, F2, 16u, 16u, Description = "MOVE DESC,D1")]
        [TestCase(new byte[] { 0xFC, 0x6B, 0xF2, M8, R1, R1 }, F3, 16u, 16u, Description = "ADD3 DESC,D1,D1")]
        [TestCase(new byte[] { 0xFC, 0x6B, R1, 0xF2, M8, R1 }, F3, 16u, 16u, Description = "ADD3 D1,DESC,D1")]
        [TestCase(new byte[] { 0xFC, 0x57, R1, 0xF2, M8 }, F3, 16u, 16u, Description = "ADD2 D1,DESC")]
        public void Double_ThroughADescriptor(byte[] code, uint most, uint least, uint element)
        {
            OracleState seed = new OracleState();
            seed.A[0] = F1;
            seed.X[2] = 1;
            uint[] cells = new uint[18];
            cells[0] = 3;
            cells[1] = Local + 0x40;
            cells[16] = F2;
            cells[17] = 16;
            OracleState after = Run(code, seed, cells, out uint[] result);
            Assert.That((after.A[0], after.E[0], result[17], after.X[2]), Is.EqualTo((most, least, element, 2u)));
        }

        /// <summary>
        /// The second operand is on a page that is not in the address translation table. The instruction starts again
        /// and gives the right result.
        /// </summary>
        /// <param name="code">The instruction.</param>
        /// <param name="first">The first operand after; 7 before.</param>
        /// <param name="second">The second operand after; 3 before.</param>
        [TestCase(new byte[] { 0x53, M8, M12 }, 10u, 3u, Description = "ADD2")]
        [TestCase(new byte[] { 0x52, M8, M12 }, 3u, 7u, Description = "SWAP")]
        [TestCase(new byte[] { 0x1A, M8, M12 }, 7u, 7u, Description = "MOVE")]
        [TestCase(new byte[] { 0xFC, 0x69, M8, M12, M12 }, 7u, 10u, Description = "ADD3")]
        public void SecondOperandOnAnotherPage(byte[] code, uint first, uint second)
        {
            CpuND500UC? engine = null;
            OracleState seed = new OracleState { B = 0x27F4 };
            OracleRunner.MmuPage[] map = [new OracleRunner.MmuPage(4, 16), new OracleRunner.MmuPage(5, 20)];
            OracleRunner.MemCell[] memory = [new OracleRunner.MemCell(0x87FC, 4, 7), new OracleRunner.MemCell(0xA000, 4, 3)];
            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memory, memory, map, microSetup: cpu => engine = cpu);
            Assert.That(r.Micro, Is.Not.Null, r.UnsupportedReason);
            Assert.That(engine!.Prefetch.Board.OperandInstructionsTaken, Is.GreaterThan(1), "started again on the new unit");
            Assert.That((engine.Memory!.Read(0x87FC, 4), engine.Memory.Read(0xA000, 4)), Is.EqualTo((first, second)));
        }
    }
}
