//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.IBM3705.Tests
{
    /// <summary>Instruction times and codes against figure 4-1 (GC30-3004-6 page 4-2).</summary>
    [TestFixture]
    public sealed class Ibm3705CycleTests
    {
        /// <summary>The cases of one model: name, code, cycles.</summary>
        private static IEnumerable<TestCaseData> Cases()
        {
            // Name, code, cycles on the 3704, on the 3705 (L and ST 3 with Extended Addressing).
            (string Name, int Op, int C3704, int C3705, int Extended)[] table =
            {
                ("B", 0xA800, 2, 1, 1), ("BCL", 0x9800, 2, 1, 1), ("BZL", 0x8800, 2, 1, 1), ("BCT", 0xBB80, 3, 1, 1), ("BB", 0xCB00, 3, 1, 1),
                ("LRI", 0x8300, 3, 1, 1), ("ARI", 0x9300, 3, 1, 1), ("SRI", 0xA300, 3, 1, 1), ("CRI", 0xB300, 3, 1, 1),
                ("XRI", 0xC300, 3, 1, 1), ("ORI", 0xD300, 3, 1, 1), ("NRI", 0xE300, 3, 1, 1), ("TRM", 0xF300, 3, 1, 1),
                ("LCR", 0x5308, 3, 1, 1), ("ACR", 0x5318, 3, 1, 1), ("SCR", 0x5328, 3, 1, 1), ("CCR", 0x5338, 3, 1, 1),
                ("XCR", 0x5348, 3, 1, 1), ("OCR", 0x5358, 3, 1, 1), ("NCR", 0x5368, 3, 1, 1), ("LCOR", 0x5378, 3, 1, 1),
                ("LHR", 0x5380, 3, 1, 1), ("AHR", 0x5390, 3, 1, 1), ("SHR", 0x53A0, 3, 1, 1), ("CHR", 0x53B0, 3, 1, 1),
                ("XHR", 0x53C0, 3, 1, 1), ("OHR", 0x53D0, 3, 1, 1), ("NHR", 0x53E0, 3, 1, 1), ("LHOR", 0x53F0, 3, 1, 1),
                ("LR", 0x5388, 3, 1, 1), ("AR", 0x5398, 3, 1, 1), ("SR", 0x53A8, 3, 1, 1), ("CR", 0x53B8, 3, 1, 1),
                ("XR", 0x53C8, 3, 1, 1), ("OR", 0x53D8, 3, 1, 1), ("NR", 0x53E8, 3, 1, 1), ("LOR", 0x53F8, 3, 1, 1),
                ("BALR", 0x5340, 4, 2, 2), ("ICT", 0x6310, 5, 2, 2), ("STCT", 0x6330, 5, 2, 2), ("IC", 0x0B00, 4, 2, 2), ("STC", 0x0B80, 4, 2, 2),
                ("LH", 0x0301, 4, 2, 2), ("STH", 0x0381, 4, 2, 2), ("L", 0x0302, 5, 2, 3), ("ST", 0x0382, 5, 2, 3),
                ("IN", 0x730C, 2, 1, 1), ("OUT", 0x7364, 2, 1, 1), ("BAL", 0xB800, 3, 2, 2), ("LA", 0xBC20, 3, 2, 2), ("EXIT", 0xB840, 2, 1, 1),
            };
            for (int i = 0; i < table.Length; i++)
            {
                (string name, int op, int c3704, int c3705, int extended) = table[i];
                yield return new TestCaseData(name, op, Ibm3705Model.Ibm3704, 64, c3704);
                yield return new TestCaseData(name, op, Ibm3705Model.Ibm3705I, 48, c3705);
                yield return new TestCaseData(name, op, Ibm3705Model.Ibm3705I, 240, extended);
                yield return new TestCaseData(name, op, Ibm3705Model.Ibm3705IIModelsEToH, 256, extended);
                yield return new TestCaseData(name, op, Ibm3705Model.Ibm3705IIModelsJToL, 512, extended);
            }
        }

        /// <summary>Run it at level 4 and count.</summary>
        [TestCaseSource(nameof(Cases))]
        public void Cycles(string name, int op, Ibm3705Model model, int storageK, int cycles)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(model, (uint)storageK * 1024, 4);
            f.Set(6, 0x2000);
            Assert.That(f.Cpu.Instructionset.Lookup((uint)op).OpCodeName, Is.EqualTo(name));
            Assert.That(f.Run(op, 0x1000), Is.EqualTo(cycles));
            Assert.That(f.Cpu.TotalCycles, Is.EqualTo(cycles));
            Assert.That(f.State.Requests7E, Is.Zero);
        }

        /// <summary>51 instructions; every other halfword is invalid.</summary>
        [Test]
        public void There_are_51_instructions()
        {
            Ibm3705Instructionset set = Ibm3705TestFixture.Create().Cpu.Instructionset;
            Assert.That(set.InstructionCount, Is.EqualTo(51));
            Assert.That(set.DumpOpCodes(), Has.Count.EqualTo(51));
        }

        /// <summary>Codes next to valid ones that are none.</summary>
        [TestCase(0x0000)]
        [TestCase(0x0320)]
        [TestCase(0x0350)]
        [TestCase(0x0360)]
        [TestCase(0x0370)]
        [TestCase(0xB810)]
        [TestCase(0xB830)]
        [TestCase(0xB841)]
        [TestCase(0xB940)]
        [TestCase(0xB850)]
        public void Invalid_codes(int op)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            Assert.That(f.Cpu.Instructionset.Lookup((uint)op), Is.SameAs(f.Cpu.Instructionset.Invalid));
        }
    }
}
