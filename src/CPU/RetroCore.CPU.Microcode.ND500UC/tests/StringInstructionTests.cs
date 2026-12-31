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
    /// String instructions and block moves on the new fetch unit. Expected values follow from ND-05.009.4, chapter 14 and
    /// 15.1.
    /// </summary>
    [TestFixture]
    public sealed class StringInstructionTests
    {
        private const uint Local = 0x2000;
        private const uint Source = 0x3000;
        private const uint Destination = 0x3100;
        private const uint Table = 0x3200;

        // Address codes: the descriptors at B.8 (source) and B.16 (destination), a byte at B.24, B.28, and registers.
        private const byte S = 0x42;
        private const byte D = 0x44;
        private const byte M24 = 0x46;
        private const byte M28 = 0x47;
        private const byte R1 = 0xD0;
        private const byte R2 = 0xD1;

        private static readonly byte[] Letters = "ABCDEFGHIJKLMNOP"u8.ToArray();

        private static OracleState Run(byte[] code, OracleState seed, int sourceLength, int destinationLength, byte[] source,
            byte[] destination, out byte[] after)
        {
            seed.B = Local;
            List<OracleRunner.MemCell> memory =
            [
                new OracleRunner.MemCell(Local + 8, 4, (uint)sourceLength), new OracleRunner.MemCell(Local + 12, 4, Source),
                new OracleRunner.MemCell(Local + 16, 4, (uint)destinationLength), new OracleRunner.MemCell(Local + 20, 4, Destination),
                // B.24 is a blank and other bytes after it; B.28 is the word 3.
                new OracleRunner.MemCell(Local + 24, 4, 0x20414243), new OracleRunner.MemCell(Local + 28, 4, 3),
            ];
            for (int i = 0; i < source.Length; i++)
            {
                memory.Add(new OracleRunner.MemCell(Source + (uint)i, 1, source[i]));
            }

            for (int i = 0; i < destination.Length; i++)
            {
                memory.Add(new OracleRunner.MemCell(Destination + (uint)i, 1, destination[i]));
            }

            for (int i = 0; i < 256; i++)
            {
                // The table turns capital letters into small ones.
                memory.Add(new OracleRunner.MemCell(Table + (uint)i, 1, (uint)(i is >= 'A' and <= 'Z' ? i + 32 : i)));
            }

            OracleRunner.MemCell[] check = new OracleRunner.MemCell[16];
            for (int i = 0; i < check.Length; i++)
            {
                check[i] = new OracleRunner.MemCell(Destination + (uint)i, 1, 0);
            }

            long taken = 0;
            OracleState state = OracleRunner.RunMicroOnly(code, seed, memory.ToArray(), check, out uint[] cells,
                microInspect: cpu => taken = cpu.Prefetch.Board.OperandInstructionsTaken);
            Assert.That(taken, Is.EqualTo(1), "instructions with an operand on the new unit");
            after = new byte[cells.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                after[i] = (byte)cells[i];
            }

            return state;
        }

        private static string Text(byte[] bytes)
        {
            // Bytes that were not written are 0.
            return System.Text.Encoding.Latin1.GetString(bytes).Replace('\0', '.');
        }

        /// <summary>SMOVE and its relatives: "ABCDEFGHIJKLMNOP" to an destination of zeros.</summary>
        /// <param name="code">The instruction.</param>
        /// <param name="from">Length of the source, in elements.</param>
        /// <param name="to">Length of the destination.</param>
        /// <param name="expected">The destination after.</param>
        /// <param name="i1">I1 after.</param>
        /// <param name="i2">I2 after.</param>
        /// <param name="k">K after: the destination is full, or a character has ended it.</param>
        [TestCase(new byte[] { 0xFD, 0x67, S, D }, 4, 6, "ABCD............", 4, 4, 0, Description = "BY SMOVE")]
        [TestCase(new byte[] { 0xFD, 0x67, S, D }, 6, 3, "ABC.............", 3, 3, 1, Description = "BY SMOVE, destination full")]
        [TestCase(new byte[] { 0xFD, 0x66, S, D }, 24, 32, "ABC.............", 24, 24, 0, Description = "BI SMOVE")]
        [TestCase(new byte[] { 0xFD, 0x68, S, D }, 3, 4, "ABCDEF..........", 3, 3, 0, Description = "H SMOVE")]
        [TestCase(new byte[] { 0xFD, 0x69, S, D }, 2, 4, "ABCDEFGH........", 2, 2, 0, Description = "W SMOVE")]
        [TestCase(new byte[] { 0xFD, 0x6A, S, D }, 2, 4, "ABCDEFGH........", 2, 2, 0, Description = "F SMOVE")]
        [TestCase(new byte[] { 0xFD, 0x6B, S, D }, 1, 2, "ABCDEFGH........", 1, 1, 0, Description = "D SMOVE")]
        [TestCase(new byte[] { 0xFD, 0x77, S, D, 0x03 }, 8, 8, "ABC.............", 3, 3, 0, Description = "BY SMOVN, 3")]
        [TestCase(new byte[] { 0xFD, 0x77, S, D, M28 }, 8, 8, "ABC.............", 3, 3, 0, Description = "BY SMOVN, the count in memory")]
        [TestCase(new byte[] { 0xFD, 0x78, S, D, 0x03 }, 8, 8, "ABCDEF..........", 3, 3, 0, Description = "H SMOVN")]
        [TestCase(new byte[] { 0xFD, 0x79, S, D, 0x02 }, 4, 4, "ABCDEFGH........", 2, 2, 0, Description = "W SMOVN")]
        [TestCase(new byte[] { 0xFD, 0x7B, S, D, 0x01 }, 2, 2, "ABCDEFGH........", 1, 1, 0, Description = "D SMOVN")]
        [TestCase(new byte[] { 0xFD, 0x74, S, D, 0xC4, 0, 0, 0x32, 0 }, 4, 6, "abcd............", 4, 4, 0, Description = "BY SMVTR")]
        public void Moves(byte[] code, int from, int to, string expected, int i1, int i2, int k)
        {
            OracleState after = Run(code, new OracleState(), from, to, Letters, [], out byte[] bytes);
            Assert.That((Text(bytes), after.X[0], after.X[1], after.K), Is.EqualTo((expected, (uint)i1, (uint)i2, k)));
        }

        /// <summary>
        /// Fills. The register in the code is the value: I1 = "abcd" as a word, D1 = "ABCDEFGH". I2 is 1, the first element
        /// that is filled.
        /// </summary>
        /// <param name="code">The instruction.</param>
        /// <param name="length">Elements of the destination.</param>
        /// <param name="expected">The destination after.</param>
        /// <param name="i2">I2 after.</param>
        /// <param name="k">K after; -1 when this test has no proof for it.</param>
        [TestCase(new byte[] { 0xFD, 0x80, D }, 4, ".ddd............", 4, 1, Description = "BY1 SFILL")]
        [TestCase(new byte[] { 0xFD, 0x84, D }, 3, "..cdcd..........", 3, 1, Description = "H1 SFILL")]
        [TestCase(new byte[] { 0xFD, 0x88, D }, 3, "....abcdabcd....", 3, 1, Description = "W1 SFILL")]
        [TestCase(new byte[] { 0xFD, 0x8C, D }, 3, "....ABCDABCD....", 3, 1, Description = "F1 SFILL")]
        [TestCase(new byte[] { 0xFD, 0x90, D }, 2, "........ABCDEFGH", 2, 1, Description = "D1 SFILL")]
        [TestCase(new byte[] { 0xFD, 0x98, D, 0x02 }, 6, ".dd.............", 3, 0, Description = "BY1 SFILLN, 2")]
        [TestCase(new byte[] { 0xFD, 0x9C, D, 0x02 }, 6, "..cdcd..........", 3, 0, Description = "H1 SFILLN, 2")]
        [TestCase(new byte[] { 0xFD, 0xA0, D, 0x02 }, 6, "....abcdabcd....", 3, 0, Description = "W1 SFILLN, 2")]
        [TestCase(new byte[] { 0xFD, 0xA4, D, 0x02 }, 6, "....ABCDABCD....", 3, 0, Description = "F1 SFILLN, 2")]
        [TestCase(new byte[] { 0xFD, 0xA8, D, 0x01 }, 6, "........ABCDEFGH", 2, 0, Description = "D1 SFILLN, 1")]
        public void Fills(byte[] code, int length, string expected, int i2, int k)
        {
            OracleState seed = new OracleState();
            seed.X[0] = 0x61626364;
            seed.X[1] = 1;
            seed.A[0] = 0x41424344;
            seed.E[0] = 0x45464748;
            OracleState after = Run(code, seed, 0, length, [], [], out byte[] bytes);
            Assert.That((Text(bytes), after.X[0], after.X[1], after.K), Is.EqualTo((expected, 0x61626364u, (uint)i2, k)));
        }

        /// <summary>
        /// Comparisons and searches. The pad byte at B.24 is a blank with other bytes after it: only the first byte of an
        /// operand of type BY is the operand.
        /// </summary>
        /// <param name="code">The instruction.</param>
        /// <param name="first">The first string.</param>
        /// <param name="second">The second string.</param>
        /// <param name="k">K after.</param>
        /// <param name="z">Z after.</param>
        /// <param name="s">S after.</param>
        /// <param name="i1">I1 after.</param>
        /// <param name="i2">I2 after.</param>
        [TestCase(new byte[] { 0xFD, 0xAC, S, D }, "ABC", "ABC", 0, 1, 0, 3, 3, Description = "SCOMP: exact match")]
        [TestCase(new byte[] { 0xFD, 0xAC, S, D }, "ABC", "ABD", 1, 0, 1, 2, 2, Description = "SCOMP: smaller")]
        [TestCase(new byte[] { 0xFD, 0xAC, S, D }, "ABCD", "ABC", 0, 0, 0, 3, 3, Description = "SCOMP: the first is longer")]
        [TestCase(new byte[] { 0xFD, 0xAD, S, D, 0xC4, 0, 0, 0x32, 0 }, "ABC", "abc", 0, 1, 0, 3, 3, Description = "SCOTR: exact match")]
        [TestCase(new byte[] { 0xFD, 0xBE, S, D, M24 }, "AB", "AB  ", 0, 1, 0, 2, 4, Description = "SCOPA, the pad byte in memory")]
        [TestCase(new byte[] { 0xFD, 0xBE, S, D, 0xCD, 0x20 }, "AB", "AB  ", 0, 1, 0, 2, 4, Description = "SCOPA, the pad byte in the instruction")]
        [TestCase(new byte[] { 0xFD, 0xBF, S, D, 0xC4, 0, 0, 0x32, 0, M24 }, "AB", "ab  ", 0, 1, 0, 2, 4, Description = "SCOPT")]
        [TestCase(new byte[] { 0xFD, 0xAE, S, M24 }, "  A", "", 0, 0, 0, 2, 0, Description = "SSKIP: blanks, then a greater byte")]
        [TestCase(new byte[] { 0xFD, 0xB0, S, M24 }, "AB C", "", 0, 1, 0, 2, 0, Description = "BY SLOCA: a blank")]
        [TestCase(new byte[] { 0xFD, 0xB0, S, M24 }, "ABC", "", 0, 0, 0, 3, 0, Description = "BY SLOCA: no blank")]
        // The names of the two cases with a character 1 are given: the runner does not find a case back by a name with a control character in it.
        [TestCase(new byte[] { 0xFD, 0xAF, S, 0x01 }, "\u0001AAAAAAA", "", 0, 1, 0, 7, 0, Description = "BI SLOCA: the first one is bit 0 of the first byte", TestName = "Compares_BitSlocaFirstByte")]
        [TestCase(new byte[] { 0xFD, 0xB1, S, M24, 0xC4, 0, 0, 0x32, 0 }, "AB C", "", 0, 0, 0, 0, 0, Description = "SSCAN: 'a' has the blank's bit")]
        [TestCase(new byte[] { 0xFD, 0xB2, S, M24, 0xC4, 0, 0, 0x32, 0 }, "AB\u0001C", "", 0, 1, 0, 2, 0, Description = "SSPAN: 1 has not", TestName = "Compares_SspanStopsAtOne")]
        [TestCase(new byte[] { 0xFD, 0xB3, S, D }, "CD", "ABCDE", 0, 1, 0, 0, 2, Description = "SMATCH")]
        public void Compares(byte[] code, string first, string second, int k, int z, int s, int i1, int i2)
        {
            OracleState after = Run(code, new OracleState(), first.Length, second.Length, System.Text.Encoding.Latin1.GetBytes(first),
                System.Text.Encoding.Latin1.GetBytes(second), out _);
            Assert.That((after.K, after.Zro, after.Sgn, after.X[0], after.X[1]), Is.EqualTo((k, z, s, (uint)i1, (uint)i2)));
        }

        /// <summary>
        /// Block moves. The operands are the first elements: 0x3000 and 0x3100. The registers are those of the fills.
        /// </summary>
        /// <param name="code">The instruction.</param>
        /// <param name="expected">The destination after.</param>
        [TestCase(new byte[] { 0xFD, 0x20, 0xC4, 0, 0, 0x30, 0, 0xC4, 0, 0, 0x31, 0, 0x05 }, "ABCDE...........", Description = "BY BMOVE")]
        [TestCase(new byte[] { 0xFE, 0x78, 0xC4, 0, 0, 0x30, 0, 0xC4, 0, 0, 0x31, 0, 0x03 }, "ABCDEF..........", Description = "H BMOVE")]
        [TestCase(new byte[] { 0xFE, 0x79, 0xC4, 0, 0, 0x30, 0, 0xC4, 0, 0, 0x31, 0, 0x02 }, "ABCDEFGH........", Description = "W BMOVE")]
        [TestCase(new byte[] { 0xFE, 0x79, 0xC4, 0, 0, 0x30, 0, 0xC4, 0, 0, 0x31, 0, M28 }, "ABCDEFGHIJKL....", Description = "W BMOVE, the count in memory")]
        [TestCase(new byte[] { 0xFE, 0x7A, 0xC4, 0, 0, 0x30, 0, 0xC4, 0, 0, 0x31, 0, 0x02 }, "ABCDEFGH........", Description = "F BMOVE")]
        [TestCase(new byte[] { 0xFE, 0x7B, 0xC4, 0, 0, 0x30, 0, 0xC4, 0, 0, 0x31, 0, 0x02 }, "ABCDEFGHIJKLMNOP", Description = "D BMOVE")]
        [TestCase(new byte[] { 0xFE, 0x79, 0xC4, 0, 0, 0x30, 0, 0xC4, 0, 0, 0x31, 0, 0x00 }, "................", Description = "nothing to move")]
        [TestCase(new byte[] { 0xFD, 0x20, R1, 0xC4, 0, 0, 0x31, 0, 0x05 }, "ddddd...........", Description = "BY BMOVE, a register fills")]
        [TestCase(new byte[] { 0xFE, 0x78, R1, 0xC4, 0, 0, 0x31, 0, 0x03 }, "cdcdcd..........", Description = "H BMOVE, a register")]
        [TestCase(new byte[] { 0xFE, 0x79, R1, 0xC4, 0, 0, 0x31, 0, 0x02 }, "abcdabcd........", Description = "W BMOVE, a register")]
        [TestCase(new byte[] { 0xFE, 0x7A, R1, 0xC4, 0, 0, 0x31, 0, 0x02 }, "ABCDABCD........", Description = "F BMOVE, a register")]
        [TestCase(new byte[] { 0xFE, 0x7B, R1, 0xC4, 0, 0, 0x31, 0, 0x02 }, "ABCDEFGHABCDEFGH", Description = "D BMOVE, a register")]
        [TestCase(new byte[] { 0xFD, 0x20, 0xCD, 0x41, 0xC4, 0, 0, 0x31, 0, 0x03 }, "AAA.............", Description = "BY BMOVE, a constant")]
        [TestCase(new byte[] { 0xFE, 0x7B, 0xCF, 0x41, 0x42, 0x43, 0x44, 0xC4, 0, 0, 0x31, 0, 0x02 }, "ABCD....ABCD....", Description = "D BMOVE, a short constant")]
        public void Blocks(byte[] code, string expected)
        {
            OracleState seed = new OracleState();
            seed.X[0] = 0x61626364;
            seed.A[0] = 0x41424344;
            seed.E[0] = 0x45464748;
            OracleState after = Run(code, seed, 0, 0, Letters, [], out byte[] bytes);
            Assert.That((Text(bytes), after.K, after.Zro, after.Sgn), Is.EqualTo((expected, 0, 0, 0)));
        }

        /// <summary>
        /// A string operand with an index register: the elements are descriptors, 8 bytes each, whatever the type of the
        /// instruction, as for DESC. B.8(R3) with R3 = 1 is the descriptor at B.16.
        /// </summary>
        [Test]
        public void IndexedDescriptor_CountsInDescriptors()
        {
            OracleState seed = new OracleState();
            seed.X[0] = 0x61626364;
            seed.X[2] = 1;
            OracleState after = Run([0xFD, 0x80, 0xD6, 0x08], seed, 1, 3, [], [], out byte[] bytes);
            Assert.That((Text(bytes), after.X[1], after.X[2]), Is.EqualTo(("ddd.............", 3u, 1u)));
        }
    }
}
