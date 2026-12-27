//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("CPU")]
    public class TestND500_Simple
    {
        private CpuND500 cpu;
        private SystemBusAdapter systemBus;
        private GenericMachineMemory mem;

        [SetUp]
        public void Setup()
        {
            // Create memory and system bus (following existing test pattern)
            mem = new GenericMachineMemory(64 * 1024); // 64KB
            systemBus = new SystemBusAdapter(mem);

            // Create CPU
            cpu = new CpuND500(new Registers(), systemBus);
        }

        [TearDown]
        public void TearDown()
        {
            cpu = null;
            systemBus = null;
            mem = null;
        }

        // ═══════════════════════════════════════════════════════
        // BASIC TESTS TO VERIFY INFRASTRUCTURE WORKS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_CPUInitialization()
        {
            // Verify CPU initializes correctly
            Assert.That(cpu, Is.Not.Null, "CPU should not be null");
            Assert.That(cpu.regs, Is.Not.Null, "Registers should not be null");
            Assert.That(cpu.regs.PC, Is.EqualTo(0), "PC should initialize to 0");
        }

        [Test]
        public void Test_MemoryAccess()
        {
            // Test basic memory read/write
            systemBus.WriteMemory(0x1000, 0x42);
            byte value = systemBus.ReadMemory(0x1000);
            Assert.That(value, Is.EqualTo(0x42), "Memory write/read should work");
        }

        [Test]
        public void Test_RegisterAccess()
        {
            // Test register read/write
            cpu.regs.I1 = 0x12345678;
            Assert.That(cpu.regs.I1, Is.EqualTo(0x12345678), "Register I1 read/write");

            cpu.regs.PC = 0x2000;
            Assert.That(cpu.regs.PC, Is.EqualTo(0x2000), "PC read/write");
        }

        [Test]
        public void Test_StatusRegister()
        {
            // Test status register
            cpu.regs.ST.Z = true;
            cpu.regs.ST.C = false;

            Assert.That(cpu.regs.ST.Z, Is.True, "Z flag should be set");
            Assert.That(cpu.regs.ST.C, Is.False, "C flag should be clear");
        }

        [Test]
        public void Test_TrapConditionEnum()
        {
            // Verify trap condition enum values are accessible (internal visible)
            ulong ivoValue = (ulong)CpuND500.TrapCondition.IVO;
            Assert.That(ivoValue, Is.EqualTo(1ul << 11), "IVO should be bit 11");

            ulong iicValue = (ulong)CpuND500.TrapCondition.IIC;
            Assert.That(iicValue, Is.EqualTo(1ul << 33), "IIC should be bit 33");
        }

        [Test]
        public void Test_MMUStructures()
        {
            // Verify MMU structures are accessible (internal visible)
            var pste = new CpuND500.PhysicalSegmentTableEntry(0, 0x1234);
            Assert.That(pste.IndexMode, Is.EqualTo(0), "PSTE index mode");
            Assert.That(pste.PhysicalPFN, Is.EqualTo(0x1234), "PSTE PFN");

            var pte = new CpuND500.PageTableEntry(0, 0x5678);
            Assert.That(pte.Protection, Is.EqualTo(0), "PTE protection");
            Assert.That(pte.PhysicalPFN, Is.EqualTo(0x5678), "PTE PFN");
        }
    }
}
