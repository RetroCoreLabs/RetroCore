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
    /// ND-05.009.4 14.1 ADDRESSING OUTSIDE STRINGS for the string instructions that go on after it:
    /// SCOPA (14.12) and SCOPT (14.13), where a string addressed outside its length counts as pad
    /// bytes only, and SSPAR (14.19), which has nothing to set parity in.
    /// </summary>
    /// <remarks>
    /// 14.1: "Addressing a string of length zero will always be outside the string." 14.12 and
    /// 14.13: "An operand addressed outside the string is treated as consisting of pad bytes only.
    /// Two operands both addressed outside the strings will compare as exact match. The pointer
    /// registers are unmodified. In either case a descriptor-range trap condition arises."
    /// The manual does not say whether the pointer of the OTHER string moves. The control store
    /// CONT-STORE-10611 does: only the pointer of the string that is outside stays. It sets DR in
    /// words 004364B, 004367B and 005236B (SCOPA), 004430B, 004433B and 005236B (SCOPT) and
    /// 005236B (SSPAR). SSPAR leaves at 004624B when the string is empty, before word 004634B
    /// tests the mode, so an illegal mode is not reported for an empty string.
    /// DR is ST bit 25; with the trap not enabled the bit stays set in ST.
    /// Layout: B = 0x2000, descriptors (length, address) at B.100 and B.200, the pad byte or the
    /// mode as a constant in the instruction, an identity translation table at B.208.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_StringPadOutside
    {
        private const uint ZBit = 1u << 5;
        private const uint SBit = 1u << 7;
        private const uint KBit = 1u << 8;
        private const uint IovBit = 1u << 16;
        private const uint DrBit = 1u << 25;

        // Z, C, S and O (bits 5, 6, 7 and 9)
        private const uint DataStatusBits = (1u << 5) | (1u << 6) | (1u << 7) | (1u << 9);

        private const int Blank = 0x20;

        private static void Word(List<int[]> ram, uint addr, uint v)
        {
            ram.Add(new[] { (int)addr, (int)(v >> 24) & 0xFF });
            ram.Add(new[] { (int)addr + 1, (int)(v >> 16) & 0xFF });
            ram.Add(new[] { (int)addr + 2, (int)(v >> 8) & 0xFF });
            ram.Add(new[] { (int)addr + 3, (int)v & 0xFF });
        }

        private static int[][] InitialRam(string first, string second)
        {
            var ram = new List<int[]>();
            Word(ram, 0x2064, (uint)first.Length);
            Word(ram, 0x2068, 0x4000);
            Word(ram, 0x20C8, (uint)second.Length);
            Word(ram, 0x20CC, 0x5000);
            for (int i = 0; i < 256; i++)
            {
                ram.Add(new[] { 0x20D0 + i, i });
            }

            for (int i = 0; i < first.Length; i++)
            {
                ram.Add(new[] { 0x4000 + i, first[i] });
            }

            for (int i = 0; i < second.Length; i++)
            {
                ram.Add(new[] { 0x5000 + i, second[i] });
            }

            return ram.ToArray();
        }

        // 0CDH = a one-byte constant follows; a short constant only goes to 37B.
        // BY SCOPA B.100, B.200, 40B (0FDBEH); BY SCOPT B.100, B.200, B.208, 40B (0FDBFH);
        // BY SSPAR B.100, mode (0FDB4H)
        private static readonly int[] Scopa = { 0xFD, 0xBE, 0x59, 0x72, 0xCD, Blank };
        private static readonly int[] Scopt = { 0xFD, 0xBF, 0x59, 0x72, 0x74, 0xCD, Blank };

        // name, bytes, string 1, string 2, I1, I2, expected I1, I2, ST
        private static readonly object[] Cases =
        {
            new object[] { "SCOPA empty / blanks", Scopa, "", "   ", 0u, 0u, 0u, 3u, ZBit | DrBit },
            new object[] { "SCOPA I1 outside / C", Scopa, "AB", "  C", 5u, 0u, 5u, 2u, KBit | SBit | DrBit },
            new object[] { "SCOPA C / empty", Scopa, "  C", "", 0u, 0u, 2u, 0u, KBit | DrBit },
            new object[] { "SCOPA both empty", Scopa, "", "", 0u, 0u, 0u, 0u, ZBit | DrBit },
            new object[] { "SCOPA inside, padded", Scopa, "AB", "AB  ", 0u, 0u, 2u, 4u, ZBit },
            new object[] { "SCOPT empty / blanks", Scopt, "", "   ", 0u, 0u, 0u, 3u, ZBit | DrBit },
            new object[] { "SCOPT I1 outside / C", Scopt, "AB", "  C", 5u, 0u, 5u, 2u, KBit | SBit | DrBit },
            new object[] { "SSPAR empty, even parity", new[] { 0xFD, 0xB4, 0x59, 0x02 }, "", "", 0u, 0u, 0u, 0u, KBit | DrBit },
            new object[] { "SSPAR empty, illegal mode", new[] { 0xFD, 0xB4, 0x59, 0x07 }, "", "", 0u, 0u, 0u, 0u, KBit | DrBit },
            new object[] { "SSPAR I1 outside", new[] { 0xFD, 0xB4, 0x59, 0x02 }, "AB", "", 2u, 0u, 2u, 0u, KBit | DrBit },
            new object[] { "SSPAR inside, illegal mode", new[] { 0xFD, 0xB4, 0x59, 0x07 }, "AB", "", 0u, 0u, 0u, 0u, KBit | IovBit },
        };

        [TestCaseSource(nameof(Cases))]
        public void Outside_ComparedAsPad_Dr(string name, int[] bytes, string first, string second,
            uint i1, uint i2, uint i1Out, uint i2Out, uint st)
        {
            ND500Test test = new ND500Test
            {
                Name = name,
                Bytes = bytes,
                Initial = new ND500State
                {
                    // All data status bits start set, so a bit the ending must clear shows.
                    Regs = new ND500RegisterState { PC = 0x1000, B = 0x2000, I1 = i1, I2 = i2, ST = DataStatusBits },
                    Ram = InitialRam(first, second),
                },
                Final = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1000 + (uint)bytes.Length, ST = st, I1 = i1Out, I2 = i2Out },
                },
            };
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, name + ": " + r);
        }

        // The same, with the descriptor range trap enabled and a handler for it.
        private static readonly object[] EnabledCases =
        {
            new object[] { "SCOPA empty / blanks", Scopa, 0u, 0u },
            new object[] { "SCOPT empty / blanks", Scopt, 0u, 0u },
            new object[] { "SSPAR empty", new[] { 0xFD, 0xB4, 0x59, 0x02 }, 0u, 0u },
        };

        /// <summary>
        /// With the descriptor range trap enabled the control store leaves for the trap entry from
        /// the word that finds the string empty, so nothing is compared and both pointers stay.
        /// </summary>
        [TestCaseSource(nameof(EnabledCases))]
        public void Outside_TrapEnabled_NothingCompared(string name, int[] bytes, uint i1, uint i2)
        {
            const uint handlers = 0x3000;
            const uint handler = 0x6000;
            const uint drTrapNumber = 25;
            var ram = new List<int[]>(InitialRam("", "   "));
            Word(ram, handlers + (4 * drTrapNumber), handler);
            ram.Add(new[] { (int)handler, 0xBC }); // ENTT, which every trap handler starts with

            ND500Test test = new ND500Test
            {
                Name = name,
                Bytes = bytes,
                Initial = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1000, B = 0x2000, I1 = i1, I2 = i2, THA = handlers, OTE1 = DrBit },
                    Ram = ram.ToArray(),
                },
                Final = new ND500State
                {
                    Regs = new ND500RegisterState { PC = handler, I1 = i1, I2 = i2 },
                },
            };
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, name + ": " + r);
        }
    }
}
