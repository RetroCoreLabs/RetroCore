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
    /// ND-05.009.4 14.1 ADDRESSING OUTSIDE STRINGS for the string move instructions SMOVE (14.2),
    /// SMVWH (14.3), SMVUN (14.4), SMVTR (14.5) and SMVTU (14.6).
    /// </summary>
    /// <remarks>
    /// 14.1: "If the pointer register points outside the string when the instruction starts
    /// execution, a descriptor range trap condition arises ... Addressing a string of length zero
    /// will always be outside the string." "no string elements will be examined, moved, or
    /// compared. The I1 and I2 registers are then unmodified". Each instruction page lists:
    /// outside source K=0 Z=0, outside dest K=1 Z=0, I1, I2 unmodified, DR trap condition.
    /// DR is ST bit 25; with OTE clear the trap is not taken, so the bit stays set in ST.
    /// The same cases are in nd500x test/test_string_outside.c.
    /// Layout: B = 0x2000, source descriptor at B.100, destination descriptor at B.200
    /// (count, then address), translation table at B.208 (identity, 256 bytes from 0x20D0, clear of
    /// both descriptors - a table at B.40 would run over them and make the counts huge). Source bytes 1..4 at 0x4000,
    /// destination bytes 0 at 0x5000.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_StringMoveOutside
    {
        private const uint KBit = 1u << 8;
        private const uint DrBit = 1u << 25;

        private static void Word(List<int[]> ram, uint addr, uint v)
        {
            ram.Add(new[] { (int)addr, (int)(v >> 24) & 0xFF });
            ram.Add(new[] { (int)addr + 1, (int)(v >> 16) & 0xFF });
            ram.Add(new[] { (int)addr + 2, (int)(v >> 8) & 0xFF });
            ram.Add(new[] { (int)addr + 3, (int)v & 0xFF });
        }

        private static int[][] InitialRam(uint sourceCount)
        {
            var ram = new List<int[]>();
            Word(ram, 0x2064, sourceCount);
            Word(ram, 0x2068, 0x4000);
            Word(ram, 0x20C8, 4);
            Word(ram, 0x20CC, 0x5000);
            for (int i = 0; i < 256; i++)
            {
                ram.Add(new[] { 0x20D0 + i, i });
            }

            for (int i = 0; i < 4; i++)
            {
                ram.Add(new[] { 0x4000 + i, i + 1 });
                ram.Add(new[] { 0x5000 + i, 0 });
            }

            return ram.ToArray();
        }

        private static int[][] DestUntouched()
        {
            return new[] { new[] { 0x5000, 0 }, new[] { 0x5001, 0 }, new[] { 0x5002, 0 }, new[] { 0x5003, 0 } };
        }

        // BY SMOVE B.100, B.200; BY SMVWH ..., 0, 0; BY SMVUN ..., 0, 1; BY SMVTR/SMVTU ..., B.208
        private static readonly object[] Instructions =
        {
            new object[] { "SMOVE", new[] { 0xFD, 0x67, 0x59, 0x72 } },
            new object[] { "SMVWH", new[] { 0xFD, 0x72, 0x59, 0x72, 0x00, 0x00 } },
            new object[] { "SMVUN", new[] { 0xFD, 0x73, 0x59, 0x72, 0x00, 0x01 } },
            new object[] { "SMVTR", new[] { 0xFD, 0x74, 0x59, 0x72, 0x74 } },
            new object[] { "SMVTU", new[] { 0xFD, 0x75, 0x59, 0x72, 0x74 } },
        };

        private static void Check(string name, int[] bytes, uint sourceCount, uint i1, uint i2, uint st)
        {
            ND500Test test = new ND500Test
            {
                Name = name,
                Bytes = bytes,
                Initial = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1000, B = 0x2000, I1 = i1, I2 = i2 },
                    Ram = InitialRam(sourceCount),
                },
                Final = new ND500State
                {
                    Regs = new ND500RegisterState { ST = st, I1 = i1, I2 = i2 },
                    Ram = DestUntouched(),
                },
            };
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, name + ": " + r);
        }

        [TestCaseSource(nameof(Instructions))]
        public void OutsideDest_K1_Dr_NothingMoved(string name, int[] bytes)
        {
            Check(name + " outside dest", bytes, 4, 0, 4, KBit | DrBit);
        }

        [TestCaseSource(nameof(Instructions))]
        public void OutsideSource_K0_Dr_NothingMoved(string name, int[] bytes)
        {
            Check(name + " outside source", bytes, 4, 4, 0, DrBit);
        }

        [TestCaseSource(nameof(Instructions))]
        public void ZeroLengthSource_K0_Dr_NothingMoved(string name, int[] bytes)
        {
            Check(name + " zero-length source", bytes, 0, 0, 0, DrBit);
        }
    }
}
