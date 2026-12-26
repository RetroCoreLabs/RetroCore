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

namespace RetroCore.CPU.MOS6502.Tests
{
    /// <summary>
    /// Shared test-bus with 64 KB of flat RAM. Every read returns the byte at the
    /// address; every write mutates the array. No IO, no ROM, no memory-mapped chips —
    /// that keeps single-instruction tests focused on the CPU state machine without
    /// having to wire up a machine.
    /// </summary>
    public sealed class TestBus6502 : ISystemBus
    {
        /// <summary>Raw 64 KB backing store — tests mutate this directly to preload code / data.</summary>
        public readonly byte[] Memory = new byte[0x10000];

        /// <summary>Flat-memory test bus — no per-space metadata.</summary>
        public IReadOnlyList<IMemorySpace>? MemorySpaces => null;

        // ── Bus-cycle trace (for SingleStepTests cycle validation) ────────────
        // When Recording is true, every byte-level bus access is appended to Trace
        // in order, as (address, value, isWrite). This lets the single-step runner
        // compare our per-cycle bus activity against the Tom Harte "cycles" array.
        // ReadMemory16 / WriteMemory16 log TWO entries (the 6502 touches the bus one
        // byte per cycle), matching how the reference trace is structured.

        /// <summary>One recorded bus access: address, value, and whether it was a write.</summary>
        public readonly struct BusAccess
        {
            public readonly ushort Address;
            public readonly byte Value;
            public readonly bool IsWrite;
            public BusAccess(ushort address, byte value, bool isWrite)
            {
                Address = address; Value = value; IsWrite = isWrite;
            }
        }

        /// <summary>When true, bus accesses are appended to <see cref="Trace"/>.</summary>
        public bool Recording;

        /// <summary>Ordered list of byte-level bus accesses recorded while <see cref="Recording"/> is true.</summary>
        public readonly List<BusAccess> Trace = new List<BusAccess>(16);

        /// <summary>A chip register that reacts to being read or written.</summary>
        /// <param name="address">Address of the access.</param>
        public delegate void Accessed(uint address);

        /// <summary>Called after every single-byte access.</summary>
        public Accessed? OnAccess;

        /// <summary>Write a contiguous byte sequence starting at <paramref name="address"/>. Used by test helpers to preload programs.</summary>
        public void Load(ushort address, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                Memory[(ushort)(address + i)] = bytes[i];
            }
        }

        // ── ISystemBus — memory ───────────────────────────────────────────────

        public byte ReadMemory(uint address)
        {
            byte v = Memory[address & 0xFFFF];
            if (Recording) Trace.Add(new BusAccess((ushort)(address & 0xFFFF), v, false));
            OnAccess?.Invoke(address);
            return v;
        }
        public void WriteMemory(uint address, byte value)
        {
            if (Recording) Trace.Add(new BusAccess((ushort)(address & 0xFFFF), value, true));
            Memory[address & 0xFFFF] = value;
            OnAccess?.Invoke(address);
        }
        public ushort ReadMemory16(uint address)
        {
            // Two byte-cycles: low byte first, then high — logged as two accesses.
            byte lo = Memory[address & 0xFFFF];
            if (Recording) Trace.Add(new BusAccess((ushort)(address & 0xFFFF), lo, false));
            byte hi = Memory[(address + 1) & 0xFFFF];
            if (Recording) Trace.Add(new BusAccess((ushort)((address + 1) & 0xFFFF), hi, false));
            return (ushort)(lo | (hi << 8));
        }
        public void WriteMemory16(uint address, ushort value)
        {
            byte lo = (byte)(value & 0xFF);
            if (Recording) Trace.Add(new BusAccess((ushort)(address & 0xFFFF), lo, true));
            Memory[address & 0xFFFF] = lo;
            byte hi = (byte)((value >> 8) & 0xFF);
            if (Recording) Trace.Add(new BusAccess((ushort)((address + 1) & 0xFFFF), hi, true));
            Memory[(address + 1) & 0xFFFF] = hi;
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

        // ── ISystemBus — IO ───────────────────────────────────────────────────
        // The 6502 has no IO instructions (memory-mapped IO only), so these return
        // neutral values and are never exercised by the test suite.

        public byte ReadIO(ushort port) => 0;
        public void WriteIO(ushort port, byte value) { }
        public ushort ReadIO16(ushort port) => 0;
        public void WriteIO16(ushort port, ushort value) { }
        public bool ReadIOWord(uint port, out ushort value) { value = 0; return false; }
        public bool WriteIOWord(uint port, ushort value) => false;
        public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }
        public IIODevice16? FindIODeviceByType(string deviceType) => null;
        public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();
        public string GetDeviceName(uint address) => "RAM";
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
        public void Reset() { Array.Clear(Memory); }
        public void SetAddressBusMask(int addressBits) { }
        public IMemoryStreamer? MemoryStreamer { get; set; }
        public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();
        public void SetEndian(Endian bigEndian) { }
        public Endian GetEndian() => Endian.LittleEndian;
        public void WriteMemory32W(uint pa, ushort value, bool isByte = false) { }
        public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;
    }

    /// <summary>
    /// Shared setup for unit tests that need a real <see cref="TestBus6502"/> behind
    /// the CPU. Each test gets a fresh zeroed bus and a reset CPU so there is no
    /// state bleed across tests.
    /// </summary>
    public abstract class Cpu6502TestFixture
    {
        /// <summary>Bus under test — 64 KB of flat RAM. Tests mutate <see cref="TestBus6502.Memory"/> directly to preload code and data.</summary>
        protected TestBus6502 Bus = null!;

        /// <summary>CPU under test. Fresh instance per test method.</summary>
        protected CpuMOS6502 Cpu = null!;

        /// <summary>CPU variant used by this fixture instance. Override to test CMOS 65C02 instead of NMOS.</summary>
        protected virtual CpuLevel6502 CpuLevel => CpuLevel6502.NMOS;

        /// <summary>Create the bus + CPU fresh for each test so state never leaks.</summary>
        [NUnit.Framework.SetUp]
        public void SetUp()
        {
            Bus = new TestBus6502();
            Cpu = new CpuMOS6502(Bus, CpuLevel);
            Cpu.Reset();
        }
    }
}
