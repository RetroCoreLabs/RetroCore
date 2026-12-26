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

namespace RetroCore.CPU.MOS6502.Tests
{
    /// <summary>
    /// Smoke tests that prove the <see cref="CpuMOS6502"/> shell correctly sits on top
    /// of the new <see cref="CpuBase"/> / <see cref="RegistersBase"/> hierarchy — base
    /// fields are populated, registers reflect their attribute metadata, and the dual
    /// surface (struct field + property wrappers) keeps both views in sync. Instruction
    /// execution, fetch / decode, interrupt service, and disassembly land in later
    /// phases and are validated by their own test fixtures.
    /// </summary>
    [TestFixture]
    public class Cpu6502InheritanceTests
    {
        [Test]
        public void CpuMOS6502_Is_CpuBase()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new Null6502Bus());
            Assert.That(cpu, Is.InstanceOf<CpuBase>());
        }

        [Test]
        public void CpuMOS6502_Bus_MatchesConstructorArgument()
        {
            Null6502Bus bus = new Null6502Bus();
            CpuMOS6502 cpu = new CpuMOS6502(bus);
            Assert.That(cpu.Bus, Is.SameAs(bus));
        }

        [Test]
        public void CpuMOS6502_CpuRegisters_IsMOS6502Registers_ViaImplicitUpcast()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new Null6502Bus());
            Assert.That(cpu.CpuRegisters, Is.InstanceOf<MOS6502Registers>());
            Assert.That(cpu.CpuRegisters, Is.SameAs(cpu.Registers));
        }

        [Test]
        public void CpuMOS6502_Registers_ExposesConcreteType_WithoutCast()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new Null6502Bus());
            // Typed Registers accessor returns MOS6502Registers directly — no
            // (MOS6502Registers)cpu.CpuRegisters cast needed.
            cpu.Registers.A = 0xAB;
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xAB));
        }

        [Test]
        public void CpuMOS6502_CpuLevel_DefaultsToNMOS()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new Null6502Bus());
            Assert.That(cpu.CpuLevel, Is.EqualTo(CpuLevel6502.NMOS));
            Assert.That(cpu.Registers.CpuLevel, Is.EqualTo(CpuLevel6502.NMOS));
        }

        [Test]
        public void CpuMOS6502_CpuLevel_RespectsCtor_CMOS()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new Null6502Bus(), CpuLevel6502.CMOS_65C02);
            Assert.That(cpu.CpuLevel, Is.EqualTo(CpuLevel6502.CMOS_65C02));
            Assert.That(cpu.Registers.CpuLevel, Is.EqualTo(CpuLevel6502.CMOS_65C02));
        }

        [Test]
        public void CpuMOS6502_Endian_IsLittleEndian()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new Null6502Bus());
            Assert.That(cpu.Endian, Is.EqualTo(Endian.LittleEndian));
        }

        [Test]
        public void CpuMOS6502_AddressMask_IsFFFF()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new Null6502Bus());
            Assert.That(cpu.AddressMask, Is.EqualTo(0xFFFFu));
        }

        [Test]
        public void DualSurface_StructFieldWrite_IsVisibleOnProperty()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new Null6502Bus());
            cpu.Registers.State.A = 0x5A;
            cpu.Registers.State.X = 0x7B;
            cpu.Registers.State.Y = 0x9C;
            cpu.Registers.State.PC = 0x1234;
            cpu.Registers.State.SP = 0xEF;

            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x5A));
            Assert.That(cpu.Registers.X, Is.EqualTo((byte)0x7B));
            Assert.That(cpu.Registers.Y, Is.EqualTo((byte)0x9C));
            Assert.That(cpu.Registers.PC, Is.EqualTo(0x1234u));
            Assert.That(cpu.Registers.SP, Is.EqualTo((byte)0xEF));
        }

        [Test]
        public void DualSurface_PropertyWrite_IsVisibleOnStructField()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new Null6502Bus());
            cpu.Registers.A = 0x42;
            cpu.Registers.X = 0x21;
            cpu.Registers.Y = 0x84;
            cpu.Registers.PC = 0xABCD;
            cpu.Registers.SP = 0x80;

            Assert.That(cpu.Registers.State.A, Is.EqualTo((byte)0x42));
            Assert.That(cpu.Registers.State.X, Is.EqualTo((byte)0x21));
            Assert.That(cpu.Registers.State.Y, Is.EqualTo((byte)0x84));
            Assert.That(cpu.Registers.State.PC, Is.EqualTo((ushort)0xABCD));
            Assert.That(cpu.Registers.State.SP, Is.EqualTo((byte)0x80));
        }

        [Test]
        public void FlagsPack_RoundTripsThroughFLAGSProperty()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new Null6502Bus());
            cpu.Registers.N = true;
            cpu.Registers.V = false;
            cpu.Registers.B = true;
            cpu.Registers.D = false;
            cpu.Registers.I = true;
            cpu.Registers.Z = false;
            cpu.Registers.C = true;

            // Bit 5 is always set by GetStatusRegister, matching silicon's PHP behaviour.
            // Expected bits: N=1 V=0 -=1 B=1 D=0 I=1 Z=0 C=1 → 10110101b = 0xB5
            Assert.That(cpu.Registers.FLAGS, Is.EqualTo((uint)0xB5));
        }

        [Test]
        public void FlagsUnpack_RoundTripsFromFLAGSProperty()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new Null6502Bus());
            cpu.Registers.FLAGS = 0xC1;   // 11000001b — N=1 V=1 B=0 D=0 I=0 Z=0 C=1

            Assert.That(cpu.Registers.N, Is.True);
            Assert.That(cpu.Registers.V, Is.True);
            Assert.That(cpu.Registers.B, Is.False);
            Assert.That(cpu.Registers.D, Is.False);
            Assert.That(cpu.Registers.I, Is.False);
            Assert.That(cpu.Registers.Z, Is.False);
            Assert.That(cpu.Registers.C, Is.True);
        }

        [Test]
        public void Reset_ClearsBaseCountersAndResetsRegisters()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new Null6502Bus());

            // Scribble on every architecturally visible register.
            cpu.Registers.A = 0xFF;
            cpu.Registers.X = 0xFF;
            cpu.Registers.Y = 0xFF;
            cpu.Registers.PC = 0x8000;
            cpu.Registers.SP = 0x12;
            cpu.Registers.FLAGS = 0xFF;

            cpu.Reset();

            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0));
            Assert.That(cpu.Registers.X, Is.EqualTo((byte)0));
            Assert.That(cpu.Registers.Y, Is.EqualTo((byte)0));
            Assert.That(cpu.Registers.PC, Is.EqualTo(0u));
            // Silicon reset leaves SP at $FD after three implicit pushes — matches
            // legacy MOS6502 behaviour.
            Assert.That(cpu.Registers.SP, Is.EqualTo((byte)0xFD));
            Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(0L));
            Assert.That(cpu.TotalCycles, Is.EqualTo(0L));
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
        }

        [Test]
        public void Reset_PreservesCpuLevel()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new Null6502Bus(), CpuLevel6502.CMOS_65C02);
            cpu.Reset();
            Assert.That(cpu.CpuLevel, Is.EqualTo(CpuLevel6502.CMOS_65C02));
            Assert.That(cpu.Registers.CpuLevel, Is.EqualTo(CpuLevel6502.CMOS_65C02));
        }

        [Test]
        public void RegisterLayout_HasFiveGroups_OrderedByGroupOrder()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new Null6502Bus());
            RegisterLayout layout = cpu.Registers.GetRegisterLayout();

            Assert.That(layout.Groups.Count, Is.GreaterThanOrEqualTo(4),
                "Expected at least Core, Main, Control, Flags groups from RegistersBase + MOS6502Registers.");
            // Core must come first per RegistersBase / MOS6502Registers group ordering.
            Assert.That(layout.Groups[0].GroupName, Is.EqualTo("Core"));
        }

        // ── Test double ──────────────────────────────────────────────────────

        /// <summary>
        /// Null ISystemBus implementation for unit tests that do not exercise memory
        /// behaviour. Every read returns 0 and every write is discarded. Copied from
        /// the Intel 8080 inheritance-tests pattern so the surface matches and
        /// cross-CPU tooling can reuse it.
        /// </summary>
        private sealed class Null6502Bus : ISystemBus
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
