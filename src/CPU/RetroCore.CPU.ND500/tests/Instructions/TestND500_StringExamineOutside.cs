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
    /// ND-05.009.4 14.1 ADDRESSING OUTSIDE STRINGS for the string instructions that examine but do
    /// not move: SCOMP (14.10), SCOTR (14.11), SSKIP (14.14), SLOCA (14.15), SSCAN (14.16),
    /// SSPAN (14.17), SMATCH (14.18) and SCHPAR (14.20).
    /// </summary>
    /// <remarks>
    /// 14.1: "If any string operand is addressed outside its legal range, no string elements will
    /// be examined, moved, or compared. The I1 and I2 registers are then unmodified, and a
    /// descriptor-range trap condition occurs." "Addressing a string of length zero will always be
    /// outside the string." The status each instruction leaves is taken from its own terminating
    /// conditions:
    /// <list type="bullet">
    /// <item><description>14.10/14.11: both outside K=0 Z=1 S=0; source-1 outside compares as
    /// "source-1 shorter" (source-2 longer, K=0 Z=0 S=1); source-2 outside compares as "source-1
    /// longer" (K=0 Z=0 S=0).</description></item>
    /// <item><description>14.14 SSKIP outside source K=0 Z=1 S=0; 14.15 SLOCA K=0 Z=1, but the
    /// microprograms leave Z=0 (ND-500 word 004516B, ND-5000 words 010133B and 010153B);
    /// 14.16 SSCAN K=0 Z=1; 14.17 SSPAN K=0 Z=0; 14.20 SCHPAR K=0 Z=0.</description></item>
    /// <item><description>14.18 SMATCH: outside substring (or both) K=0 Z=1; outside string with
    /// the substring inside K=0 Z=0.</description></item>
    /// </list>
    /// DR is ST bit 25; with OTE clear the trap is not taken, so the bit stays set in ST.
    /// The same cases are in nd500x test/test_string_examine_outside.c.
    /// Layout: B = 0x2000, operand-1 descriptor at B.100 (count, then address 0x4000), operand-2
    /// descriptor at B.200 (count 4, address 0x5000), identity translation table at B.208
    /// (256 bytes from 0x20D0, clear of both descriptors). Bytes 1..4 at 0x4000 and at 0x5000.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_StringExamineOutside
    {
        private const uint ZBit = 1u << 5;
        private const uint SBit = 1u << 7;
        private const uint DrBit = 1u << 25;

        private static void Word(List<int[]> ram, uint addr, uint v)
        {
            ram.Add(new[] { (int)addr, (int)(v >> 24) & 0xFF });
            ram.Add(new[] { (int)addr + 1, (int)(v >> 16) & 0xFF });
            ram.Add(new[] { (int)addr + 2, (int)(v >> 8) & 0xFF });
            ram.Add(new[] { (int)addr + 3, (int)v & 0xFF });
        }

        private static int[][] InitialRam(uint firstCount)
        {
            var ram = new List<int[]>();
            Word(ram, 0x2064, firstCount);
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
                ram.Add(new[] { 0x5000 + i, i + 1 });
            }

            return ram.ToArray();
        }

        // name, bytes, first descriptor count, I1, I2, expected ST
        // BY SCOMP B.100, B.200 (0FDACH); BY SCOTR B.100, B.200, B.208 (0FDADH);
        // BY SSKIP B.100, 0 (0FDAEH); BY SLOCA B.100, 0 (0FDB0H);
        // BY SSCAN B.100, 1, B.208 (0FDB1H); BY SSPAN B.100, 1, B.208 (0FDB2H);
        // BY SMATCH B.100, B.200 (0FDB3H); BY SCHPAR B.100, 0 (0FDB5H)
        private static readonly object[] Cases =
        {
            new object[] { "SCOMP both outside", new[] { 0xFD, 0xAC, 0x59, 0x72 }, 4u, 4u, 4u, ZBit | DrBit },
            new object[] { "SCOMP source-1 outside", new[] { 0xFD, 0xAC, 0x59, 0x72 }, 4u, 4u, 0u, SBit | DrBit },
            new object[] { "SCOMP source-2 outside", new[] { 0xFD, 0xAC, 0x59, 0x72 }, 4u, 0u, 4u, DrBit },
            new object[] { "SCOMP zero-length source-1", new[] { 0xFD, 0xAC, 0x59, 0x72 }, 0u, 0u, 0u, SBit | DrBit },
            new object[] { "SCOTR both outside", new[] { 0xFD, 0xAD, 0x59, 0x72, 0x74 }, 4u, 4u, 4u, ZBit | DrBit },
            new object[] { "SCOTR source-1 outside", new[] { 0xFD, 0xAD, 0x59, 0x72, 0x74 }, 4u, 4u, 0u, SBit | DrBit },
            new object[] { "SCOTR source-2 outside", new[] { 0xFD, 0xAD, 0x59, 0x72, 0x74 }, 4u, 0u, 4u, DrBit },
            new object[] { "SSKIP outside source", new[] { 0xFD, 0xAE, 0x59, 0x00 }, 4u, 4u, 0u, ZBit | DrBit },
            new object[] { "SSKIP zero-length source", new[] { 0xFD, 0xAE, 0x59, 0x00 }, 0u, 0u, 0u, ZBit | DrBit },
            new object[] { "SLOCA outside source", new[] { 0xFD, 0xB0, 0x59, 0x00 }, 4u, 4u, 0u, DrBit },
            new object[] { "SSCAN outside source", new[] { 0xFD, 0xB1, 0x59, 0x01, 0x74 }, 4u, 4u, 0u, ZBit | DrBit },
            new object[] { "SSPAN outside source", new[] { 0xFD, 0xB2, 0x59, 0x01, 0x74 }, 4u, 4u, 0u, DrBit },
            new object[] { "SMATCH outside substring", new[] { 0xFD, 0xB3, 0x59, 0x72 }, 4u, 4u, 0u, ZBit | DrBit },
            new object[] { "SMATCH outside string", new[] { 0xFD, 0xB3, 0x59, 0x72 }, 4u, 0u, 4u, DrBit },
            new object[] { "SCHPAR outside string", new[] { 0xFD, 0xB5, 0x59, 0x00 }, 4u, 4u, 0u, DrBit },
        };

        [TestCaseSource(nameof(Cases))]
        public void Outside_NothingExamined_Dr(string name, int[] bytes, uint firstCount, uint i1, uint i2, uint st)
        {
            ND500Test test = new ND500Test
            {
                Name = name,
                Bytes = bytes,
                Initial = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1000, B = 0x2000, I1 = i1, I2 = i2 },
                    Ram = InitialRam(firstCount),
                },
                Final = new ND500State
                {
                    Regs = new ND500RegisterState { ST = st, I1 = i1, I2 = i2 },
                },
            };
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, name + ": " + r);
        }

        /// <summary>
        /// ND-05.009.4 14.20: "parity error found: K=0 Z=1 I1 :- element with wrong parity". BY
        /// SCHPAR B.100, 1 (mode 1, bit 7 must be set) from I1 = 1: byte 2 at index 1 has bit 7
        /// clear, so the check stops there with I1 = 1 and Z = 1, and does not run on to the end.
        /// </summary>
        [Test]
        public void Schpar_StopsAtFirstWrongByte()
        {
            ND500Test test = new ND500Test
            {
                Name = "SCHPAR stops at the first wrong byte",
                Bytes = new[] { 0xFD, 0xB5, 0x59, 0x01 },
                Initial = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1000, B = 0x2000, I1 = 1 },
                    Ram = InitialRam(4),
                },
                Final = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1004, ST = ZBit, I1 = 1 },
                },
            };
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, test.Name + ": " + r);
        }

        /// <summary>
        /// String match without a match, where the last bytes of the string are the start of the substring: DE in ABCD. The ND-5000 leaves I2 after the string, as 14.18 says (words 010252B to 010255B). The ND-500 leaves it at the D (words 004611B to 004615B).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="i2">
        /// I2 afterwards.
        /// </param>
        [TestCase(Servicer.Nd500Generation.ND500, 3u)]
        [TestCase(Servicer.Nd500Generation.ND5000, 4u)]
        public void Smatch_BegunAtTheEndOfTheString_FollowsTheMachine(Servicer.Nd500Generation generation, uint i2)
        {
            ND500Test test = new ND500Test
            {
                Name = "SMATCH DE in ABCD, " + generation,
                Bytes = new[] { 0xFD, 0xB3, 0x59, 0x72 }, // BY SMATCH B.100, B.200
                Initial = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1000, B = 0x2000, ST = ZBit },
                    Ram = new[]
                    {
                        new int[] { 0x2064, 0 }, new int[] { 0x2065, 0 }, new int[] { 0x2066, 0 }, new int[] { 0x2067, 2 },
                        new int[] { 0x2068, 0 }, new int[] { 0x2069, 0 }, new int[] { 0x206A, 0x40 }, new int[] { 0x206B, 0 },
                        new int[] { 0x20C8, 0 }, new int[] { 0x20C9, 0 }, new int[] { 0x20CA, 0 }, new int[] { 0x20CB, 4 },
                        new int[] { 0x20CC, 0 }, new int[] { 0x20CD, 0 }, new int[] { 0x20CE, 0x50 }, new int[] { 0x20CF, 0 },
                        new int[] { 0x4000, 0x44 }, new int[] { 0x4001, 0x45 },
                        new int[] { 0x5000, 0x41 }, new int[] { 0x5001, 0x42 }, new int[] { 0x5002, 0x43 }, new int[] { 0x5003, 0x44 },
                    },
                },
                Final = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1004, ST = 0, I1 = 0, I2 = i2 },
                },
            };
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0, generation);
            Assert.That(r.Passed, Is.True, test.Name + ": " + r);
        }

        // SSKIP's terminating conditions when the scan starts inside the string, ND-05.009.4 14.14
        // (the only manual that gives SSKIP's status; the assembler manual ND-60.113.02 lists only
        // the code 176656B):
        //   byte > <test>: K=0 Z=0 S=0, I1 = differing element
        //   byte < <test>: K=0 Z=0 S=1, I1 = differing element
        //   source empty:  K=0 Z=1 S=0, I1 = next element
        // Source bytes 1, 2, 3, 4. name, test byte, count, initial ST (a bit the ending must clear
        // starts set), expected I1, expected ST. Same cases as nd500x test_string_examine_outside
        // (nd-lang BUGS.md P17).
        private static readonly object[] SskipEndings =
        {
            new object[] { "SSKIP byte > test", 1, 4u, ZBit | SBit, 1u, 0u },
            new object[] { "SSKIP byte < test", 3, 4u, ZBit, 0u, SBit },
            new object[] { "SSKIP source empty", 1, 1u, SBit, 1u, ZBit },
        };

        [TestCaseSource(nameof(SskipEndings))]
        public void Sskip_Endings_AsManual(string name, int testByte, uint count, uint stIn, uint i1Out, uint st)
        {
            ND500Test test = new ND500Test
            {
                Name = name,
                Bytes = new[] { 0xFD, 0xAE, 0x59, testByte }, // BY SSKIP B.100, test
                Initial = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1000, B = 0x2000, I1 = 0, ST = stIn },
                    Ram = InitialRam(count),
                },
                Final = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1004, ST = st, I1 = i1Out },
                },
            };
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, name + ": " + r);
        }

        /// <summary>
        /// ND-05.009.4 14.20: a &lt;mode&gt; above 3 is an illegal operand value trap condition
        /// (IOV, ST bit 16). Only the trap is checked: the manual says nothing about K, Z or I1
        /// after it, so the case has no final state.
        /// </summary>
        [Test]
        public void Schpar_ModeAbove3_IsIllegalOperandValue()
        {
            ND500Test test = new ND500Test
            {
                Name = "SCHPAR mode 4 traps IOV",
                Bytes = new[] { 0xFD, 0xB5, 0x59, 0x04 },
                Initial = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1000, B = 0x2000, I1 = 1 },
                    Ram = InitialRam(4),
                },
                ExpectedTrap = "IllegalOperandValue",
                ExpectedTrapBits = 1UL << 16,
            };
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, test.Name + ": " + r);
        }
    }
}
