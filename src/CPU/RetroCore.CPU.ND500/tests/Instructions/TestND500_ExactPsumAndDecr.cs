//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Tests.Models;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// PSUM and DECR on floating numbers keep all 23 bits of an F and all 55 bits of a D. A host float has 24 and a host double 53.
    /// </summary>
    /// <remarks>
    /// The expected values were worked out with fractions, each operation rounded once: ND-05.009.4, 7.2.7. The third DECR is a tie, which goes to the even number.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_ExactPsumAndDecr
    {
        /// <summary>
        /// D1 := D1 * D2 + D1. With 53 bits the lowest bit is lost.
        /// </summary>
        [Test]
        public void Psum_Double_KeepsTheLastBit()
        {
            ND500RegisterState before = new ND500RegisterState { PC = 0x1000, A1 = 0x3FF00000, E1 = 0x89ABCDEF, A2 = 0x40D22345, E2 = 0x89ACCDEF };
            ND500RegisterState after = new ND500RegisterState { A1 = 0x4095DEDD, E1 = 0x4204ADA1, A2 = 0x40D22345, E2 = 0x89ACCDEF };
            Run([0xFD, 0x08, 0xD0, 0xD1], before, after);
        }

        /// <summary>
        /// The operand minus 1.0, first with a result whose lowest bits are outside a host number.
        /// </summary>
        /// <param name="assembly">
        /// The instruction.
        /// </param>
        /// <param name="a">
        /// The first word of the operand.
        /// </param>
        /// <param name="e">
        /// The second word.
        /// </param>
        /// <param name="resultA">
        /// The first word of the result.
        /// </param>
        /// <param name="resultE">
        /// The second word.
        /// </param>
        /// <param name="status">
        /// The status register after it: S is bit 7.
        /// </param>
        [TestCase("D DECR A1", 0x40400000u, 0x00000001u, 0x32C00000u, 0x00000000u, 0u)]
        [TestCase("D DECR A1", 0x41C00000u, 0x00000003u, 0x41BE0000u, 0x00000006u, 0u)]
        [TestCase("D DECR A1", 0x3FF00000u, 0x89ABCDEFu, 0xC007FFFFu, 0xBB2A1908u, 0x80u)]
        [TestCase("F DECR A1", 0x41C00001u, 0u, 0x41BE0002u, 0u, 0u)]
        [TestCase("F DECR A1", 0x3FF89ABDu, 0u, 0xC003B2A2u, 0u, 0x80u)]
        [TestCase("F DECR A1", 0x3F912345u, 0u, 0xC02BB72Fu, 0u, 0x80u)]
        public void Decr_KeepsTheLastBits(string assembly, uint a, uint e, uint resultA, uint resultE, uint status)
        {
            var assembled = RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(assembly);
            Assert.That(assembled.Success, Is.True, assembly);
            int[] bytes = new int[assembled.Bytes.Length];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = assembled.Bytes[i];
            }

            Run(bytes, new ND500RegisterState { PC = 0x1000, A1 = a, E1 = e }, new ND500RegisterState { A1 = resultA, E1 = resultE, ST = status });
        }

        private static void Run(int[] bytes, ND500RegisterState before, ND500RegisterState after)
        {
            after.PC = 0x1000u + (uint)bytes.Length;
            ND500Test test = new ND500Test { Name = "exact", Bytes = bytes, Initial = new ND500State { Regs = before }, Final = new ND500State { Regs = after } };
            TestResult result = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(result.Passed, Is.True, result.ToString());
        }
    }
}
