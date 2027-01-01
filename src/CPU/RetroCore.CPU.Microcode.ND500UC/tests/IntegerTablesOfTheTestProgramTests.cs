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
    /// Integer division with the results that Norsk Data expects of the machine: the table of BY, H and W / in the module MIARITH-2 of the test program DESMODUR,
    /// version 88.02.01.
    /// </summary>
    /// <remarks>
    /// The quotient is cut towards zero. The most negative number divided by -1 stays as it is, with overflow and S. The table has no divisor of 0.
    /// </remarks>
    [TestFixture]
    public sealed class IntegerTablesOfTheTestProgramTests
    {
        private const uint Local = 0x6000;

        // The bits of ST1 that the program looks at.
        private const uint Looked = 0x17AE0;

        /// <summary>
        /// R1 / a number in memory.
        /// </summary>
        /// <param name="second">
        /// The last byte of the instruction code: BY1 / and H1 / have FC hexadecimal before it, W1 / is one byte.
        /// </param>
        /// <param name="size">
        /// The number of bytes of the operands.
        /// </param>
        /// <param name="a">
        /// The dividend.
        /// </param>
        /// <param name="b">
        /// The divisor.
        /// </param>
        /// <param name="quotient">
        /// The result in the table.
        /// </param>
        /// <param name="status">
        /// The status in the table.
        /// </param>
        [TestCase((byte)0x4C, 1, 0x0u, 0xFFu, 0x0u, 0x20u)]
        [TestCase((byte)0x4C, 1, 0x22u, 0x3u, 0xBu, 0x0u)]
        [TestCase((byte)0x4C, 1, 0x66u, 0xF0u, 0xFAu, 0x80u)]
        [TestCase((byte)0x4C, 1, 0xF0u, 0x5u, 0xFDu, 0x80u)]
        [TestCase((byte)0x4C, 1, 0xFDu, 0xFEu, 0x1u, 0x0u)]
        [TestCase((byte)0x4C, 1, 0x80u, 0xFFu, 0x80u, 0x280u)]
        [TestCase((byte)0x4C, 1, 0x7Eu, 0x7Fu, 0x0u, 0x20u)]
        [TestCase((byte)0x4C, 1, 0x81u, 0x81u, 0x1u, 0x0u)]
        [TestCase((byte)0x50, 2, 0x0u, 0xFFFFu, 0x0u, 0x20u)]
        [TestCase((byte)0x50, 2, 0x2222u, 0x3u, 0xB60u, 0x0u)]
        [TestCase((byte)0x50, 2, 0x6666u, 0xFFF0u, 0xF99Au, 0x80u)]
        [TestCase((byte)0x50, 2, 0xFF00u, 0x5u, 0xFFCDu, 0x80u)]
        [TestCase((byte)0x50, 2, 0xFFFDu, 0xFFFEu, 0x1u, 0x0u)]
        [TestCase((byte)0x50, 2, 0x8000u, 0xFFFFu, 0x8000u, 0x280u)]
        [TestCase((byte)0x50, 2, 0x7FFEu, 0x7FFFu, 0x0u, 0x20u)]
        [TestCase((byte)0x50, 2, 0x8001u, 0x8001u, 0x1u, 0x0u)]
        [TestCase((byte)0x78, 4, 0x0u, 0xFFFFFFFFu, 0x0u, 0x20u)]
        [TestCase((byte)0x78, 4, 0x22222222u, 0x3u, 0xB60B60Bu, 0x0u)]
        [TestCase((byte)0x78, 4, 0x66666666u, 0xFFFFFFF0u, 0xF999999Au, 0x80u)]
        [TestCase((byte)0x78, 4, 0xFFFFFF00u, 0x5u, 0xFFFFFFCDu, 0x80u)]
        [TestCase((byte)0x78, 4, 0xFFFFFFFDu, 0xFFFFFFFEu, 0x1u, 0x0u)]
        [TestCase((byte)0x78, 4, 0x80000000u, 0xFFFFFFFFu, 0x80000000u, 0x280u)]
        [TestCase((byte)0x78, 4, 0x7FFFFFFEu, 0x7FFFFFFFu, 0x0u, 0x20u)]
        [TestCase((byte)0x78, 4, 0x80000001u, 0x80000001u, 0x1u, 0x0u)]
        public void Divide(byte second, int size, uint a, uint b, uint quotient, uint status)
        {
            OracleState seed = new OracleState { B = Local };
            seed.X[0] = a;
            uint s1 = 0;
            byte[] code = size == 4 ? [second, 0x42] : [0xFC, second, 0x42];
            OracleState after = OracleRunner.RunMicroOnly(code, seed, [new OracleRunner.MemCell(Local + 8, (byte)size, b)], [], out _, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 1000);
            uint mask = size == 4 ? 0xFFFFFFFFu : (1u << (8 * size)) - 1;
            Assert.That(((after.X[0] & mask).ToString("X"), (s1 & Looked).ToString("X")), Is.EqualTo((quotient.ToString("X"), status.ToString("X"))));
        }
    }
}
