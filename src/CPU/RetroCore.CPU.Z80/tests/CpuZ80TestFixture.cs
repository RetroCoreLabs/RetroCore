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

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// Shared base for Z80 per-opcode single-step test fixtures. Mirrors the
    /// 8080 <c>Cpu8080TestFixture</c> pattern: each derived fixture covers one
    /// instruction category (Root / CB / DD / ED / FD / DDCB / FDCB) and runs
    /// tests that <b>set pre-values on registers and memory, execute one
    /// instruction, then assert post-values on registers, memory, flags, and
    /// exact cycle count</b>.
    ///
    /// <para>Handler commits add parameterized tests via <c>[TestCase]</c> to
    /// cover each register / bit-position variant from one method body — same
    /// technique that kept the 8080 test file to 56 tests covering 200+ opcodes.</para>
    /// </summary>
    public abstract class CpuZ80TestFixture
    {
        /// <summary>CPU under test — freshly constructed by <see cref="SetUp"/> before every test.</summary>
        protected CpuZ80 cpu = null!;

        /// <summary>Flat 64 KB RAM bus. Tests load opcode bytes here before executing.</summary>
        protected TestBus bus = null!;

        /// <summary>Fresh CPU + bus per test. PC starts at 0x0000, SP at 0xFF00; derived tests override before calling <see cref="LoadAndExecute"/>.</summary>
        [SetUp]
        public void SetUp()
        {
            bus = new TestBus();
            cpu = new CpuZ80(bus);
            cpu.Reset();
            cpu.Registers.PC = 0x0000;
            cpu.Registers.SP = 0xFF00;
        }

        /// <summary>
        /// Load <paramref name="program"/> bytes at <c>0x0000</c>, point PC at
        /// 0x0000, and (in future turns once <c>ExecuteOne</c> is wired) run
        /// exactly one instruction. Currently returns the fetched-instruction
        /// record so tests can assert the fetch pipeline decodes prefixes
        /// correctly.
        /// </summary>
        protected Z80FetchedInstruction? LoadAndFetch(params byte[] program)
        {
            for (int i = 0; i < program.Length; i++) bus.Memory[i] = program[i];
            cpu.Registers.PC = 0x0000;
            return cpu.FetchInstruction(0x0000);
        }

        /// <summary>
        /// Load <paramref name="program"/> into memory at <c>0x0000</c>, point
        /// PC there, and execute exactly one instruction via
        /// <c>cpu.ExecuteOne()</c>. Returns the cycle count the CPU reported
        /// for that instruction — tests assert against this against the Z80
        /// cycle table at pastraiser.com.
        /// </summary>
        protected int LoadAndExecute(params byte[] program)
        {
            for (int i = 0; i < program.Length; i++) bus.Memory[i] = program[i];
            cpu.Registers.PC = 0x0000;
            return cpu.ExecuteOne();
        }

        /// <summary>
        /// Set an 8-bit main register by the Z80 opcode-encoding index
        /// (0=B, 1=C, 2=D, 3=E, 4=H, 5=L, 6=(HL), 7=A). Slot 6 is not a
        /// register — it's the memory-via-HL pointer, and throws. Tests that
        /// want to write through HL should do <c>bus.Memory[HL] = x</c>
        /// themselves.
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
                default: throw new ArgumentException($"Z80 register index {index} not directly writable (6 = (HL) — use bus.Memory[HL]).");
            }
        }

        /// <summary>Read an 8-bit main register by the Z80 opcode-encoding index.</summary>
        protected byte GetReg(int index) => index switch
        {
            0 => cpu.Registers.B,
            1 => cpu.Registers.C,
            2 => cpu.Registers.D,
            3 => cpu.Registers.E,
            4 => cpu.Registers.H,
            5 => cpu.Registers.L,
            7 => cpu.Registers.A,
            _ => throw new ArgumentException($"Z80 register index {index} not directly readable (6 = (HL)).")
        };

        /// <summary>Minimal <see cref="ISystemBus"/> for Z80 tests — flat 64 KB RAM + IO capture for <c>IN</c> / <c>OUT</c> assertions.</summary>
        public sealed class TestBus : ISystemBus
        {
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public readonly byte[] Memory = new byte[0x10000];

            /// <summary>Value returned by <c>IN</c> instructions. Tests set this before executing <c>IN A,(port)</c>.</summary>
            public byte IoReadValue;
            /// <summary>Port number captured by the most recent <c>OUT</c>. Tests read this to assert the opcode addressed the right port.</summary>
            public ushort LastIoPort;
            /// <summary>Byte captured by the most recent <c>OUT</c>.</summary>
            public byte LastIoValue;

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
            public void WriteIO(ushort port, byte value) { LastIoPort = port; LastIoValue = value; }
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
