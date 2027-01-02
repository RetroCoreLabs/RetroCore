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

namespace RetroCore.CPU.Intelx86.Tests
{
    /// <summary>
    /// Minimal flat 1 MB <see cref="ISystemBus"/> for the Intel 8086 unit
    /// tests. Little-endian byte order matches 8086 silicon. The byte buffer
    /// is exposed via <see cref="Memory"/> for direct test setup; I/O reads
    /// return <see cref="DefaultIOReadValue"/> (so tests can simulate
    /// powered-down peripheral lines) and writes increment
    /// <see cref="LastWritePort"/> for trace.
    /// </summary>
    public sealed class TestBus : ISystemBus
    {
        private readonly byte[] _memory;
        private readonly int _size;
        private Endian _endian = Endian.LittleEndian;

        public IReadOnlyList<IMemorySpace>? MemorySpaces => null;

        /// <summary>Construct a flat memory of <paramref name="size"/> bytes (default 1 MB — the full 8086 address space).</summary>
        public TestBus(int size = 0x100000)
        {
            _size = size;
            _memory = new byte[size];
        }

        /// <summary>Direct byte-buffer access for tests that want to splat code / data into memory without going through ReadMemory / WriteMemory.</summary>
        public byte[] Memory => _memory;

        /// <summary>Value returned by IN / port reads when no peripheral is attached. Default 0xFF mirrors a tri-stated bus.</summary>
        public byte DefaultIOReadValue = 0xFF;

        /// <summary>Last port the test bus saw an OUT to — useful for assertion in IO-port tests.</summary>
        public ushort LastWritePort;

        /// <summary>Last byte the test bus saw written via OUT.</summary>
        public byte LastWriteByte;

        // ── Core memory operations ──────────────────────────────────────

        public byte ReadMemory(uint address) => _memory[address % _size];
        public void WriteMemory(uint address, byte value) => _memory[address % _size] = value;

        // A 16-bit or 32-bit access is made of the byte accesses, so each byte wraps at the end of the
        // memory on its own and an access on the last bytes continues at address 0.
        public ushort ReadMemory16(uint address)
        {
            // Little-endian on 8086: low byte at lower address.
            return (ushort)(ReadMemory(address) | (ReadMemory(address + 1) << 8));
        }

        public void WriteMemory16(uint address, ushort value)
        {
            WriteMemory(address, (byte)value);
            WriteMemory(address + 1, (byte)(value >> 8));
        }

        public uint ReadMemory32(uint address)
        {
            return ReadMemory(address) |
                   ((uint)ReadMemory(address + 1) << 8) |
                   ((uint)ReadMemory(address + 2) << 16) |
                   ((uint)ReadMemory(address + 3) << 24);
        }

        public void WriteMemory32(uint address, uint value)
        {
            WriteMemory(address, (byte)value);
            WriteMemory(address + 1, (byte)(value >> 8));
            WriteMemory(address + 2, (byte)(value >> 16));
            WriteMemory(address + 3, (byte)(value >> 24));
        }

        // ── Overloaded memory operations (interface requirement) ────────

        public byte ReadMemory(uint address, MemoryAccessType accessType) => ReadMemory(address);
        public void WriteMemory(uint address, byte value, MemoryAccessType accessType) => WriteMemory(address, value);
        public ushort ReadMemory16(uint address, MemoryAccessType accessType) => ReadMemory16(address);
        public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) => WriteMemory16(address, value);
        public uint ReadMemory32(uint address, MemoryAccessType accessType) => ReadMemory32(address);
        public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) => WriteMemory32(address, value);

        public byte ReadMemory(uint address, ReadFlags flags) => ReadMemory(address);
        public ushort ReadMemory16(uint address, ReadFlags flags) => ReadMemory16(address);
        public uint ReadMemory32(uint address, ReadFlags flags) => ReadMemory32(address);

        // ── I/O port operations ─────────────────────────────────────────

        public byte ReadIO(ushort port) => DefaultIOReadValue;
        public void WriteIO(ushort port, byte value)
        {
            LastWritePort = port;
            LastWriteByte = value;
        }
        public ushort ReadIO16(ushort port) => (ushort)((DefaultIOReadValue << 8) | DefaultIOReadValue);
        public void WriteIO16(ushort port, ushort value)
        {
            LastWritePort = port;
            LastWriteByte = (byte)value;
        }
        public bool ReadIOWord(uint port, out ushort value) { value = 0; return false; }
        public bool WriteIOWord(uint port, ushort value) => false;
        public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }
        public IIODevice16? FindIODeviceByType(string deviceType) => null;
        public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();

        // ── Metadata ────────────────────────────────────────────────────

        public string GetDeviceName(uint address) => "TestMemory";
        public string GetIODeviceName(ushort port) => "";
        public bool IsROM(uint address) => false;
        public bool IsMemoryMapped => true;
        public ushort GetMemoryType(uint address) => 0;

        // ── Device management ───────────────────────────────────────────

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

        public void Reset() => Array.Clear(_memory, 0, _memory.Length);
        public void SetAddressBusMask(int addressBits) { }
        public IMemoryStreamer? MemoryStreamer { get; set; }
        public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();
        public void SetEndian(Endian endian) { _endian = endian; }
        public Endian GetEndian() => _endian;
        public void WriteMemory32W(uint pa, ushort value, bool isByte = false) => WriteMemory16(pa, value);
        public ushort ReadMemory32W(uint pa, bool isByte = false) => ReadMemory16(pa);
    }
}
