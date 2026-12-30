//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.ND500.Tests.Models;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Constants as step and limit of the float and double float loop instructions.
    /// </summary>
    /// <remarks>
    /// ND-05.009.4, Table 13 "Treatment of constants as operands", rows F and D: a short, byte or
    /// halfword constant is an integer that is converted, a word constant is the float itself (F)
    /// or its upper half (D), and a :D constant of a D instruction is taken as it is. The table
    /// makes no exception for the loop instructions.
    ///
    /// Numbers in the manual's format: 1.0 is 0x40400000, 2.0 0x40800000, 4.0 0x40C00000,
    /// 5.0 0x40D00000; a double has 32 more bits below, all zero here.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    public class TestND500_LoopConstants
    {
        private const uint One = 0x40400000;
        private const uint Two = 0x40800000;
        private const uint Four = 0x40C00000;
        private const uint Five = 0x40D00000;

        private const uint Start = 4096;
        private const uint Target = Start + 0x40;   // every loop here has the displacement 0x40

        private static void Check(string name, int[] bytes, uint indexBefore, uint indexAfter, uint pcAfter)
        {
            ND500Test test = new ND500Test
            {
                Name = name,
                Bytes = bytes,
                Initial = new ND500State { Regs = new ND500RegisterState { PC = Start, ST = 0, A1 = indexBefore, E1 = 0 }, Ram = new int[0][] },
                Final = new ND500State { Regs = new ND500RegisterState { PC = pcAfter, A1 = indexAfter, E1 = 0 }, Ram = new int[0][] },
                MaxInstructions = 1,
            };
            TestResult result = ND500OpcodeTester.ExecuteTest(test);
            Assert.That(result.Passed, Is.True, name + ": " + string.Join("; ", result.Errors));
        }

        /// <summary>
        /// D LOOPD with the limit 2.0 as a :D constant: jumps while the index is 2.0 or more.
        /// </summary>
        [Test]
        public void DLoopd_DoubleConstantLimit_IsTakenAsItIs()
        {
            int[] bytes = { 0xFD, 0x27, 0xD0, 0xCC, 0x40, 0x80, 0, 0, 0, 0, 0, 0, 0x40 };
            Check("D LOOPD r1, 2.0:D from 5.0", bytes, Five, Four, Target);
            Check("D LOOPD r1, 2.0:D from 2.0", bytes, Two, One, Start + 13);
        }

        /// <summary>
        /// F LOOPD with the limit 2.0 as a word constant: the 32 bits are the float.
        /// </summary>
        [Test]
        public void FLoopd_WordConstantLimit_IsTheFloatItself()
        {
            int[] bytes = { 0xFD, 0x26, 0xD0, 0xCF, 0x40, 0x80, 0, 0, 0x40 };
            Check("F LOOPD r1, 2.0:F from 5.0", bytes, Five, Four, Target);
            Check("F LOOPD r1, 2.0:F from 2.0", bytes, Two, One, Start + 9);
        }

        /// <summary>
        /// D LOOPD with the word constant 0x40800000: the upper half of the double 2.0.
        /// </summary>
        [Test]
        public void DLoopd_WordConstantLimit_IsTheUpperHalf()
        {
            int[] bytes = { 0xFD, 0x27, 0xD0, 0xCF, 0x40, 0x80, 0, 0, 0x40 };
            Check("D LOOPD r1, 2.0:F from 5.0", bytes, Five, Four, Target);
            Check("D LOOPD r1, 2.0:F from 2.0", bytes, Two, One, Start + 9);
        }

        /// <summary>
        /// A short constant is an integer and becomes a float: $2 is the limit 2.0.
        /// </summary>
        [Test]
        public void Loopd_ShortConstantLimit_IsConverted()
        {
            Check("F LOOPD r1, $2 from 5.0", new[] { 0xFD, 0x26, 0xD0, 0x02, 0x40 }, Five, Four, Target);
            Check("F LOOPD r1, $2 from 2.0", new[] { 0xFD, 0x26, 0xD0, 0x02, 0x40 }, Two, One, Start + 5);
            Check("D LOOPD r1, $2 from 5.0", new[] { 0xFD, 0x27, 0xD0, 0x02, 0x40 }, Five, Four, Target);
        }

        /// <summary>
        /// D LOOP takes step and limit as :D constants: 1.0 + 1.0 is not above the limit 5.0,
        /// 4.0 + 1.0 with the limit 4.0 is.
        /// </summary>
        [Test]
        public void DLoop_DoubleConstantStepAndLimit_AreTakenAsTheyAre()
        {
            Check("D LOOP r1, 1.0:D, 5.0:D from 1.0",
                new[] { 0xFD, 0x31, 0xD0, 0xCC, 0x40, 0x40, 0, 0, 0, 0, 0, 0, 0xCC, 0x40, 0xD0, 0, 0, 0, 0, 0, 0, 0x40 },
                One, Two, Target);
            Check("D LOOP r1, 1.0:D, 4.0:D from 4.0",
                new[] { 0xFD, 0x31, 0xD0, 0xCC, 0x40, 0x40, 0, 0, 0, 0, 0, 0, 0xCC, 0x40, 0xC0, 0, 0, 0, 0, 0, 0, 0x40 },
                Four, Five, Start + 22);
        }
    }
}
