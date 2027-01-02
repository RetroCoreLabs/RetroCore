//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2027 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// The rare cases where the machines do not do what the reference manual ND-05.009.4 says, but what both microprograms and Norsk Data's own test program N500-VERIFY (DESMODUR
    /// version 88.02.01) say.
    /// </summary>
    /// <remarks>
    /// Every row names the module of the test program. The cases of the ND-500 are also in the case file, see InputClassCaseGenerator.TestProgram.cs; here each one runs as both machines.
    /// </remarks>
    [TestFixture]
    public class TestND500_NorskDataTestProgram
    {
        private const uint Data = 0x7AE0;   // the status bits that the test program compares
        private const uint Z = 1u << 5;
        private const uint C = 1u << 6;
        private const uint S = 1u << 7;
        private const uint O = 1u << 9;
        private const uint DZ = 1u << 12;
        private const uint FU = 1u << 13;
        private const uint IOV = 1u << 16;

        /// <summary>
        /// Module SPEC-REG: OTE1:= and OTE2:= that the mask TEMM refuses. The register stays, and Z and S are those of the register. The manual says that the instruction ends as a NOOP
        /// (6.5.3.1), which leaves the data status bits alone (15.10).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="second">
        /// The second byte of the instruction.
        /// </param>
        /// <param name="register">
        /// The register before.
        /// </param>
        /// <param name="status">
        /// Z, C, S and O after the instruction.
        /// </param>
        [TestCase(Nd500Generation.ND500, 0xBB, 0u, Z)]
        [TestCase(Nd500Generation.ND500, 0xBB, 0x80000000u, S)]
        [TestCase(Nd500Generation.ND500, 0xBC, 0u, Z)]
        [TestCase(Nd500Generation.ND500, 0xBC, 4u, 0u)]
        [TestCase(Nd500Generation.ND5000, 0xBB, 0u, Z)]
        [TestCase(Nd500Generation.ND5000, 0xBB, 0x80000000u, S)]
        [TestCase(Nd500Generation.ND5000, 0xBC, 0u, Z)]
        [TestCase(Nd500Generation.ND5000, 0xBC, 4u, 0u)]
        public void RefusedTrapEnableLoad_StatusIsThatOfTheRegister(Nd500Generation generation, int second, uint register, uint status)
        {
            CpuND500 cpu = Create(generation, 0xFD, (byte)second, 0xD1);
            cpu.regs.I2 = 0x40;
            cpu.regs.OTE1 = register;
            cpu.regs.OTE2 = register;
            cpu.regs.ST.ST1 = C | O;
            cpu.ExecuteOne();

            Assert.That((second == 0xBB ? cpu.regs.OTE1 : cpu.regs.OTE2, cpu.regs.ST.ST1 & (Z | C | S | O | IOV)), Is.EqualTo((register, status | IOV)));
        }

        /// <summary>
        /// Module FLOAT-COMP: NEG of a floating 0 sets C. The manual has carry for a whole 0 only (10.12). The upper word alone decides.
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="upper">
        /// The upper word of the register.
        /// </param>
        /// <param name="lower">
        /// The lower word of the register.
        /// </param>
        /// <param name="result">
        /// The upper word after the instruction.
        /// </param>
        /// <param name="status">
        /// The data status bits after the instruction.
        /// </param>
        [TestCase(Nd500Generation.ND500, 0u, 0u, 0u, Z | C)]
        [TestCase(Nd500Generation.ND500, 0u, 0x12345678u, 0u, Z | C)]
        [TestCase(Nd500Generation.ND500, 0x80000000u, 0x12345678u, 0u, Z)]
        [TestCase(Nd500Generation.ND500, 0x40400000u, 0u, 0xC0400000u, S)]
        [TestCase(Nd500Generation.ND5000, 0u, 0u, 0u, Z | C)]
        [TestCase(Nd500Generation.ND5000, 0u, 0x12345678u, 0u, Z | C)]
        [TestCase(Nd500Generation.ND5000, 0x80000000u, 0x12345678u, 0u, Z)]
        [TestCase(Nd500Generation.ND5000, 0x40400000u, 0u, 0xC0400000u, S)]
        public void NegateFloatingZero_SetsCarry(Nd500Generation generation, uint upper, uint lower, uint result, uint status)
        {
            CpuND500 cpu = Create(generation, 0x94);
            cpu.regs.A1 = upper;
            cpu.regs.E1 = lower;
            cpu.ExecuteOne();

            Assert.That((cpu.regs.A1, cpu.regs.E1, cpu.regs.ST.ST1 & Data), Is.EqualTo((result, lower, status)));
        }

        /// <summary>
        /// Module FLOAT-FUNC: IXI with a result that does not fit. The ND-500 stores the largest number, or the lowest one for a negative number to an odd power; the ND-5000 stores the
        /// lowest bits of the result, as the manual says (6.5.1, O).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="second">
        /// The second byte of the instruction.
        /// </param>
        /// <param name="number">
        /// The number.
        /// </param>
        /// <param name="power">
        /// The power.
        /// </param>
        /// <param name="result">
        /// The result.
        /// </param>
        /// <param name="status">
        /// The data status bits after the instruction.
        /// </param>
        [TestCase(Nd500Generation.ND500, 0xC8, 2, 8, 0x7Fu, O)]
        [TestCase(Nd500Generation.ND500, 0xCC, 2, 16, 0x7FFFu, O)]
        [TestCase(Nd500Generation.ND500, 0xD0, 2, 32, 0x7FFFFFFFu, O)]
        [TestCase(Nd500Generation.ND500, 0xC8, -10, 3, 0x80u, O | S)]
        [TestCase(Nd500Generation.ND500, 0xC8, -10, 4, 0x7Fu, O)]
        [TestCase(Nd500Generation.ND500, 0xC8, -2, 7, 0x80u, S)]
        [TestCase(Nd500Generation.ND5000, 0xC8, 2, 8, 0u, O | Z)]
        [TestCase(Nd500Generation.ND5000, 0xCC, 2, 16, 0u, O | Z)]
        [TestCase(Nd500Generation.ND5000, 0xD0, 2, 32, 0u, O | Z)]
        [TestCase(Nd500Generation.ND5000, 0xC8, -2, 7, 0x80u, S)]
        public void PowerThatDoesNotFit_FollowsTheMachine(Nd500Generation generation, int second, int number, int power, uint result, uint status)
        {
            CpuND500 cpu = Create(generation, 0xFC, (byte)second, 0xD1, 0xD2);
            cpu.regs.I2 = (uint)number;
            cpu.regs.I3 = (uint)power;
            cpu.ExecuteOne();

            Assert.That((cpu.regs.I1, cpu.regs.ST.ST1 & Data), Is.EqualTo((result, status)));
        }

        /// <summary>
        /// Modules FLOAT-CONV-F and FLOAT-CONR: D numbers made whole. The ND-500 adds 1 to the last bit before it cuts, and keeps the low bits of a number from 2 to the power 63 on. The
        /// manual has neither (15.2, 15.3), and the ND-5000 does neither.
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="first">
        /// The first byte of the instruction.
        /// </param>
        /// <param name="second">
        /// The second byte.
        /// </param>
        /// <param name="number">
        /// The D number.
        /// </param>
        /// <param name="result">
        /// The result.
        /// </param>
        /// <param name="status">
        /// The data status bits after the instruction.
        /// </param>
        [TestCase(Nd500Generation.ND500, 0xFD, 0x5F, 0x5FDCE0E9A53831E4ul, 0xE500u, O | S)]
        [TestCase(Nd500Generation.ND500, 0xFE, 0x73, 0x5FDCE0E9A53831E4ul, 0xE400u, O | S)]
        [TestCase(Nd500Generation.ND500, 0xFD, 0x60, 0x5FDCE0E9A53831E4ul, 0x3831E500u, O)]
        [TestCase(Nd500Generation.ND500, 0xFE, 0x75, 0x5FDCE0E9A53831E4ul, 0x3831E400u, O)]
        [TestCase(Nd500Generation.ND500, 0xFD, 0x5F, 0x43FFFFFFFFFFFFFFul, 0x8000u, O | S)]
        [TestCase(Nd500Generation.ND500, 0xFD, 0x5F, 0x43FFFFFFFFFFFFFEul, 0x7FFFu, 0u)]
        [TestCase(Nd500Generation.ND5000, 0xFD, 0x5F, 0x5FDCE0E9A53831E4ul, 0u, O | Z)]
        [TestCase(Nd500Generation.ND5000, 0xFE, 0x73, 0x5FDCE0E9A53831E4ul, 0u, O | Z)]
        [TestCase(Nd500Generation.ND5000, 0xFD, 0x60, 0x5FDCE0E9A53831E4ul, 0u, O | Z)]
        [TestCase(Nd500Generation.ND5000, 0xFE, 0x75, 0x5FDCE0E9A53831E4ul, 0u, O | Z)]
        [TestCase(Nd500Generation.ND5000, 0xFD, 0x5F, 0x43FFFFFFFFFFFFFFul, 0x7FFFu, 0u)]
        public void DoubleMadeWhole_FollowsTheMachine(Nd500Generation generation, int first, int second, ulong number, uint result, uint status)
        {
            CpuND500 cpu = Create(generation, (byte)first, (byte)second, 0xD1, 0xD0);
            cpu.regs.A2 = (uint)(number >> 32);
            cpu.regs.E2 = (uint)number;
            cpu.ExecuteOne();

            Assert.That((cpu.regs.I1, cpu.regs.ST.ST1 & Data), Is.EqualTo((result, status)));
        }

        /// <summary>
        /// Module FLOAT-CONR: a number with exponent 0 and other bits set is too small on the ND-500 (status 2000) and zero on the ND-5000 (0020). The manual says "exactly zero, with no
        /// respect to the sign nor the mantissa" (7.2.5). The adder does it, so add, subtract, TEST, COMP and the conversions between F and D do the same.
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="code">
        /// The instruction. A2 is 0 and A3 is the number.
        /// </param>
        /// <param name="number">
        /// The D number.
        /// </param>
        /// <param name="result">
        /// A1 after the instruction.
        /// </param>
        /// <param name="status">
        /// The data status bits after the instruction.
        /// </param>
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFE, 0x84, 0xD2, 0xD0 }, 1ul, 0u, FU)]                                       // D FCONR
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFE, 0x84, 0xD2, 0xD0 }, 0x8000000000000001ul, 0x80000000u, FU | S)]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFD, 0x61, 0xD2, 0xD0 }, 1ul, 0u, FU)]                                       // D FCONV
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFC, 0x6B, 0xD1, 0xD2, 0xD0 }, 1ul, 0u, FU)]                                 // D ADD3
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFC, 0x70, 0xD1, 0xD2, 0xD0 }, 1ul, 0x80000000u, FU | S)]                    // D SUB3
        [TestCase(Nd500Generation.ND500, new byte[] { 0x46, 0xD2 }, 1ul, 0x40400000u, FU)]                                          // D TEST
        [TestCase(Nd500Generation.ND500, new byte[] { 0x3D, 0xD2 }, 1ul, 0x40400000u, FU | S)]                                      // D2 COMP
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFE, 0x84, 0xD2, 0xD0 }, 0ul, 0u, Z)]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFC, 0x7A, 0xD2, 0xD1, 0xD0 }, 0x0000000100000000ul, 0x7FFFFFFFu, DZ)]       // D DIV3 by 0
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFC, 0x7A, 0xD2, 0xD1, 0xD0 }, 1ul, 0u, DZ | Z)]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFE, 0x84, 0xD2, 0xD0 }, 1ul, 0u, Z)]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFD, 0x61, 0xD2, 0xD0 }, 1ul, 0u, Z)]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFC, 0x6B, 0xD1, 0xD2, 0xD0 }, 1ul, 0u, Z)]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFC, 0x70, 0xD1, 0xD2, 0xD0 }, 1ul, 0u, Z)]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0x46, 0xD2 }, 1ul, 0x40400000u, Z)]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0x3D, 0xD2 }, 1ul, 0x40400000u, Z)]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFC, 0x7A, 0xD2, 0xD1, 0xD0 }, 0x0000000100000000ul, 0u, DZ | Z)]
        public void ExponentZeroWithOtherBits_FollowsTheMachine(Nd500Generation generation, byte[] code, ulong number, uint result, uint status)
        {
            CpuND500 cpu = Create(generation, code);
            cpu.regs.A1 = 0x40400000;
            cpu.regs.A3 = (uint)(number >> 32);
            cpu.regs.E3 = (uint)number;
            cpu.ExecuteOne();

            Assert.That((cpu.regs.A1, cpu.regs.ST.ST1 & Data), Is.EqualTo((result, status)));
        }

        private static CpuND500 Create(Nd500Generation generation, params byte[] code)
        {
            RetroCore.SystemBus.SystemBus memory = TestMemory.Create(1024 * 1024);
            CpuND500 cpu = new CpuND500(new Registers(), memory);
            cpu.Generation = generation;
            for (int i = 0; i < code.Length; i++)
            {
                memory.WriteMemory(0x1000 + (uint)i, code[i]);
            }
            cpu.regs.PC = 0x1000;
            return cpu;
        }
    }
}
