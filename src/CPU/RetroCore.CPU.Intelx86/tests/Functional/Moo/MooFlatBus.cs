//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Flat-memory bus shared by the 80286, 80386 and 8088 conformance harnesses.
//
// The 8088 harness makes it 1 MB, so an address past the end wraps to 0 as on
// the chip. The default size is for the 80286 and 80386. The 80286 has a
// 24-bit address bus and does NOT wrap real-mode physical addresses at the
// 1 MB boundary the way the 8088 does — so the default backing store is 16 MB
// (0x1000000). A real-mode CS:IP maxes out at 0xFFFF0 + 0xFFFF = 0x10FFEF,
// well under 16 MB, so the modulo wrap below is only a defensive backstop and
// never fires for a valid test vector.
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;

namespace RetroCore.CPU.Intelx86.Tests.Functional.Moo
{
    /// <summary>
    /// Flat, I/O-inert <see cref="ISystemBus"/> used by the 80286, 80386 and
    /// 8088 conformance harnesses. Exposes a public <see cref="Memory"/> array so the harness
    /// can load a test's initial RAM and read back the final RAM directly.
    /// IN / OUT return idle values and never signal, keeping the conformance
    /// run free of port-device side effects.
    /// </summary>
    public sealed class MooFlatBus : ISystemBus
    {
        /// <summary>Default backing-store size — 16 MB, covering the 80286's 24-bit physical space.</summary>
        public const int DefaultSize = 0x0100_0000;

        private Endian _endian = Endian.LittleEndian;

        // Dirty-cell tracking so the bus can be reused across millions of tests
        // without zeroing the whole 16 MB store each time. Every write records
        // its index; ResetDirty zeros exactly those cells and clears the list.
        private readonly List<uint> _dirty = new List<uint>(64);

        /// <summary>Flat physical memory backing the bus. Indexed modulo its length.</summary>
        public byte[] Memory;

        /// <summary>
        /// Construct a flat bus with a backing store of <paramref name="size"/> bytes.
        /// </summary>
        /// <param name="size">Backing-store size in bytes; defaults to <see cref="DefaultSize"/>.</param>
        public MooFlatBus(int size = DefaultSize)
        {
            Memory = new byte[size];
        }

        /// <summary>
        /// Zero every cell written since the last reset and clear the dirty
        /// list, returning the bus to all-zero without a full-array clear.
        /// </summary>
        public void ResetDirty()
        {
            for (int i = 0; i < _dirty.Count; i++)
            {
                Memory[_dirty[i]] = 0;
            }
            _dirty.Clear();
        }

        /// <summary>
        /// Load an initial-RAM cell, recording it as dirty so the next
        /// <see cref="ResetDirty"/> zeros it. Used by the harness to install a
        /// test's initial memory.
        /// </summary>
        /// <param name="address">Linear address (masked into the backing store).</param>
        /// <param name="value">Byte to store.</param>
        public void LoadCell(uint address, byte value)
        {
            uint idx = address % (uint)Memory.Length;
            Memory[idx] = value;
            _dirty.Add(idx);
        }

        /// <inheritdoc/>
        public IReadOnlyList<IMemorySpace>? MemorySpaces => null;

        /// <inheritdoc/>
        public bool IsMemoryMapped => true;

        /// <inheritdoc/>
        public ICartridge? CurrentCartridge => null;

        /// <inheritdoc/>
        public IMemoryStreamer? MemoryStreamer { get; set; }

        /// <inheritdoc/>
        public byte ReadMemory(uint address) => Memory[address % (uint)Memory.Length];

        /// <inheritdoc/>
        public void WriteMemory(uint address, byte value)
        {
            uint idx = address % (uint)Memory.Length;
            Memory[idx] = value;
            _dirty.Add(idx);
        }

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address)
        {
            int len = Memory.Length;
            int a = (int)(address % (uint)len);
            int b = (int)((address + 1) % (uint)len);
            return (ushort)(Memory[a] | (Memory[b] << 8));
        }

