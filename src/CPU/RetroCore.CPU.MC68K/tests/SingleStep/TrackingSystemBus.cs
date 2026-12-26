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

namespace RetroCore.CPU.MC68K.Tests.SingleStep
{
    /// <summary>
    /// System bus mock that tracks memory writes during instruction execution.
    /// Used by the single-step test harness to capture what bytes changed.
    /// </summary>
    public class TrackingSystemBus : ISystemBus
    {
        private readonly byte[] _memory;
        private readonly int _size;
        private readonly Dictionary<uint, byte> _writes;
        private bool _trackingEnabled;

        public TrackingSystemBus(int size = 0x100000) // 1MB default
        {
            _size = size;
            _memory = new byte[size];
            _writes = new Dictionary<uint, byte>();
            _trackingEnabled = false;
        }

        public byte[] Memory => _memory;

        /// <summary>Flat-memory tracking bus — no per-space metadata.</summary>
        public IReadOnlyList<IMemorySpace>? MemorySpaces => null;

        /// <summary>
        /// Enable write tracking. Call after initial state setup.
        /// </summary>
        public void EnableTracking()
        {
            _trackingEnabled = true;
        }

        /// <summary>
        /// Clear tracked writes. Call after initial state setup, before execution.
        /// </summary>
        public void ClearTracking()
        {
            _writes.Clear();
        }

        /// <summary>
        /// Get all memory bytes written during tracked execution.
        /// Returns list of [address, value] pairs.
        /// </summary>
        public List<List<uint>> GetTrackedWrites()
        {
            var result = new List<List<uint>>(_writes.Count);
            foreach (var kvp in _writes)
            {
                var entry = new List<uint>(2) { kvp.Key, kvp.Value };
                result.Add(entry);
            }
            return result;
        }

        /// <summary>
        /// Reset memory and tracking state.
        /// </summary>
        public void FullReset()
        {
            Array.Clear(_memory, 0, _memory.Length);
            _writes.Clear();
            _trackingEnabled = false;
        }

        // ===== Core memory operations =====

        public byte ReadMemory(uint address)
        {
            return _memory[address % _size];
        }

        public void WriteMemory(uint address, byte value)
        {
            uint addr = address % (uint)_size;
            _memory[addr] = value;
            if (_trackingEnabled)
            {
                _writes[addr] = value;
            }
        }

        public ushort ReadMemory16(uint address)
        {
            int addr = (int)(address % _size);
            return (ushort)((_memory[addr] << 8) | _memory[addr + 1]);
        }

        public void WriteMemory16(uint address, ushort value)
        {
            uint baseAddr = address % (uint)_size;
            _memory[baseAddr] = (byte)(value >> 8);
            _memory[baseAddr + 1] = (byte)value;
            if (_trackingEnabled)
            {
                _writes[baseAddr] = (byte)(value >> 8);
                _writes[baseAddr + 1] = (byte)value;
            }
        }

        public uint ReadMemory32(uint address)
        {
            int addr = (int)(address % _size);
            return ((uint)_memory[addr] << 24) |
                   ((uint)_memory[addr + 1] << 16) |
                   ((uint)_memory[addr + 2] << 8) |
                   _memory[addr + 3];
        }

        public void WriteMemory32(uint address, uint value)
        {
            uint baseAddr = address % (uint)_size;
            _memory[baseAddr] = (byte)(value >> 24);
            _memory[baseAddr + 1] = (byte)(value >> 16);
            _memory[baseAddr + 2] = (byte)(value >> 8);
            _memory[baseAddr + 3] = (byte)value;
            if (_trackingEnabled)
            {
                _writes[baseAddr] = (byte)(value >> 24);
                _writes[baseAddr + 1] = (byte)(value >> 16);
                _writes[baseAddr + 2] = (byte)(value >> 8);
                _writes[baseAddr + 3] = (byte)value;
            }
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

        public string GetDeviceName(uint address) => "TrackingMemory";
        public string GetIODeviceName(ushort port) => "";
        public bool IsROM(uint address) => false;
        public bool IsMemoryMapped => true;
        public ushort GetMemoryType(uint address) => 0;

        // ===== Device management =====

        public void AttachMemoryDevice(IMemoryDevice device) { }
        public void AttachIODevice(IIODevice device) { }
        public void DetachDevice(string deviceName) { }
        public void EnableIOPortLogging(bool enabled = true) { }

#pragma warning disable CS0067
        public event IOPortLogHandler? IOPortAccessed;
#pragma warning restore CS0067

        public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) { }

        public void InsertCartridge(ICartridge cartridge) { }
        public void RemoveCartridge() { }
        public ICartridge? CurrentCartridge => null;

        public void SetMemoryBank(string bankName, int bankNumber) { }
        public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;

#pragma warning disable CS0067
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

        public void SetEndian(Endian endian) { }
        public Endian GetEndian() => Endian.BigEndian;

        public void WriteMemory32W(uint pa, ushort value, bool isByte = false) => WriteMemory16(pa, value);
        public ushort ReadMemory32W(uint pa, bool isByte = false) => ReadMemory16(pa);
    }
}
