//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.ND500.Tests.Models;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// SMOVE with overlapping source and destination strings.
    /// </summary>
    /// <remarks>
    /// ND-05.009.4 EN page 244, OVERLAPPING STRINGS: "In cases where the length of the string
    /// operands can be determined prior to start of execution, the microcode will take care of
    /// overlap; if necessary, by operating on the string elements in the reverse order." Page 246,
    /// 14.2 String Move: SMOVE "Overlap is taken care of."
    /// A forward-only copy repeated the first bytes when the destination was above the source:
    /// the real INTERF INTDIS gave " 111" for 123 in a field of 4 (nd-lang BUGS.md P41).
    /// The same cases are in nd500x test/test_smove_overlap.c.
    /// Layout: B = 0x2000, source descriptor at B.100, destination descriptor at B.200 (count,
    /// then address; 7.2.8), the bytes "ABCDEF" at 0x4000. BY SMOVE B.100, B.200 = FD 67 59 72.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_SmoveOverlap
    {
        private static void Word(List<int[]> ram, uint addr, uint v)
        {
            ram.Add(new[] { (int)addr, (int)(v >> 24) & 0xFF });
            ram.Add(new[] { (int)addr + 1, (int)(v >> 16) & 0xFF });
            ram.Add(new[] { (int)addr + 2, (int)(v >> 8) & 0xFF });
            ram.Add(new[] { (int)addr + 3, (int)v & 0xFF });
        }

        private static void Check(string name, uint count, uint source, uint dest, string expect)
        {
            const string init = "ABCDEF";
            var ram = new List<int[]>();
            Word(ram, 0x2064, count);
            Word(ram, 0x2068, source);
            Word(ram, 0x20C8, count);
            Word(ram, 0x20CC, dest);
            for (int i = 0; i < 6; i++)
            {
                ram.Add(new[] { 0x4000 + i, (int)init[i] });
            }

            var final = new int[6][];
            for (int i = 0; i < 6; i++)
            {
                final[i] = new[] { 0x4000 + i, (int)expect[i] };
            }

            ND500Test test = new ND500Test
            {
                Name = name,
                Bytes = new[] { 0xFD, 0x67, 0x59, 0x72 },
                Initial = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1000, B = 0x2000, I1 = 0, I2 = 0 },
                    Ram = ram.ToArray(),
                },
                Final = new ND500State
                {
                    // source empty: K=0 Z=0, I1 and I2 at the next element
                    Regs = new ND500RegisterState { ST = 0, I1 = count, I2 = count },
                    Ram = final,
                },
            };
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, name + ": " + r);
        }

        [Test]
        public void DestOneByteUp_MovedInReverseOrder()
        {
            Check("BY SMOVE 3 bytes one byte up", 3, 0x4000, 0x4001, "AABCEF");
        }

        [Test]
        public void DestOneByteDown_MovedForward()
        {
            Check("BY SMOVE 3 bytes one byte down", 3, 0x4001, 0x4000, "BCDDEF");
        }

        [Test]
        public void NoOverlap()
        {
            Check("BY SMOVE 2 bytes, no overlap", 2, 0x4000, 0x4004, "ABCDAB");
        }
    }
}
