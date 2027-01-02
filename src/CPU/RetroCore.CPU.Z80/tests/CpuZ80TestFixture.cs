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
    /// Shared base of the Z80 single-step test fixtures, each of which covers one instruction category (root, CB, DD,
    /// ED, FD, DDCB, FDCB).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A test sets values in registers and memory, executes one instruction, then asserts registers, memory, flags and
    /// the exact cycle count. The 8080 tests follow the same pattern with <c>Cpu8080TestFixture</c>.
    /// </para>
    /// <para>
    /// Parameterized tests with <c>[TestCase]</c> cover each register or bit position from one method body.
    /// </para>
    /// </remarks>
    public abstract class CpuZ80TestFixture
    {
        /// <summary>
        /// CPU under test — freshly constructed by <see cref="SetUp"/> before every test.
        /// </summary>
        protected CpuZ80 Cpu = null!;

        /// <summary>
        /// Flat 64 KB RAM bus. Tests load opcode bytes here before executing.
        /// </summary>
        protected TestBus Bus = null!;

        /// <summary>
        /// Makes a fresh CPU and bus for each test. PC starts at 0x0000 and SP at 0xFF00; derived tests override them
        /// before they call <see cref="LoadAndExecute"/>.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            Bus = new TestBus();
            Cpu = new CpuZ80(Bus);
            Cpu.Reset();
            Cpu.Registers.PC = 0x0000;
            Cpu.Registers.SP = 0xFF00;
        }

        /// <summary>
        /// Loads <paramref name="program"/> at <c>0x0000</c>, points PC there and fetches one instruction without
        /// running it.
        /// </summary>
        /// <param name="program">
        /// The bytes of the program.
        /// </param>
        /// <returns>
        /// The fetched-instruction record, so a test can assert how the fetch pipeline decodes prefixes.
        /// </returns>
        protected Z80FetchedInstruction? LoadAndFetch(params byte[] program)
        {
            for (int i = 0; i < program.Length; i++) Bus.Memory[i] = program[i];
            Cpu.Registers.PC = 0x0000;
            return Cpu.FetchInstruction(0x0000);
        }

        /// <summary>
        /// Loads <paramref name="program"/> at <c>0x0000</c>, points PC there and executes exactly one instruction via
        /// <c>Cpu.ExecuteOne()</c>.
        /// </summary>
        /// <param name="program">
        /// The bytes of the program.
        /// </param>
        /// <returns>
        /// The cycle count the CPU reported, which tests compare with the Z80 cycle table at pastraiser.com.
        /// </returns>
        protected int LoadAndExecute(params byte[] program)
        {
            for (int i = 0; i < program.Length; i++) Bus.Memory[i] = program[i];
            Cpu.Registers.PC = 0x0000;
            return Cpu.ExecuteOne();
        }

        /// <summary>
        /// Sets an 8-bit main register by its number in an opcode.
        /// </summary>
        /// <remarks>
        /// 6 is not a register but the memory byte at HL, and throws. Tests that want to write through HL do
        /// <c>Bus.Memory[HL] = x</c> themselves.
        /// </remarks>
        /// <param name="index">
        /// Its number in an opcode: 0 to 5 are B, C, D, E, H and L, 7 is A.
        /// </param>
        /// <param name="value">
        /// The new value.
        /// </param>
        protected void SetReg(int index, byte value)
        {
            switch (index)
            {
                case 0: Cpu.Registers.B = value; break;
                case 1: Cpu.Registers.C = value; break;
                case 2: Cpu.Registers.D = value; break;
                case 3: Cpu.Registers.E = value; break;
                case 4: Cpu.Registers.H = value; break;
                case 5: Cpu.Registers.L = value; break;
                case 7: Cpu.Registers.A = value; break;
                default: throw new ArgumentException($"Z80 register index {index} not directly writable (6 = (HL) — use Bus.Memory[HL]).");
            }
        }

        /// <summary>
        /// Reads an 8-bit main register by its number in an opcode.
        /// </summary>
        /// <param name="index">
        /// Its number in an opcode: 0 to 5 are B, C, D, E, H and L, 7 is A.
        /// </param>
        /// <returns>
        /// The value of the register.
        /// </returns>
        protected byte GetReg(int index) => index switch
        {
            0 => Cpu.Registers.B,
            1 => Cpu.Registers.C,
            2 => Cpu.Registers.D,
            3 => Cpu.Registers.E,
            4 => Cpu.Registers.H,
            5 => Cpu.Registers.L,
            7 => Cpu.Registers.A,
            _ => throw new ArgumentException($"Z80 register index {index} not directly readable (6 = (HL)).")
        };

        /// <summary>
        /// Minimal <see cref="ISystemBus"/> for Z80 tests — flat 64 KB RAM + IO capture for <c>IN</c> / <c>OUT</c>
        /// assertions.
        /// </summary>
        public sealed class TestBus : ISystemBus
        {
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public readonly byte[] Memory = new byte[0x10000];

            /// <summary>
            /// Value returned by <c>IN</c> instructions. Tests set this before executing <c>IN A,(port)</c>.
            /// </summary>
            public byte IoReadValue;

            /// <summary>
            /// Port number captured by the most recent <c>OUT</c>. Tests read this to assert the opcode addressed the
            /// right port.
            /// </summary>
            public ushort LastIoPort;

            /// <summary>
            /// Byte captured by the most recent <c>OUT</c>.
            /// </summary>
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
            public event IOPortLogHandler? IOPortAccessed { add { } remove { } }
            public event MemoryAccessedHandler? MemoryAccessed { add { } remove { } }
            public event IOAccessedHandler? IOAccessed { add { } remove { } }
            public event CartridgeChangedHandler? CartridgeInserted { add { } remove { } }
            public event CartridgeChangedHandler? CartridgeRemoved { add { } remove { } }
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
