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

namespace RetroCore.Debugger.Dap.Server.Tests.Fakes
{
    /// <summary>
    /// Test <see cref="ISystemBus"/> with a real 64 KB byte-array backing so
    /// <c>readMemory</c>/<c>writeMemory</c>/<c>disassemble</c> handlers can be
    /// exercised end-to-end. Raises <see cref="MemoryAccessed"/> on every
    /// access so watchpoint flow can be tested.
    /// </summary>
    public sealed class MockMemoryBus : ISystemBus
    {
        private readonly byte[] _mem = new byte[0x10000];

        /// <summary>Settable per-test stub for <see cref="ISystemBus.MemorySpaces"/>. Default null = flat-memory bus; set to a list of <see cref="RetroCore.Abstractions.IMemorySpace"/> to simulate an MMU machine. Used by the DAP "Memory Spaces" scope tests.</summary>
        public IReadOnlyList<RetroCore.Abstractions.IMemorySpace>? MemorySpacesStub { get; set; }

        /// <inheritdoc/>
        IReadOnlyList<RetroCore.Abstractions.IMemorySpace>? ISystemBus.MemorySpaces => MemorySpacesStub;

        /// <summary>The memory regions the bus tells about. Empty unless a test fills it.</summary>
        public List<RetroCore.Abstractions.MemoryRegionInfo> MemoryRegionsStub { get; } = new List<RetroCore.Abstractions.MemoryRegionInfo>();

        /// <inheritdoc/>
        public IReadOnlyList<RetroCore.Abstractions.MemoryRegionInfo> GetMemoryRegions() => MemoryRegionsStub;

        /// <summary>Write a contiguous block starting at <paramref name="address"/> — used by test setup.</summary>
        public void Load(uint address, byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            for (int i = 0; i < bytes.Length; i++) _mem[(address + (uint)i) & 0xFFFF] = bytes[i];
        }

        /// <summary>True while anything listens to <see cref="MemoryAccessed"/> (for test assertions).</summary>
        public bool HasMemoryListeners => MemoryAccessed != null;

        /// <summary>Direct snapshot of backing store (for test assertions).</summary>
        public byte Peek(uint address) => _mem[address & 0xFFFF];

        // ── ISystemBus ────────────────────────────────────────────────────
        /// <inheritdoc/>
        public byte ReadMemory(uint address)
        {
            byte v = _mem[address & 0xFFFF];
            MemoryAccessed?.Invoke(address, 0, v, false, "MockMemoryBus", MemoryAccessType.Read);
            return v;
        }

