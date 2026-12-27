//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Base test fixture for ND-500 instruction-level tests
    /// Provides common infrastructure for testing instruction execution
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    public abstract class ND500InstructionTestBase
    {
        protected CpuND500 cpu;
        protected SystemBusAdapter systemBus;
        protected GenericMachineMemory mem;
        protected Registers regs;
        protected long clockTicks;

        // Test constants
        protected const uint MEMSIZE = 16 * 1024 * 1024;  // 16MB to match ND-500 hardware specification
        protected const uint TEST_CODE_ADDRESS = 0x1000;  // Standard test code address
        protected const uint TEST_DATA_ADDRESS = 0x2000;  // Standard test data address

        [SetUp]
        public void Setup()
        {
            // Initialize memory and system bus
            mem = new GenericMachineMemory(MEMSIZE);
            systemBus = new SystemBusAdapter(mem);

            // Initialize CPU with registers
            cpu = new CpuND500(new Registers(), systemBus);
            regs = cpu.regs;

            // Reset clock ticks
            clockTicks = 0;
        }

        [TearDown]
        public void TearDown()
        {
            cpu = null;
            systemBus = null;
            mem = null;
            regs = null;
        }

        /// <summary>
        /// Write instruction bytes to memory at specified address
        /// </summary>
        protected void WriteInstruction(uint address, byte[] instructionBytes)
        {
            for (uint i = 0; i < instructionBytes.Length; i++)
            {
                mem.WriteMemory(address + i, instructionBytes[i]);
            }
        }

        /// <summary>
        /// Execute instruction at specified address
        /// Runs CPU clock cycles until instruction completes
        /// </summary>
        protected void ExecuteInstruction(uint address)
        {
            regs.PC = address;
            clockTicks = 0;

            // Execute until instruction completes
            // ND-500 uses ExecuteOneClockCycle which internally calls TickCpu()
            do
            {
                cpu.ExecuteOneClockCycle(false);
                clockTicks++;

                // Safety check: prevent infinite loop
                if (clockTicks > 10000)
                {
                    Assert.Fail($"Instruction execution exceeded 10000 clock cycles at PC=0x{regs.PC:X8}");
                    break;
                }
            }
            while (regs.Cycles > 0);
        }

        /// <summary>
        /// Execute instruction at default test code address (0x1000)
        /// </summary>
        protected void ExecuteInstruction()
        {
            ExecuteInstruction(TEST_CODE_ADDRESS);
        }

        /// <summary>
        /// Assert that status flags have expected values
        /// </summary>
        protected void AssertFlags(bool? Z = null, bool? S = null, bool? C = null, bool? O = null)
        {
            if (Z.HasValue)
                Assert.That(regs.ST.Z, Is.EqualTo(Z.Value), "Z flag (Zero)");

            if (S.HasValue)
                Assert.That(regs.ST.S, Is.EqualTo(S.Value), "S flag (Sign)");

            if (C.HasValue)
                Assert.That(regs.ST.C, Is.EqualTo(C.Value), "C flag (Carry)");

            if (O.HasValue)
                Assert.That(regs.ST.O, Is.EqualTo(O.Value), "O flag (Overflow)");
        }

        /// <summary>
        /// Assert that PC advanced by expected number of bytes
        /// </summary>
        protected void AssertPCAdvanced(uint startPC, uint expectedLength)
        {
            uint expectedPC = startPC + expectedLength;
            Assert.That(regs.PC, Is.EqualTo(expectedPC),
                $"PC should advance from 0x{startPC:X} to 0x{expectedPC:X} (length={expectedLength})");
        }

        /// <summary>
        /// Write 32-bit word to memory (BIG-ENDIAN - ND-500 architecture)
        /// </summary>
        protected void WriteWord(uint address, uint value)
        {
            mem.WriteMemory(address + 0, (byte)((value >> 24) & 0xFF));  // MSB first
            mem.WriteMemory(address + 1, (byte)((value >> 16) & 0xFF));
            mem.WriteMemory(address + 2, (byte)((value >> 8) & 0xFF));
            mem.WriteMemory(address + 3, (byte)(value & 0xFF));          // LSB last
        }

        /// <summary>
        /// Read 32-bit word from memory (BIG-ENDIAN - ND-500 architecture)
        /// </summary>
        protected uint ReadWord(uint address)
        {
            return (uint)((mem.ReadMemory(address + 0) << 24) |  // MSB first
                         (mem.ReadMemory(address + 1) << 16) |
                         (mem.ReadMemory(address + 2) << 8) |
                          mem.ReadMemory(address + 3));           // LSB last
        }

        /// <summary>
        /// Write 16-bit halfword to memory (BIG-ENDIAN - ND-500 architecture)
        /// </summary>
        protected void WriteHalfword(uint address, ushort value)
        {
            mem.WriteMemory(address + 0, (byte)((value >> 8) & 0xFF));  // MSB first
            mem.WriteMemory(address + 1, (byte)(value & 0xFF));          // LSB last
        }

        /// <summary>
        /// Read 16-bit halfword from memory (BIG-ENDIAN - ND-500 architecture)
        /// </summary>
        protected ushort ReadHalfword(uint address)
        {
            return (ushort)((mem.ReadMemory(address + 0) << 8) |  // MSB first
                             mem.ReadMemory(address + 1));         // LSB last
        }
    }
}
