//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// Smoke tests that prove the Cpu8080 shell correctly sits on top of the new
    /// <see cref="CpuBase"/> / <see cref="RegistersBase"/> hierarchy — base fields
    /// are populated, registers reflect their attribute metadata, and a Reset
    /// cycle returns the machine to a canonical clean state. The actual
    /// instruction execution is validated by later tests once the instruction
    /// set is ported.
    /// </summary>
    [TestFixture]
    public class Cpu8080InheritanceTests
    {
        [Test]
        public void Cpu8080_Is_CpuBase()
        {
            Cpu8080 cpu = new Cpu8080(new Null8080Bus());
            Assert.That(cpu, Is.InstanceOf<CpuBase>());
        }

        [Test]
        public void Cpu8080_Bus_MatchesConstructorArgument()
        {
            Null8080Bus bus = new Null8080Bus();
            Cpu8080 cpu = new Cpu8080(bus);
            Assert.That(cpu.Bus, Is.SameAs(bus));
        }

        [Test]
        public void Cpu8080_CpuRegisters_IsIntel8080Registers_ViaImplicitUpcast()
        {
            Cpu8080 cpu = new Cpu8080(new Null8080Bus());
            Assert.That(cpu.CpuRegisters, Is.InstanceOf<Intel8080Registers>());
            Assert.That(cpu.CpuRegisters, Is.SameAs(cpu.Registers));
        }

        [Test]
        public void Cpu8080_Registers_ExposesConcreteType_WithoutCast()
        {
            Cpu8080 cpu = new Cpu8080(new Null8080Bus());
            // The strongly-typed Registers accessor returns Intel8080Registers
            // directly — no (Intel8080Registers)cpu.CpuRegisters cast needed.
            cpu.Registers.A = 0xAB;
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xAB));
        }

        [Test]
        public void Cpu8080_Variant_DefaultsTo8080()
        {
            Cpu8080 cpu = new Cpu8080(new Null8080Bus());
            Assert.That(cpu.Variant, Is.EqualTo(Cpu8080.CpuType.Cpu8080));
        }

        [Test]
        public void Cpu8080_Variant_RespectsCtor()
        {
            Cpu8080 cpu = new Cpu8080(new Null8080Bus(), Cpu8080.CpuType.CPU8085);
            Assert.That(cpu.Variant, Is.EqualTo(Cpu8080.CpuType.CPU8085));
        }

        [Test]
        public void Cpu8080_Endian_IsLittleEndian()
        {
            Cpu8080 cpu = new Cpu8080(new Null8080Bus());
            Assert.That(cpu.Endian, Is.EqualTo(Endian.LittleEndian));
        }

        [Test]
        public void Cpu8080_AddressMask_Is16Bit()
        {
            Cpu8080 cpu = new Cpu8080(new Null8080Bus());
            Assert.That(cpu.AddressMask, Is.EqualTo(0xFFFFu));
        }

        [Test]
        public void Reset_ClearsBase_And_Registers()
        {
            Cpu8080 cpu = new Cpu8080(new Null8080Bus());
            cpu.Registers.A = 0x55;
            cpu.Registers.PC = 0x1234;
            cpu.Registers.SP = 0xFFFE;

            cpu.Reset();

            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0));
            Assert.That(cpu.Registers.PC, Is.EqualTo(0u));
            // SP is deliberately NOT cleared on reset — matches silicon: real 8080 boots
            // with indeterminate SP, so bootloaders always initialise it before first push.
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(0));
            Assert.That(cpu.TotalCycles, Is.EqualTo(0));
        }

        [Test]
        public void GetRegisterInfo_FindsAttributedRegisters()
        {
            Cpu8080 cpu = new Cpu8080(new Null8080Bus());
            cpu.Registers.A = 0x42;
            cpu.Registers.B = 0x10;

            RegisterInfo info = cpu.Registers.GetRegisterInfo();
            Assert.That(info, Is.Not.Null);
            // The flag string is populated from the 8080-specific CalculateFlagsAsString override.
            Assert.That(info.Flags, Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void GetRegisterLayout_OrdersGroups_Core_Main_Control_Debug()
        {
            Cpu8080 cpu = new Cpu8080(new Null8080Bus());
            RegisterLayout layout = cpu.Registers.GetRegisterLayout();

            Assert.That(layout.Groups, Has.Count.GreaterThanOrEqualTo(3));
            // Group 1 = Core, group 2 = Main, group 3 = Control, group 4 = Debug — per [RegisterGroup] ordering.
            Assert.That(layout.Groups[0].GroupName, Is.EqualTo("Core"));
            Assert.That(layout.Groups[1].GroupName, Is.EqualTo("Main"));
        }

        [Test]
        public void Flags_RoundTripViaString()
        {
            Cpu8080 cpu = new Cpu8080(new Null8080Bus());
            cpu.Registers.SF = true;
            cpu.Registers.ZF = true;
            cpu.Registers.AC = false;
            cpu.Registers.PF = true;
            cpu.Registers.CF = false;

            string rendered = cpu.Registers.GetFlagsAsString();
            Assert.That(rendered, Is.EqualTo("SZaPc"));

            // Round trip through the string back into fresh registers
            Intel8080Registers rebuilt = new Intel8080Registers();
            rebuilt.SetFlagsFromString(rendered);
            Assert.That(rebuilt.SF, Is.True);
            Assert.That(rebuilt.ZF, Is.True);
            Assert.That(rebuilt.AC, Is.False);
            Assert.That(rebuilt.PF, Is.True);
            Assert.That(rebuilt.CF, Is.False);
        }

        [Test]
        public void InterruptPending_SetAndClear_RoundTrip()
        {
            Intel8080Registers regs = new Intel8080Registers();
            regs.SetInterruptPending(Intel8080Registers.InterruptPin.INTR);
            Assert.That(regs.IsInterruptPending(Intel8080Registers.InterruptPin.INTR), Is.True);

            regs.ClearInterruptPending(Intel8080Registers.InterruptPin.INTR);
            Assert.That(regs.IsInterruptPending(Intel8080Registers.InterruptPin.INTR), Is.False);
        }

        [Test]
        public void InterruptPending_RST75_CannotBeClearedExternally()
        {
            Intel8080Registers regs = new Intel8080Registers();
            regs.SetInterruptPending(Intel8080Registers.InterruptPin.RST7_5);
            // External clear attempt (isInternal=false) is refused — RST7.5 is latched.
            regs.ClearInterruptPending(Intel8080Registers.InterruptPin.RST7_5);
            Assert.That(regs.IsInterruptPending(Intel8080Registers.InterruptPin.RST7_5), Is.True);
        }

        [Test]
        public void InterruptMask_DoesNotApplyToTrap()
        {
            Intel8080Registers regs = new Intel8080Registers();
            regs.SetInterruptMask(Intel8080Registers.InterruptPin.TRAP, true);
            Assert.That(regs.IsInterruptMasked(Intel8080Registers.InterruptPin.TRAP), Is.False,
                "TRAP is non-maskable by silicon — SetInterruptMask(TRAP, true) must be a no-op.");
        }

        // ── Test double ────────────────────────────────────────────────────

        private sealed class Null8080Bus : ISystemBus
        {
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public byte ReadMemory(uint address) => 0;
            public void WriteMemory(uint address, byte value) { }
            public ushort ReadMemory16(uint address) => 0;
            public void WriteMemory16(uint address, ushort value) { }
            public uint ReadMemory32(uint address) => 0;
            public void WriteMemory32(uint address, uint value) { }
            public byte ReadMemory(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory(uint address, byte value, MemoryAccessType accessType) { }
            public ushort ReadMemory16(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) { }
            public uint ReadMemory32(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) { }
            public byte ReadMemory(uint address, ReadFlags flags) => 0;
            public ushort ReadMemory16(uint address, ReadFlags flags) => 0;
            public uint ReadMemory32(uint address, ReadFlags flags) => 0;
            public byte ReadIO(ushort port) => 0;
            public void WriteIO(ushort port, byte value) { }
            public ushort ReadIO16(ushort port) => 0;
            public void WriteIO16(ushort port, ushort value) { }
            public bool ReadIOWord(uint port, out ushort value) { value = 0; return false; }
            public bool WriteIOWord(uint port, ushort value) => false;
            public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }
            public IIODevice16? FindIODeviceByType(string deviceType) => null;
            public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();
            public string GetDeviceName(uint address) => "";
            public string GetIODeviceName(ushort port) => "";
            public bool IsROM(uint address) => false;
            public bool IsMemoryMapped => true;
            public ushort GetMemoryType(uint address) => 0;
            public void AttachMemoryDevice(IMemoryDevice device) { }
            public void AttachIODevice(IIODevice device) { }
            public void DetachDevice(string deviceName) { }
            public void EnableIOPortLogging(bool enabled = true) { }
#pragma warning disable CS0067
            public event IOPortLogHandler? IOPortAccessed;
            public event MemoryAccessedHandler? MemoryAccessed;
            public event IOAccessedHandler? IOAccessed;
            public event CartridgeChangedHandler? CartridgeInserted;
            public event CartridgeChangedHandler? CartridgeRemoved;
#pragma warning restore CS0067
            public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) { }
            public void InsertCartridge(ICartridge cartridge) { }
            public void RemoveCartridge() { }
            public ICartridge? CurrentCartridge => null;
            public void SetMemoryBank(string bankName, int bankNumber) { }
            public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;
            public void Reset() { }
            public void SetAddressBusMask(int addressBits) { }
            public IMemoryStreamer? MemoryStreamer { get; set; }
            public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();
            public void SetEndian(Endian bigEndian) { }
            public Endian GetEndian() => Endian.LittleEndian;
            public void WriteMemory32W(uint pa, ushort value, bool isByte = false) { }
            public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;
        }
    }
}
