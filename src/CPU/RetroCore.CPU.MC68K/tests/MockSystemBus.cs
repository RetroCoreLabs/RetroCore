// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Minimal mock system bus for unit testing.
    /// Backs memory with a flat byte array. Only implements the methods needed for CPU testing.
    /// </summary>
    public class MockSystemBus : ISystemBus
    {
        private readonly byte[] _memory;
        private readonly int _size;
        private Endian _endian = Endian.BigEndian; // 68K is big-endian

        public MockSystemBus(int size = 0x100000) // 1MB default
        {
            _size = size;
            _memory = new byte[size];
        }

        /// <summary>
        /// Direct access to backing memory for test setup.
        /// </summary>
        public byte[] Memory => _memory;

        /// <summary>Flat-memory mock — no per-space metadata.</summary>
        public IReadOnlyList<IMemorySpace>? MemorySpaces => null;

        // ===== Core memory operations =====

        public virtual byte ReadMemory(uint address)
        {
            return _memory[address % _size];
        }

        public virtual void WriteMemory(uint address, byte value)
        {
            _memory[address % _size] = value;
        }

        public virtual ushort ReadMemory16(uint address)
        {
            int addr = (int)(address % _size);
            return (ushort)((_memory[addr] << 8) | _memory[addr + 1]);
        }

        public virtual void WriteMemory16(uint address, ushort value)
        {
            int addr = (int)(address % _size);
            _memory[addr] = (byte)(value >> 8);
            _memory[addr + 1] = (byte)value;
        }

        public virtual uint ReadMemory32(uint address)
        {
            int addr = (int)(address % _size);
            return ((uint)_memory[addr] << 24) |
                   ((uint)_memory[addr + 1] << 16) |
                   ((uint)_memory[addr + 2] << 8) |
                   _memory[addr + 3];
        }

        public virtual void WriteMemory32(uint address, uint value)
        {
            int addr = (int)(address % _size);
            _memory[addr] = (byte)(value >> 24);
            _memory[addr + 1] = (byte)(value >> 16);
            _memory[addr + 2] = (byte)(value >> 8);
            _memory[addr + 3] = (byte)value;
        }

        // ===== Helper methods for test setup =====

        /// <summary>
        /// Write a 16-bit word at a specific address (big-endian).
        /// </summary>
        public void WriteWord(uint address, ushort value)
        {
            WriteMemory16(address, value);
        }

        /// <summary>
        /// Write a 32-bit long at a specific address (big-endian).
        /// </summary>
        public void WriteLong(uint address, uint value)
        {
            WriteMemory32(address, value);
        }

        // ===== Overloaded memory operations (required by interface) =====

        public byte ReadMemory(uint address, MemoryAccessType accessType) => ReadMemory(address);
        public void WriteMemory(uint address, byte value, MemoryAccessType accessType) => WriteMemory(address, value);
        public ushort ReadMemory16(uint address, MemoryAccessType accessType) => ReadMemory16(address);
        public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) => WriteMemory16(address, value);
        public uint ReadMemory32(uint address, MemoryAccessType accessType) => ReadMemory32(address);
        public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) => WriteMemory32(address, value);

        public byte ReadMemory(uint address, ReadFlags flags) => ReadMemory(address);
        public ushort ReadMemory16(uint address, ReadFlags flags) => ReadMemory16(address);
        public uint ReadMemory32(uint address, ReadFlags flags) => ReadMemory32(address);

        // ===== IO operations (not used by 68K) =====

        public byte ReadIO(ushort port) => 0;
        public void WriteIO(ushort port, byte value) { }
        public ushort ReadIO16(ushort port) => 0;
        public void WriteIO16(ushort port, ushort value) { }
        public bool ReadIOWord(uint port, out ushort value) { value = 0; return false; }
        public bool WriteIOWord(uint port, ushort value) => false;
        public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }
        public IIODevice16? FindIODeviceByType(string deviceType) => null;
        public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();

        // ===== Metadata =====

        public string GetDeviceName(uint address) => "MockMemory";
        public string GetIODeviceName(ushort port) => "";
        public bool IsROM(uint address) => false;
        public bool IsMemoryMapped => true;
        public ushort GetMemoryType(uint address) => 0;

        // ===== Device management =====

        public void AttachMemoryDevice(IMemoryDevice device) { }
        public void AttachIODevice(IIODevice device) { }
        public void DetachDevice(string deviceName) { }
        public void EnableIOPortLogging(bool enabled = true) { }

#pragma warning disable CS0067 // Events required by interface but unused in mock
        public event IOPortLogHandler? IOPortAccessed;
#pragma warning restore CS0067

        public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) { }

        public void InsertCartridge(ICartridge cartridge) { }
        public void RemoveCartridge() { }
        public ICartridge? CurrentCartridge => null;

        public void SetMemoryBank(string bankName, int bankNumber) { }
        public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;

#pragma warning disable CS0067 // Events required by interface but unused in mock
        public event MemoryAccessedHandler? MemoryAccessed;
        public event IOAccessedHandler? IOAccessed;
        public event CartridgeChangedHandler? CartridgeInserted;
        public event CartridgeChangedHandler? CartridgeRemoved;
#pragma warning restore CS0067

        public void Reset()
        {
            Array.Clear(_memory, 0, _memory.Length);
        }

        public void SetAddressBusMask(int addressBits) { }

        public IMemoryStreamer? MemoryStreamer { get; set; }

        public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();

        public void SetEndian(Endian endian) { _endian = endian; }
        public Endian GetEndian() => _endian;

        public void WriteMemory32W(uint pa, ushort value, bool isByte = false) => WriteMemory16(pa, value);
        public ushort ReadMemory32W(uint pa, bool isByte = false) => ReadMemory16(pa);
    }
}
