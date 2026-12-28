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

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// Shared base for the per-opcode single-step test fixtures. Each derived
    /// fixture covers one instruction category (DataTransfer / Arithmetic / Logic
    /// / Rotate / Branch / Stack / IOControl) and asserts register state, memory
    /// diffs, flag state, and exact cycle count after a single instruction runs.
    /// </summary>
    public abstract class Cpu8080TestFixture
    {
        /// <summary>CPU under test — re-created by <see cref="SetUp"/> for every test to guarantee independence.</summary>
        protected Cpu8080 cpu = null!;

        /// <summary>Flat 64 KB RAM bus the CPU fetches from and writes to.</summary>
        protected TestBus bus = null!;

        /// <summary>
        /// Fresh CPU + bus for every test. PC defaults to <c>0x0000</c> and SP to
        /// <c>0xFF00</c>; derived tests can override the PC before writing their
        /// program via <see cref="LoadAndExecute"/>.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            bus = new TestBus();
            cpu = new Cpu8080(bus);
            cpu.Reset();
            cpu.Registers.PC = 0x0000;
            cpu.Registers.SP = 0xFF00;
        }

        /// <summary>
        /// Load <paramref name="program"/> into memory at <c>0x0000</c> and execute
        /// exactly one instruction. Returns the cycle count the CPU reported for
        /// that instruction — tests assert against this against the 8080 cycle
        /// table (Intel, MCS-80/85 Family User's Manual, January 1983, page 5-19).
        /// </summary>
        protected int LoadAndExecute(params byte[] program)
        {
            for (int i = 0; i < program.Length; i++) bus.Memory[i] = program[i];
            cpu.Registers.PC = 0x0000;
            return cpu.ExecuteOne();
        }

        /// <summary>
        /// Load <paramref name="program"/> at an arbitrary <paramref name="address"/>,
        /// position PC there, and execute exactly one instruction. Useful for
        /// branch/call/return tests where the code doesn't start at 0x0000.
        /// </summary>
        protected int LoadAt(uint address, params byte[] program)
        {
            for (int i = 0; i < program.Length; i++) bus.Memory[(address + i) & 0xFFFF] = program[i];
            cpu.Registers.PC = address;
            return cpu.ExecuteOne();
        }

        /// <summary>
        /// Set a general-purpose 8080 register by index (0=B, 1=C, 2=D, 3=E, 4=H,
        /// 5=L, 7=A). Index 6 (M — memory via HL) is not supported and throws.
        /// </summary>
        protected void SetReg(int index, byte value)
        {
            switch (index)
            {
                case 0: cpu.Registers.B = value; break;
                case 1: cpu.Registers.C = value; break;
                case 2: cpu.Registers.D = value; break;
                case 3: cpu.Registers.E = value; break;
                case 4: cpu.Registers.H = value; break;
                case 5: cpu.Registers.L = value; break;
                case 7: cpu.Registers.A = value; break;
                default: throw new ArgumentException($"Register index {index} not writable directly (6 = M, use HL + memory).");
            }
        }

        /// <summary>Read a general-purpose register by the same index convention as <see cref="SetReg"/>.</summary>
        protected byte GetReg(int index)
        {
            return index switch
            {
                0 => cpu.Registers.B,
                1 => cpu.Registers.C,
                2 => cpu.Registers.D,
                3 => cpu.Registers.E,
                4 => cpu.Registers.H,
                5 => cpu.Registers.L,
                7 => cpu.Registers.A,
                _ => throw new ArgumentException($"Register index {index} not readable directly (6 = M).")
            };
        }

        /// <summary>Short alias for the 16-bit HL register pair — frequently used as a memory pointer.</summary>
        protected ushort HL
        {
            get => (ushort)((cpu.Registers.H << 8) | cpu.Registers.L);
            set { cpu.Registers.H = (byte)(value >> 8); cpu.Registers.L = (byte)(value & 0xFF); }
        }

        /// <summary>Short alias for the 16-bit BC register pair.</summary>
        protected ushort BC
        {
            get => (ushort)((cpu.Registers.B << 8) | cpu.Registers.C);
            set { cpu.Registers.B = (byte)(value >> 8); cpu.Registers.C = (byte)(value & 0xFF); }
        }

        /// <summary>Short alias for the 16-bit DE register pair.</summary>
        protected ushort DE
        {
            get => (ushort)((cpu.Registers.D << 8) | cpu.Registers.E);
            set { cpu.Registers.D = (byte)(value >> 8); cpu.Registers.E = (byte)(value & 0xFF); }
        }

        /// <summary>Flat 64 KB RAM bus — fetches the opcode bytes tests load, writes straight to memory.</summary>
        public sealed class TestBus : ISystemBus
        {
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public readonly byte[] Memory = new byte[0x10000];

            public byte ReadMemory(uint address) => Memory[address & 0xFFFF];
            public void WriteMemory(uint address, byte value) => Memory[address & 0xFFFF] = value;
            public ushort ReadMemory16(uint address)
            {
                byte lo = Memory[address & 0xFFFF];
                byte hi = Memory[(address + 1) & 0xFFFF];
                return (ushort)((hi << 8) | lo);
            }
            public void WriteMemory16(uint address, ushort value)
            {
                Memory[address & 0xFFFF] = (byte)(value & 0xFF);
                Memory[(address + 1) & 0xFFFF] = (byte)(value >> 8);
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
            public byte ReadIO(ushort port) => IoReadValue;
            public void WriteIO(ushort port, byte value) { LastIoPort = (byte)port; LastIoValue = value; }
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

            /// <summary>Value returned by <c>IN</c> instructions — tests set this before executing the opcode.</summary>
            public byte IoReadValue;
            /// <summary>Port captured by the last <c>OUT</c> instruction — tests read this to assert the opcode's IO port argument.</summary>
            public byte LastIoPort;
            /// <summary>Byte captured by the last <c>OUT</c> instruction — tests read this to assert the value the CPU put on the data bus.</summary>
            public byte LastIoValue;
        }
    }
}
