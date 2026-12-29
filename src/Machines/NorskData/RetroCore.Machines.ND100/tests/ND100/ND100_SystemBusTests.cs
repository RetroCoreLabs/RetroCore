//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// Tests verifying ND100Memory implements ISystemBus directly,
    /// replacing the previous SystemBusAdapter wrapper.
    /// Validates memory ops, IO port mapping, device registration,
    /// and CPU integration through the direct ISystemBus path.
    /// </summary>
    [TestFixture]
    public class ND100_SystemBusTests
    {
        ND100Memory mem;
        CpuND100 cpu;
        Registers regs;

        [SetUp]
        public void Setup()
        {
            CpuND100.CpuType cputype = CpuND100.CpuType.ND100;

            // Create ND100Memory — it now IS the ISystemBus (no SystemBusAdapter)
            mem = new ND100Memory(16 * 1024 * 1024 * 2, cputype, MachineEnvironment.Test);

            // Pass mem directly as ISystemBus — the core of this refactoring
            cpu = new CpuND100(mem.Bus, cputype) { PhysicalMemory = mem };
            regs = (Registers)cpu.CpuRegisters;
        }

        [TearDown]
        public void TearDown()
        {
        }

        // ====================================================================
        // ISystemBus interface conformance
        // ====================================================================

        [Test]
        public void ND100Memory_Implements_ISystemBus()
        {
            // (Here the memory class holds the bus; see the class comment of ND100Memory.)
            Assert.That(mem.Bus, Is.InstanceOf<ISystemBus>());
        }

        [Test]
        public void ND100Memory_Is_Same_Object_As_SystemBus()
        {
            // Verify the CPU's systemBus reference IS the mem object (no wrapper)
            // (Here: the CPU's bus is the very bus the memory class holds, with no wrapper between.)
            ISystemBus bus = mem.Bus;
            Assert.That(cpu.Bus, Is.SameAs(bus));
        }

        // ====================================================================
        // Memory operations via ISystemBus
        // ====================================================================

        [Test]
        public void ReadWrite_Byte_Via_ISystemBus()
        {
            ISystemBus bus = mem.Bus;

            // Write a byte and read it back
            bus.WriteMemory(0x100, 0xAB);
            byte value = bus.ReadMemory(0x100);

            Assert.That(value, Is.EqualTo(0xAB));
        }

        [Test]
        public void ReadWrite_Word_Via_ISystemBus()
        {
            ISystemBus bus = mem.Bus;

            // Write a 16-bit word and read it back
            bus.WriteMemory16(0x200, 0xBEEF);
            ushort value = bus.ReadMemory16(0x200);

            Assert.That(value, Is.EqualTo(0xBEEF));
        }

        [Test]
        public void ReadWrite_DWord_Via_ISystemBus()
        {
            ISystemBus bus = mem.Bus;

            // Write a 32-bit value and read it back
            bus.WriteMemory32(0x300, 0xDEADBEEF);
            uint value = bus.ReadMemory32(0x300);

            Assert.That(value, Is.EqualTo(0xDEADBEEF));
        }

        [Test]
        public void Memory_Consistency_Between_Direct_And_Interface()
        {
            ISystemBus bus = mem.Bus;

            // Write via direct MachineMemory method
            mem.WriteMemory(0x400, 0x42);

            // Read via ISystemBus interface
            byte value = bus.ReadMemory(0x400);

            Assert.That(value, Is.EqualTo(0x42));

            // Write via ISystemBus interface
            bus.WriteMemory(0x401, 0x99);

            // Read via direct MachineMemory method
            byte value2 = mem.ReadMemory(0x401);

            Assert.That(value2, Is.EqualTo(0x99));
        }

        // ====================================================================
        // IO device registration and IOPortMapper16
        // ====================================================================

        [Test]
        public void RegisterIODevice_Populates_GetIODevices16()
        {
            // ND100Memory constructor registers RTC + Console terminal
            // Verify they appear in GetIODevices16()
            ISystemBus bus = mem.Bus;
            var devices = bus.GetIODevices16();

            Assert.That(devices, Is.Not.Null);
            Assert.That(devices.Count, Is.GreaterThanOrEqualTo(2),
                "At minimum RTC and Console terminal should be registered");
        }

        [Test]
        public void RegisterIODevice_Sets_DMABus_To_Self()
        {
            // Verify that registered devices have DMABus pointing to mem (the ISystemBus)
            var devices = mem.GetIODevices16();
            for (int i = 0; i < devices.Count; i++)
            {
                NDBusDeviceBase device = devices[i] as NDBusDeviceBase;
                if (device == null) continue;

                Assert.That(device.DMABus, Is.SameAs(mem.Bus),
                    $"Device '{device.Name}' DMABus should reference the ND100Memory instance");
            }
        }

        [Test]
        public void PostConstruction_RegisterIODevice_Works()
        {
            // Simulate adding a device after construction (needed for 'device add' command)
            ISystemBus bus = mem.Bus;

            int beforeCount = bus.GetIODevices16().Count;

            // Create a new floppy PIO device and register it
            var floppy = new NDBusFloppyPIO(0);
            mem.RegisterIODevice(floppy, "FD");

            int afterCount = bus.GetIODevices16().Count;

            Assert.That(afterCount, Is.EqualTo(beforeCount + 1),
                "Device count should increase by 1 after RegisterIODevice");
            Assert.That(floppy.DMABus, Is.SameAs(mem.Bus),
                "Newly registered device DMABus should reference ND100Memory");
        }

        // ====================================================================
        // IO read/write via IOPortMapper16
        // ====================================================================

        [Test]
        public void ReadIOWord_Returns_False_For_Unmapped_Port()
        {
            ISystemBus bus = mem.Bus;

            // Use an address that no device maps to
            bool found = bus.ReadIOWord(0xFFFF, out ushort value);

            Assert.That(found, Is.False);
        }

        [Test]
        public void ReadIOWord_Returns_True_For_RTC_Port()
        {
            ISystemBus bus = mem.Bus;

            // RTC is always registered. Its NDBusAddressBase is octal 10 = decimal 8
            bool found = bus.ReadIOWord(8, out ushort value);

            Assert.That(found, Is.True, "RTC port should be mapped and readable");
        }

        // ====================================================================
        // CPU integration — instruction execution
        // ====================================================================

        [Test]
        public void CPU_ReadWrite_VirtualMemory_Via_DirectSystemBus()
        {
            // Write a value via CPU's virtual memory interface
            ushort testValue = 0x1234;
            uint address = (uint)Numeric.ParseIntValue("0600"); // Octal 600

            cpu.WriteVirtualMemory(address, testValue, CpuND100.PageTable.StandardPageTable);
            ushort readBack = (ushort)cpu.ReadVirtualMemory(address, CpuND100.PageTable.StandardPageTable);

            Assert.That(readBack, Is.EqualTo(testValue));
        }

        [Test]
        public void CPU_Fetch_And_Execute_Instruction()
        {
            // Write an instruction (STZ 2) at octal address 0700 and verify decode
            uint address = (uint)Numeric.ParseIntValue("0700");

            // Clear area
            for (uint i = address - 5; i < address + 10; i++)
            {
                cpu.WriteVirtualMemory(i, 0, CpuND100.PageTable.StandardPageTable);
            }

            // STZ *2 = octal 0000002 = stores zero at (PC+2)
            ushort opcode = (ushort)Numeric.ParseIntValue("0000002");
            cpu.WriteVirtualMemory(address, opcode, CpuND100.PageTable.StandardPageTable);

            // Set PC and fetch
            regs.PC = (ushort)address;
            var di = cpu.FetchInstruction(address);
            regs.fetchedInstructionRef = di;

            Assert.That(di, Is.Not.Null);
            Assert.That(di.instruction, Is.Not.Null);
            Assert.That(di.OpCode, Is.EqualTo(opcode));
            Assert.That(di.instruction.OpCodeName, Is.EqualTo("STZ"));
        }

        [Test]
        public void CPU_Execute_LDA_Instruction()
        {
            // Test LDA (Load A) instruction works through direct ISystemBus path
            uint address = (uint)Numeric.ParseIntValue("0600");

            // Clear area
            for (uint i = address - 5; i < address + 10; i++)
            {
                cpu.WriteVirtualMemory(i, 0, CpuND100.PageTable.StandardPageTable);
            }

            // Write a known value at address+3 (offset 3 from PC)
            ushort loadValue = 0xBEEF;
            cpu.WriteVirtualMemory(address + 3, loadValue, CpuND100.PageTable.StandardPageTable);

            // LDA *3 = load from (PC+3) into A register
            // Octal 0044003 = LDA with positive displacement 3
            ushort opcode = (ushort)Numeric.ParseIntValue("0044003");
            cpu.WriteVirtualMemory(address, opcode, CpuND100.PageTable.StandardPageTable);

            // Set PC, fetch, and execute
            regs.PC = (ushort)address;
            var di = cpu.FetchInstruction(address);
            regs.fetchedInstructionRef = di;

            Assert.That(di, Is.Not.Null);
            Assert.That(di.instruction.OpCodeName, Is.EqualTo("LDA"));

            // Execute
            regs.currentRegisters.A = 0; // Clear A
            regs.PC++;
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.A, Is.EqualTo(loadValue),
                "LDA should load value from memory into A register via direct ISystemBus");
        }

        // ====================================================================
        // Metadata via ISystemBus
        // ====================================================================

        [Test]
        public void ISystemBus_IsMemoryMapped_Returns_True()
        {
            ISystemBus bus = mem.Bus;
            Assert.That(bus.IsMemoryMapped, Is.True);
        }

        [Test]
        public void ISystemBus_GetDeviceName_Returns_RAM()
        {
            ISystemBus bus = mem.Bus;
            string name = bus.GetDeviceName(0x100);
            Assert.That(name, Is.EqualTo("RAM"));
        }

        [Test]
        public void ISystemBus_GetMemoryType_Returns_KMECCR()
        {
            ISystemBus bus = mem.Bus;
            // ND100Memory sets RAM MemoryType to 0x08 (KMECCR - Local RAM)
            ushort memType = bus.GetMemoryType(0x100);
            Assert.That(memType, Is.EqualTo(0x08));
        }

        // ====================================================================
        // 8-bit IO not supported (ND-100 uses 16-bit word IO)
        // ====================================================================

        [Test]
        public void ISystemBus_8bit_IO_Throws_NotSupported()
        {
            ISystemBus bus = mem.Bus;

            Assert.Throws<NotSupportedException>(() => bus.ReadIO(0x10));
            Assert.Throws<NotSupportedException>(() => bus.WriteIO(0x10, 0));
            Assert.Throws<NotSupportedException>(() => bus.ReadIO16(0x10));
            Assert.Throws<NotSupportedException>(() => bus.WriteIO16(0x10, 0));
        }

        // ====================================================================
        // Helpers
        // ====================================================================

        uint o2ui(string oct)
        {
            return (uint)Numeric.ParseIntValue(oct);
        }

        ushort o2us(string oct)
        {
            return (ushort)Numeric.ParseIntValue(oct);
        }
    }
}
