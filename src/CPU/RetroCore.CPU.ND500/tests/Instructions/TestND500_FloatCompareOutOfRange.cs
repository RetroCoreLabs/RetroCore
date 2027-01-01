//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// The status after a floating compare, against the table of Norsk Data's own test program (N500-VERIFY, module FLOAT-COMP).
    /// </summary>
    /// <remarks>
    /// The program asks which machine it runs on and has one table of expected status for the ND-500/I (DSEG 29C4 for F, 2B5C for D)
    /// and another for the ND-500/II and the ND-5000 (29F8, 2B90). The operands are at DSEG 295C and 2990 for F, 2A9C and 2AFC for D.
    /// The two tables differ in two rows: a difference that is too small and one that is too large. ND-05.009.4, 10.9, gives
    /// floating overflow and floating underflow as trap conditions of COMP.
    /// </remarks>
    [TestFixture]
    public class TestND500_FloatCompareOutOfRange
    {
        private const uint CodeAddress = 0x1000;

        /// <summary>
        /// F2 COMP A3 with the 11 rows of the table.
        /// </summary>
        /// <param name="a">
        /// The number in the register.
        /// </param>
        /// <param name="b">
        /// The number it is compared with.
        /// </param>
        /// <param name="nd500">
        /// The status the ND-500/I leaves.
        /// </param>
        /// <param name="nd5000">
        /// The status the ND-500/II and the ND-5000 leave.
        /// </param>
        [TestCase(0x00000000u, 0x00000000u, 0x0020u, 0x0020u)]
        [TestCase(0x40000000u, 0x40000000u, 0x0020u, 0x0020u)]
        [TestCase(0x40000000u, 0xC0000000u, 0x0000u, 0x0000u)]
        [TestCase(0xC0000000u, 0x40000000u, 0x0080u, 0x0080u)]
        [TestCase(0x41200000u, 0x40E00000u, 0x0000u, 0x0000u)]
        [TestCase(0xC1200000u, 0x40E00000u, 0x0080u, 0x0080u)]
        [TestCase(0x40BC0000u, 0x40BC0000u, 0x0020u, 0x0020u)]
        [TestCase(0xC0BC0000u, 0x40BC0000u, 0x0080u, 0x0080u)]
        [TestCase(0x004A1B60u, 0x004A1B90u, 0x2080u, 0x0080u)]
        [TestCase(0x7FEE8AFFu, 0x7FEE8AFFu, 0x0020u, 0x0020u)]
        [TestCase(0x7FEE8AFFu, 0xFFEE8AFFu, 0x4000u, 0x0000u)]
        public void Float_StatusOfTheTable(uint a, uint b, uint nd500, uint nd5000)
        {
            Assert.That(Compare(Nd500Generation.ND500, 0x39, a, 0, b, 0), Is.EqualTo(nd500), "ND-500");
            Assert.That(Compare(Nd500Generation.ND5000, 0x39, a, 0, b, 0), Is.EqualTo(nd5000), "ND-5000");
        }

        /// <summary>
        /// D2 COMP A3 with the two rows of the double table where the machines differ.
        /// </summary>
        /// <param name="a">
        /// The number in the register.
        /// </param>
        /// <param name="b">
        /// The number it is compared with.
        /// </param>
        /// <param name="nd500">
        /// The status the ND-500/I leaves.
        /// </param>
        /// <param name="nd5000">
        /// The status the ND-500/II and the ND-5000 leave.
        /// </param>
        [TestCase(0x004A1B603B064372ul, 0x004A1B90CC1AF9FAul, 0x2080u, 0x0080u)]
        [TestCase(0x7FEE8AFF4357FD6Dul, 0xFFEE8AFF4357FD6Dul, 0x4000u, 0x0000u)]
        [TestCase(0x7FEE8AFF4357FD6Dul, 0x7FEE8AFF4357FD6Dul, 0x0020u, 0x0020u)]
        public void Double_StatusOfTheTable(ulong a, ulong b, uint nd500, uint nd5000)
        {
            Assert.That(
                Compare(Nd500Generation.ND500, 0x3D, (uint)(a >> 32), (uint)a, (uint)(b >> 32), (uint)b),
                Is.EqualTo(nd500),
                "ND-500");
            Assert.That(
                Compare(Nd500Generation.ND5000, 0x3D, (uint)(a >> 32), (uint)a, (uint)(b >> 32), (uint)b),
                Is.EqualTo(nd5000),
                "ND-5000");
        }

        // Runs the compare of register 2 with register 3 and gives the status, under the mask of the test program (00017AE0).
        private static uint Compare(Nd500Generation generation, byte code, uint a, uint aLow, uint b, uint bLow)
        {
            RetroCore.SystemBus.SystemBus memory = TestMemory.Create(1024 * 1024);
            CpuND500 cpu = new CpuND500(new Registers(), memory);
            cpu.Generation = generation;
            memory.WriteMemory(CodeAddress, code);
            memory.WriteMemory(CodeAddress + 1, 0xD2);
            cpu.regs.PC = CodeAddress;
            cpu.regs.A2 = a;
            cpu.regs.E2 = aLow;
            cpu.regs.A3 = b;
            cpu.regs.E3 = bLow;
            cpu.ExecuteOne();
            return cpu.regs.ST.ST1 & 0x00017AE0;
        }
    }
}
