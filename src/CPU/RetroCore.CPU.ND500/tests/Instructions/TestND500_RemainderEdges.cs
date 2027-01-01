//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.ND500;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// The floating remainder with a divisor of zero and with a quotient that is too large (ND-05.009.4, 10.33 and 6.5.1).
    /// </summary>
    /// <remarks>
    /// 6.5.1, DZ: "A division with zero will leave the largest possible value in the destination with the sign of the dividend, unless
    /// the dividend is also zero. Zero divided by zero gives a result of zero." 6.5.1, FO: "The largest possible floating point value
    /// will be stored in the destination". The register gets zero at a divisor of zero, as the microprogram of the ND-500 does it
    /// (002072B); the manual does not say.
    /// </remarks>
    [TestFixture]
    public class TestND500_RemainderEdges
    {
        private const uint CodeAddress = 0x1000;

        /// <summary>
        /// F1 REM A2, A3, A4 with A3 = 0: the quotient in A4 and the remainder in A1.
        /// </summary>
        /// <param name="x">
        /// The dividend.
        /// </param>
        /// <param name="quotient">
        /// What A4 holds afterwards.
        /// </param>
        [TestCase(0x40F00000u, 0x7FFFFFFFu)]
        [TestCase(0xC0F00000u, 0xFFFFFFFFu)]
        [TestCase(0x00000000u, 0x00000000u)]
        [TestCase(0x00000123u, 0x00000000u)]
        public void Float_DivisorZero_StoresTheLargestValue(uint x, uint quotient)
        {
            CpuND500 cpu = Create(0x58);
            cpu.regs.A1 = 0x40800000;
            cpu.regs.A2 = x;
            cpu.regs.A3 = 0;
            cpu.regs.A4 = 0x12345678;
            cpu.ExecuteOne();

            Assert.That(cpu.regs.A4, Is.EqualTo(quotient), "the quotient");
            Assert.That(cpu.regs.A1, Is.EqualTo(0u), "the remainder");
            Assert.That(cpu.regs.ST.DZ, Is.True, "divide by zero");
            Assert.That(cpu.regs.ST.Z, Is.True, "zero");
            Assert.That(cpu.regs.ST.S, Is.False, "sign");
        }

        /// <summary>
        /// D1 REM A2, A3, A4 with the double in A3 and E3 zero.
        /// </summary>
        /// <param name="x">
        /// The upper half of the dividend.
        /// </param>
        /// <param name="upper">
        /// What A4 holds afterwards.
        /// </param>
        /// <param name="lower">
        /// What E4 holds afterwards.
        /// </param>
        [TestCase(0x40F00000u, 0x7FFFFFFFu, 0xFFFFFFFFu)]
        [TestCase(0xC0F00000u, 0xFFFFFFFFu, 0xFFFFFFFFu)]
        [TestCase(0x00000000u, 0x00000000u, 0x00000000u)]
        public void Double_DivisorZero_StoresTheLargestValue(uint x, uint upper, uint lower)
        {
            CpuND500 cpu = Create(0x5C);
            cpu.regs.A1 = 0x40800000;
            cpu.regs.E1 = 0x00000001;
            cpu.regs.A2 = x;
            cpu.regs.A3 = 0;
            cpu.regs.A4 = 0x12345678;
            cpu.regs.E4 = 0x12345678;
            cpu.ExecuteOne();

            Assert.That(cpu.regs.A4, Is.EqualTo(upper), "the quotient, upper half");
            Assert.That(cpu.regs.E4, Is.EqualTo(lower), "the quotient, lower half");
            Assert.That(cpu.regs.A1, Is.EqualTo(0u), "the remainder, upper half");
            Assert.That(cpu.regs.E1, Is.EqualTo(0u), "the remainder, lower half");
            Assert.That(cpu.regs.ST.DZ, Is.True, "divide by zero");
            Assert.That(cpu.regs.ST.Z, Is.True, "zero");
        }

        /// <summary>
        /// The largest number divided by the smallest: the quotient does not fit, so the largest value is stored and FO is set.
        /// </summary>
        [Test]
        public void Float_QuotientTooLarge_StoresTheLargestValueWithOverflow()
        {
            CpuND500 cpu = Create(0x58);
            cpu.regs.A2 = 0x7FFFFFFF;
            cpu.regs.A3 = 0x00400000;
            cpu.regs.A4 = 0x12345678;
            cpu.ExecuteOne();

            Assert.That(cpu.regs.A4, Is.EqualTo(0x7FFFFFFFu), "the quotient");
            Assert.That(cpu.regs.ST.FO, Is.True, "floating overflow");
            Assert.That(cpu.regs.ST.DZ, Is.False, "divide by zero");
        }

        // The instruction at 1000H: FE and the second byte, then the registers A2, A3 and A4 as operands.
        private static CpuND500 Create(byte second)
        {
            RetroCore.SystemBus.SystemBus memory = TestMemory.Create(1024 * 1024);
            CpuND500 cpu = new CpuND500(new Registers(), memory);
            byte[] code = { 0xFE, second, 0xD1, 0xD2, 0xD3 };
            for (int i = 0; i < code.Length; i++)
            {
                memory.WriteMemory(CodeAddress + (uint)i, code[i]);
            }

            cpu.regs.PC = CodeAddress;
            return cpu;
        }
    }
}