        /// <inheritdoc/>
        public void WriteMemory(uint address, byte value)
        {
            _mem[address & 0xFFFF] = value;
            MemoryAccessed?.Invoke(address, 0, value, true, "MockMemoryBus", MemoryAccessType.Write);
        }

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address) => (ushort)(ReadMemory(address) | (ReadMemory(address + 1) << 8));
        /// <inheritdoc/>
        public void WriteMemory16(uint address, ushort value)
        {
            WriteMemory(address, (byte)value);
            WriteMemory(address + 1, (byte)(value >> 8));
        }
        /// <inheritdoc/>
        public uint ReadMemory32(uint address) => ReadMemory16(address) | ((uint)ReadMemory16(address + 2) << 16);
        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value)
        {
            WriteMemory16(address, (ushort)value);
            WriteMemory16(address + 2, (ushort)(value >> 16));
        }

        /// <inheritdoc/>
        public byte ReadMemory(uint address, MemoryAccessType accessType)
        {
            byte v = _mem[address & 0xFFFF];
            MemoryAccessed?.Invoke(address, 0, v, false, "MockMemoryBus", accessType);
            return v;
        }
        /// <inheritdoc/>
        public void WriteMemory(uint address, byte value, MemoryAccessType accessType)
        {
            _mem[address & 0xFFFF] = value;
            MemoryAccessed?.Invoke(address, 0, value, true, "MockMemoryBus", accessType);
        }
        /// <inheritdoc/>
        public ushort ReadMemory16(uint address, MemoryAccessType accessType) => (ushort)(ReadMemory(address, accessType) | (ReadMemory(address + 1, accessType) << 8));
        /// <inheritdoc/>
        public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) { WriteMemory(address, (byte)value, accessType); WriteMemory(address + 1, (byte)(value >> 8), accessType); }
        /// <inheritdoc/>
        public uint ReadMemory32(uint address, MemoryAccessType accessType) => ReadMemory16(address, accessType) | ((uint)ReadMemory16(address + 2, accessType) << 16);
        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) { WriteMemory16(address, (ushort)value, accessType); WriteMemory16(address + 2, (ushort)(value >> 16), accessType); }
        /// <inheritdoc/>
        public byte ReadMemory(uint address, ReadFlags flags) => ReadMemory(address);
        /// <inheritdoc/>
        public ushort ReadMemory16(uint address, ReadFlags flags) => ReadMemory16(address);
        /// <inheritdoc/>
        public uint ReadMemory32(uint address, ReadFlags flags) => ReadMemory32(address);

        /// <summary>What a read of any I/O port gives (for tests of break points on I/O ports).</summary>
        public byte IoReadValue { get; set; }

        /// <summary>True while anything listens to <see cref="IOAccessed"/> (for test assertions).</summary>
        public bool HasIoListeners => IOAccessed != null;

        /// <inheritdoc/>
        public byte ReadIO(ushort port)
        {
            // Told after the read, with the value, as the real bus does.
            IOAccessed?.Invoke(port, IoReadValue, false, "MockMemoryBus");
            return IoReadValue;
        }

        /// <inheritdoc/>
        public void WriteIO(ushort port, byte value)
        {
            IOAccessed?.Invoke(port, value, true, "MockMemoryBus");
        }
        /// <inheritdoc/>
        public ushort ReadIO16(ushort port) => 0;
        /// <inheritdoc/>
        public void WriteIO16(ushort port, ushort value) { }
        /// <inheritdoc/>
        public bool ReadIOWord(uint port, out ushort value) { value = 0; return false; }
        /// <inheritdoc/>
        public bool WriteIOWord(uint port, ushort value) => false;
        /// <inheritdoc/>
        public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }
        /// <inheritdoc/>
        public IIODevice16? FindIODeviceByType(string deviceType) => null;
        /// <inheritdoc/>
        public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();
        /// <inheritdoc/>
        public string GetDeviceName(uint address) => "MockMemoryBus";
        /// <inheritdoc/>
        public string GetIODeviceName(ushort port) => "";
        /// <inheritdoc/>
        public bool IsROM(uint address) => false;
        /// <inheritdoc/>
        public bool IsMemoryMapped => true;
        /// <inheritdoc/>
        public ushort GetMemoryType(uint address) => 0;
        /// <inheritdoc/>
        public void AttachMemoryDevice(IMemoryDevice device) { }
        /// <inheritdoc/>
        public void AttachIODevice(IIODevice device) { }
        /// <inheritdoc/>
        public void DetachDevice(string deviceName) { }
        /// <inheritdoc/>
        public void EnableIOPortLogging(bool enabled = true) { }
#pragma warning disable CS0067
        /// <inheritdoc/>
        public event IOPortLogHandler? IOPortAccessed;
        /// <inheritdoc/>
        public event MemoryAccessedHandler? MemoryAccessed;
        /// <inheritdoc/>
        public event IOAccessedHandler? IOAccessed;
        /// <inheritdoc/>
        public event CartridgeChangedHandler? CartridgeInserted;
        /// <inheritdoc/>
        public event CartridgeChangedHandler? CartridgeRemoved;
#pragma warning restore CS0067
        /// <inheritdoc/>
        public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) { }
        /// <inheritdoc/>
        public void InsertCartridge(ICartridge cartridge) { }
        /// <inheritdoc/>
        public void RemoveCartridge() { }
        /// <inheritdoc/>
        public ICartridge? CurrentCartridge => null;
        /// <inheritdoc/>
        public void SetMemoryBank(string bankName, int bankNumber) { }
        /// <inheritdoc/>
        public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;
        /// <inheritdoc/>
        public void Reset() { Array.Clear(_mem); }
        /// <inheritdoc/>
        public void SetAddressBusMask(int addressBits) { }
        /// <inheritdoc/>
        public IMemoryStreamer? MemoryStreamer { get; set; }
        /// <inheritdoc/>
        public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();
        /// <inheritdoc/>
        public void SetEndian(Endian bigEndian) { }
        /// <inheritdoc/>
        public Endian GetEndian() => Endian.LittleEndian;
        /// <inheritdoc/>
        public void WriteMemory32W(uint pa, ushort value, bool isByte = false) { }
        /// <inheritdoc/>
        public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;
    }
}
