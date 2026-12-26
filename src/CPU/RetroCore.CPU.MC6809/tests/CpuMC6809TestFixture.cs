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
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests
{
    /// <summary>
    /// Shared base for 6809 per-opcode single-step test fixtures. Mirrors the
    /// Z80 pattern: each derived fixture sets pre-values on registers /
    /// memory, executes one instruction, then asserts post-values on
    /// registers, memory, flags, and exact cycle count.
    /// </summary>
    public abstract class CpuMC6809TestFixture
    {
        /// <summary>CPU under test — freshly constructed by <see cref="SetUp"/> before every test.</summary>
        protected CpuMC6809 cpu = null!;

        /// <summary>Flat 64 KB RAM bus. Tests load opcode bytes here before executing.</summary>
        protected TestBus bus = null!;

        /// <summary>Fresh CPU + bus per test. PC starts at 0x0400, S at 0xFF00.</summary>
        [SetUp]
        public void SetUp()
        {
            bus = new TestBus();
            // Populate the reset vector so Reset() doesn't load a garbage PC.
            bus.Memory[0xFFFE] = 0x04; // big-endian high byte
            bus.Memory[0xFFFF] = 0x00; // low byte
            cpu = new CpuMC6809(bus);
            cpu.Reset();
            cpu.Registers.S = 0xFF00;
        }

        /// <summary>Load <paramref name="program"/> at PC and execute one instruction.</summary>
        protected int LoadAndExecute(params byte[] program)
        {
            uint pc = cpu.Registers.PC;
            for (int i = 0; i < program.Length; i++)
            {
                bus.Memory[pc + i] = program[i];
            }
            return cpu.ExecuteOne();
        }

        /// <summary>Load <paramref name="program"/> at <paramref name="address"/> and set PC, then execute one instruction.</summary>
        protected int LoadAndExecuteAt(uint address, params byte[] program)
        {
            for (int i = 0; i < program.Length; i++)
            {
                bus.Memory[address + i] = program[i];
            }
            cpu.Registers.PC = (ushort)address;
            return cpu.ExecuteOne();
        }

        /// <summary>
        /// Minimal <see cref="ISystemBus"/> implementation for 6809 tests —
        /// flat 64 KB RAM, big-endian word access (matches 6809 silicon).
        /// </summary>
        public sealed class TestBus : ISystemBus
        {
            /// <summary>Flat 64 KB RAM backing store.</summary>
            public readonly byte[] Memory = new byte[0x10000];

            /// <summary>Flat-memory test bus — no per-space metadata.</summary>
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;

            public byte ReadMemory(uint address) => Memory[address & 0xFFFF];
            public void WriteMemory(uint address, byte value) => Memory[address & 0xFFFF] = value;

            /// <summary>Big-endian 16-bit read — 6809 wire order.</summary>
            public ushort ReadMemory16(uint address)
            {
                byte hi = Memory[address & 0xFFFF];
                byte lo = Memory[(address + 1) & 0xFFFF];
                return (ushort)((hi << 8) | lo);
            }

            /// <summary>Big-endian 16-bit write — 6809 wire order.</summary>
            public void WriteMemory16(uint address, ushort value)
            {
                Memory[address & 0xFFFF] = (byte)(value >> 8);
                Memory[(address + 1) & 0xFFFF] = (byte)(value & 0xFF);
            }

            public uint ReadMemory32(uint address) => 0;
            public void WriteMemory32(uint address, uint value) { }
            public byte ReadMemory(uint address, MemoryAccessType accessType) => ReadMemory(address);
            public void WriteMemory(uint address, byte value, MemoryAccessType accessType) => WriteMemory(address, value);
            public ushort ReadMemory16(uint address, MemoryAccessType accessType) => ReadMemory16(address);
            public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) => WriteMemory16(address, value);
            public uint ReadMemory32(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) { }
            public byte ReadMemory(uint address, ReadFlags flags) => ReadMemory(address);
            public ushort ReadMemory16(uint address, ReadFlags flags) => ReadMemory16(address);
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
            public Endian GetEndian() => Endian.BigEndian;
            public void WriteMemory32W(uint pa, ushort value, bool isByte = false) { }
            public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;
        }
    }
}
