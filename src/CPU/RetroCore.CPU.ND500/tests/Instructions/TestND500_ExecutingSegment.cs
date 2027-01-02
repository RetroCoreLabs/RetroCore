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
    /// CES=: (FE56) and CAS=: (FE57): the number of the segment the program runs in, stored as a word.
    /// </summary>
    /// <remarks>
    /// The microprogram of the ND-500 (10611): 000511B and 000512B take P, 012560B shifts it 27 places to the right (short
    /// argument 177745B), 012561B stores the word and saves Z and S. The ND-5000 does the same (MICRO-5800-A30, 001146B, 001150B
    /// and 011257B to 011262B), and Norsk Data's test program N500-VERIFY uses FE56 on it.
    /// </remarks>
    [TestFixture]
    public class TestND500_ExecutingSegment
    {
        /// <summary>
        /// Both codes store bits 27 to 31 of P in the register operand, with Z when that is 0, and go on after the instruction.
        /// </summary>
        /// <remarks>
        /// The processor runs without page tables here, so an address is its own place in memory: segment 1 is the highest the
        /// memory of the test reaches.
        /// </remarks>
        /// <param name="generation">
        /// Which machine the processor is set to.
        /// </param>
        /// <param name="second">
        /// The second byte of the instruction code.
        /// </param>
        /// <param name="address">
        /// Where the instruction is.
        /// </param>
        /// <param name="segment">
        /// The number stored.
        /// </param>
        [TestCase(Nd500Generation.ND500, 0x56, 0x00001000u, 0u)]
        [TestCase(Nd500Generation.ND500, 0x57, 0x00001000u, 0u)]
        [TestCase(Nd500Generation.ND500, 0x56, 0x08001000u, 1u)]
        [TestCase(Nd500Generation.ND500, 0x57, 0x08001000u, 1u)]
        [TestCase(Nd500Generation.ND5000, 0x56, 0x00001000u, 0u)]
        [TestCase(Nd500Generation.ND5000, 0x57, 0x00001000u, 0u)]
        [TestCase(Nd500Generation.ND5000, 0x56, 0x08001000u, 1u)]
        [TestCase(Nd500Generation.ND5000, 0x57, 0x08001000u, 1u)]
        public void StoresTheSegmentNumber(Nd500Generation generation, int second, uint address, uint segment)
        {
            CpuND500 cpu = Create(generation, (byte)second, address);
            cpu.regs.I2 = 0x12345678;
            cpu.ExecuteOne();

            Assert.That(cpu.regs.I2, Is.EqualTo(segment), "the number stored");
            Assert.That(cpu.regs.ST.Z, Is.EqualTo(segment == 0), "zero");
            Assert.That(cpu.regs.ST.S, Is.False, "sign");
            Assert.That(cpu.regs.PC, Is.EqualTo(address + 3), "P after the instruction");
        }

        // A processor of the given kind with FE xx D1 (the operand is register 2) at the address.
        private static CpuND500 Create(Nd500Generation generation, byte second, uint address)
        {
            RetroCore.SystemBus.SystemBus memory = TestMemory.Create(address + 0x1000);
            CpuND500 cpu = new CpuND500(new Registers(), memory);
            cpu.Generation = generation;
            memory.WriteMemory(address, 0xFE);
            memory.WriteMemory(address + 1, second);
            memory.WriteMemory(address + 2, 0xD1);
            cpu.regs.PC = address;
            return cpu;
        }
    }
}
