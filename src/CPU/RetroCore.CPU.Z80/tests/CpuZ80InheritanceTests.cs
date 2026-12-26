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

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// Smoke tests that prove the Z80 shell correctly sits on top of
    /// <see cref="CpuBase"/> / <see cref="RegistersBase"/>. Same shape as the
    /// 8080 inheritance tests — the instruction-set layer is not part of
    /// this scaffolding drop; handlers come in subsequent commits.
    /// </summary>
    [TestFixture]
    public class CpuZ80InheritanceTests
    {
        [Test]
        public void CpuZ80_Is_CpuBase()
        {
            CpuZ80 cpu = new CpuZ80(new NullBusForZ80());
            Assert.That(cpu, Is.InstanceOf<CpuBase>());
        }

        [Test]
        public void CpuZ80_Registers_IsZ80Registers_ViaImplicitUpcast()
        {
            CpuZ80 cpu = new CpuZ80(new NullBusForZ80());
            Assert.That(cpu.CpuRegisters, Is.InstanceOf<Z80Registers>());
            Assert.That(cpu.CpuRegisters, Is.SameAs(cpu.Registers));
        }

        [Test]
        public void CpuZ80_Registers_ExposesConcreteType_WithoutCast()
        {
            CpuZ80 cpu = new CpuZ80(new NullBusForZ80());
            cpu.Registers.A = 0xAB;
            cpu.Registers.H = 0x12;
            cpu.Registers.L = 0x34;
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xAB));
            Assert.That(cpu.Registers.HL, Is.EqualTo((ushort)0x1234), "HL composite reads H<<8 | L.");
        }

        [Test]
        public void CpuZ80_Endian_IsLittleEndian()
        {
            CpuZ80 cpu = new CpuZ80(new NullBusForZ80());
            Assert.That(cpu.Endian, Is.EqualTo(Endian.LittleEndian));
        }

        [Test]
        public void CpuZ80_AddressMask_Is16Bit()
        {
            CpuZ80 cpu = new CpuZ80(new NullBusForZ80());
            Assert.That(cpu.AddressMask, Is.EqualTo(0xFFFFu));
        }

        [Test]
        public void Reset_ClearsAllRegisters_AndBaseCounters()
        {
            CpuZ80 cpu = new CpuZ80(new NullBusForZ80());
            cpu.Registers.A = 0x55;
            cpu.Registers.BC = 0x1234;
            cpu.Registers.HL = 0xABCD;
            cpu.Registers.IX = 0x8000;
            cpu.Registers.PC = 0x0100;
            cpu.Registers.SP = 0xFFFE;
            cpu.Registers.IFF1 = true;

            cpu.Reset();

            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0));
            Assert.That(cpu.Registers.BC, Is.EqualTo((ushort)0));
            Assert.That(cpu.Registers.HL, Is.EqualTo((ushort)0));
            Assert.That(cpu.Registers.IX, Is.EqualTo((ushort)0));
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0));
            Assert.That(cpu.Registers.IFF1, Is.False);
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
        }

        [Test]
        public void RegisterPair_AF_RoundTrip()
        {
            CpuZ80 cpu = new CpuZ80(new NullBusForZ80());
            cpu.Registers.AF = 0xAB42;
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xAB));
            Assert.That((byte)cpu.Registers.F, Is.EqualTo((byte)0x42));
            Assert.That(cpu.Registers.AF, Is.EqualTo((ushort)0xAB42));
        }

        [Test]
        public void ShadowRegisters_IndependentOfMain()
        {
            CpuZ80 cpu = new CpuZ80(new NullBusForZ80());
            cpu.Registers.AF = 0x1111;
            cpu.Registers.AF1 = 0x2222;
            Assert.That(cpu.Registers.AF, Is.EqualTo((ushort)0x1111));
            Assert.That(cpu.Registers.AF1, Is.EqualTo((ushort)0x2222));
        }

        [Test]
        public void DualSurface_StateDirectAccess_MatchesPropertyAccess()
        {
            CpuZ80 cpu = new CpuZ80(new NullBusForZ80());
            cpu.Registers.A = 0x42;
            Assert.That(cpu.Registers.State.A, Is.EqualTo((byte)0x42),
                "Property write must land in the struct field — single source of truth.");

            cpu.Registers.State.B = 0x84;
            Assert.That(cpu.Registers.B, Is.EqualTo((byte)0x84),
                "Struct-field write must be visible through the property — debugger reflection sees hot-path state.");
        }

        [Test]
        public void GetRegisterLayout_OrdersAllSixGroups()
        {
            CpuZ80 cpu = new CpuZ80(new NullBusForZ80());
            RegisterLayout layout = cpu.Registers.GetRegisterLayout();

            Assert.That(layout.Groups, Has.Count.EqualTo(6));
            Assert.That(layout.Groups[0].GroupName, Is.EqualTo("Core"));
            Assert.That(layout.Groups[1].GroupName, Is.EqualTo("Main"));
            Assert.That(layout.Groups[2].GroupName, Is.EqualTo("Shadow"));
            Assert.That(layout.Groups[3].GroupName, Is.EqualTo("Special"));
            Assert.That(layout.Groups[4].GroupName, Is.EqualTo("Index"));
            Assert.That(layout.Groups[5].GroupName, Is.EqualTo("Control"));
        }

        [Test]
        public void InterruptMode_DefaultsToMode0()
        {
            CpuZ80 cpu = new CpuZ80(new NullBusForZ80());
            Assert.That(cpu.Registers.InterruptMode, Is.EqualTo(InterruptMode.Mode0));
        }

        [Test]
        public void InterruptMode_RoundTrip()
        {
            CpuZ80 cpu = new CpuZ80(new NullBusForZ80());
            cpu.Registers.InterruptMode = InterruptMode.Mode2;
            Assert.That(cpu.Registers.State.InterruptMode, Is.EqualTo(InterruptMode.Mode2));
            cpu.Registers.InterruptMode = InterruptMode.Mode1;
            Assert.That(cpu.Registers.State.InterruptMode, Is.EqualTo(InterruptMode.Mode1));
        }

        // ── Test double ────────────────────────────────────────────────────

        private sealed class NullBusForZ80 : ISystemBus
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