        /// <inheritdoc/>
        public void WriteMemory16(uint address, ushort value)
        {
            int len = Memory.Length;
            int a = (int)(address % (uint)len);
            int b = (int)((address + 1) % (uint)len);
            Memory[a] = (byte)value;
            Memory[b] = (byte)(value >> 8);
            _dirty.Add((uint)a);
            _dirty.Add((uint)b);
        }

        /// <inheritdoc/>
        public uint ReadMemory32(uint address)
        {
            int len = Memory.Length;
            int a = (int)(address % (uint)len);
            int b = (int)((address + 1) % (uint)len);
            int c = (int)((address + 2) % (uint)len);
            int d = (int)((address + 3) % (uint)len);
            return Memory[a] | ((uint)Memory[b] << 8) |
                   ((uint)Memory[c] << 16) | ((uint)Memory[d] << 24);
        }

        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value)
        {
            int len = Memory.Length;
            int a = (int)(address % (uint)len);
            int b = (int)((address + 1) % (uint)len);
            int c = (int)((address + 2) % (uint)len);
            int d = (int)((address + 3) % (uint)len);
            Memory[a] = (byte)value;
            Memory[b] = (byte)(value >> 8);
            Memory[c] = (byte)(value >> 16);
            Memory[d] = (byte)(value >> 24);
            _dirty.Add((uint)a);
            _dirty.Add((uint)b);
            _dirty.Add((uint)c);
            _dirty.Add((uint)d);
        }

        /// <inheritdoc/>
        public byte ReadMemory(uint address, MemoryAccessType accessType) => ReadMemory(address);
        /// <inheritdoc/>
        public void WriteMemory(uint address, byte value, MemoryAccessType accessType) => WriteMemory(address, value);
        /// <inheritdoc/>
        public ushort ReadMemory16(uint address, MemoryAccessType accessType) => ReadMemory16(address);
        /// <inheritdoc/>
        public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) => WriteMemory16(address, value);
        /// <inheritdoc/>
        public uint ReadMemory32(uint address, MemoryAccessType accessType) => ReadMemory32(address);
        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) => WriteMemory32(address, value);
        /// <inheritdoc/>
        public byte ReadMemory(uint address, ReadFlags flags) => ReadMemory(address);
        /// <inheritdoc/>
        public ushort ReadMemory16(uint address, ReadFlags flags) => ReadMemory16(address);
        /// <inheritdoc/>
        public uint ReadMemory32(uint address, ReadFlags flags) => ReadMemory32(address);

        /// <inheritdoc/>
        public byte ReadIO(ushort port) => 0xFF;
        /// <inheritdoc/>
        public void WriteIO(ushort port, byte value) { }
        /// <inheritdoc/>
        public ushort ReadIO16(ushort port) => 0xFFFF;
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
        public string GetDeviceName(uint address) => "MooHarness";
        /// <inheritdoc/>
        public string GetIODeviceName(ushort port) => "";
        /// <inheritdoc/>
        public bool IsROM(uint address) => false;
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

#pragma warning disable CS0067 // Events are part of the ISystemBus surface but unused by the inert harness bus.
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
        public void SetMemoryBank(string bankName, int bankNumber) { }
        /// <inheritdoc/>
        public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;
        /// <inheritdoc/>
        public void Reset() => Array.Clear(Memory, 0, Memory.Length);
        /// <inheritdoc/>
        public void SetAddressBusMask(int addressBits) { }
        /// <inheritdoc/>
        public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();
        /// <inheritdoc/>
        public void SetEndian(Endian endian) { _endian = endian; }
        /// <inheritdoc/>
        public Endian GetEndian() => _endian;
        /// <inheritdoc/>
        public void WriteMemory32W(uint pa, ushort value, bool isByte = false) => WriteMemory16(pa, value);
        /// <inheritdoc/>
        public ushort ReadMemory32W(uint pa, bool isByte = false) => ReadMemory16(pa);
    }
}
