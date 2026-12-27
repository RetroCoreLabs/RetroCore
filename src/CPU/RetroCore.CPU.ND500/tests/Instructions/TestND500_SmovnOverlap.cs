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
    /// SMOVN (string move m elements) with overlapping, separate and unequal strings.
    /// </summary>
    /// <remarks>
    /// ND-05.009.4 EN 14.7 String move m elements: "0 -> i; while not end of strings and i &lt; m
    /// do S(I1) -> D(I2); I1 + 1 -> I1, I2 + 1 -> I2; i + 1 -> i enddo ... Overlap is taken care
    /// of." Terminating conditions: m items moved K=0 Z=1, source empty K=0 Z=0, dest full K=1
    /// Z=0, I1 and I2 at the next element. Page 244, OVERLAPPING STRINGS: when the lengths are
    /// known before the start, "the microcode will take care of overlap; if necessary, by
    /// operating on the string elements in the reverse order" - so the result is that of the
    /// element-by-element loop with every source element read before it is overwritten.
    /// The same cases are in nd500x test/test_smovn_overlap.c.
    /// Layout: B = 0x2000, source descriptor at B.100, destination descriptor at B.200 (count,
    /// then address; 7.2.8), the bytes "ABCDEFGH" at 0x4000.
    /// BY SMOVN B.100, B.200, m:S = FD 77 59 72 m (short constant 000H+m, 8.12).
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_SmovnOverlap
    {
        private const uint StZ = 1u << 5;
        private const uint StK = 1u << 8;

        private static void Word(List<int[]> ram, uint addr, uint v)
        {
            ram.Add(new[] { (int)addr, (int)(v >> 24) & 0xFF });
            ram.Add(new[] { (int)addr + 1, (int)(v >> 16) & 0xFF });
            ram.Add(new[] { (int)addr + 2, (int)(v >> 8) & 0xFF });
            ram.Add(new[] { (int)addr + 3, (int)v & 0xFF });
        }

        private static void Check(string name, uint srcCount, uint src, uint dstCount, uint dst,
            uint m, uint i1, uint i2, string expect, uint endI1, uint endI2, uint endSt)
        {
            const string init = "ABCDEFGH";
            var ram = new List<int[]>();
            Word(ram, 0x2064, srcCount);
            Word(ram, 0x2068, src);
            Word(ram, 0x20C8, dstCount);
            Word(ram, 0x20CC, dst);
            for (int i = 0; i < 8; i++)
            {
                ram.Add(new[] { 0x4000 + i, (int)init[i] });
            }

            var final = new int[8][];
            for (int i = 0; i < 8; i++)
            {
                final[i] = new[] { 0x4000 + i, (int)expect[i] };
            }

            ND500Test test = new ND500Test
            {
                Name = name,
                Bytes = new[] { 0xFD, 0x77, 0x59, 0x72, (int)m },
                Initial = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1000, B = 0x2000, I1 = i1, I2 = i2, ST = 0 },
                    Ram = ram.ToArray(),
                },
                Final = new ND500State
                {
                    Regs = new ND500RegisterState { ST = endSt, I1 = endI1, I2 = endI2 },
                    Ram = final,
                },
            };
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, name + ": " + r);
        }

        [Test]
        public void TargetAboveSource_Overlap()
        {
            Check("BY SMOVN 3 bytes one byte up", 4, 0x4000, 4, 0x4001, 3, 0, 0,
                "AABCEFGH", 3, 3, StZ);
        }

        [Test]
        public void SourceAboveTarget_Overlap()
        {
            Check("BY SMOVN 3 bytes one byte down", 4, 0x4001, 4, 0x4000, 3, 0, 0,
                "BCDDEFGH", 3, 3, StZ);
        }

        [Test]
        public void SourceAboveTarget_NoOverlap_MovesFromTheStart()
        {
            // 2 of 4: element k is source[I1+k] -> dest[I2+k], not lined up at the strings' ends.
            Check("BY SMOVN 2 of 4 bytes, source above, no overlap", 4, 0x4004, 4, 0x4000, 2, 0, 0,
                "EFCDEFGH", 2, 2, StZ);
        }

        [Test]
        public void TargetAboveSource_NoOverlap()
        {
            Check("BY SMOVN 2 bytes, no overlap", 2, 0x4000, 2, 0x4004, 2, 0, 0,
                "ABCDABGH", 2, 2, StZ);
        }

        [Test]
        public void SourceShorter_SourceEmpty()
        {
            Check("BY SMOVN m=5, source of 2", 2, 0x4000, 4, 0x4004, 5, 0, 0,
                "ABCDABGH", 2, 2, 0);
        }

        [Test]
        public void DestShorter_DestFull()
        {
            Check("BY SMOVN m=5, destination of 2", 4, 0x4000, 2, 0x4005, 5, 0, 0,
                "ABCDEABH", 2, 2, StK);
        }

        [Test]
        public void SameString_FromI1ToHigherI2_Overlap()
        {
            // One 8-byte string, I1=1, I2=3: "BCD" to places 3..5.
            Check("BY SMOVN 3 bytes inside one string, I1=1 I2=3", 8, 0x4000, 8, 0x4000, 3, 1, 3,
                "ABCBCDGH", 4, 6, StZ);
        }
    }
}
