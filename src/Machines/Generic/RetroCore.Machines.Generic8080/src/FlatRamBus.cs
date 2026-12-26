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

namespace RetroCore.Machines.Generic8080
{
    /// <summary>
    /// Minimal <see cref="ISystemBus"/> implementation: flat 64 KB of RAM plus a
    /// 256-byte IO port space. Intended as the bus used by
    /// <see cref="Generic8080Machine"/> for complete-stack validation — loads a
    /// binary into <see cref="Memory"/>, lets the CPU fetch / read / write
    /// directly, and exposes <see cref="OnIOWrite"/> / <see cref="OnIORead"/>
    /// delegates so test code can mock peripheral IO.
    ///
    /// <para>Not intended for real machine emulation. A production machine
    /// (e.g., CP/M, Altair 8800) overrides <see cref="ISystemBus"/> with a
    /// properly laid-out memory map (RAM + ROM + memory-mapped devices) and
    /// routes IO to real peripheral chips.</para>
    /// </summary>
    public sealed class FlatRamBus : ISystemBus
    {
        /// <summary>Delegate invoked when the CPU writes to an IO port.</summary>
        /// <param name="port">Port number (0–255).</param>
        /// <param name="value">Byte the CPU wrote.</param>
        public delegate void IOWriteCallback(byte port, byte value);

        /// <summary>Delegate invoked when the CPU reads from an IO port.</summary>
        /// <param name="port">Port number (0–255).</param>
        /// <returns>Byte the CPU should see on the data bus.</returns>
        public delegate byte IOReadCallback(byte port);

        /// <summary>Raised on every CPU OUT instruction. Leave null to ignore IO writes (they go to the IO scratch buffer).</summary>
        public IOWriteCallback? OnIOWrite;

        /// <summary>Raised on every CPU IN instruction. Returns 0 when null.</summary>
        public IOReadCallback? OnIORead;

        /// <summary>64 KB of flat RAM. Test code loads binaries here before running the machine.</summary>
        public readonly byte[] Memory = new byte[0x10000];

        /// <summary>256 bytes of IO port scratch — last value written to each port. Read-back path when <see cref="OnIORead"/> is null.</summary>
        public readonly byte[] IOPorts = new byte[0x100];

        /// <summary>Emitted on every memory access for watchpoint support. Subscribed by the debugger attachment path.</summary>
        public event MemoryAccessedHandler? MemoryAccessed;

#pragma warning disable CS0067
        /// <summary>Unused — required by the interface but the flat bus does not log IO port accesses.</summary>
        public event IOPortLogHandler? IOPortAccessed;
        /// <summary>Unused — required by the interface but the flat bus does not raise IO events.</summary>
        public event IOAccessedHandler? IOAccessed;
        /// <summary>Unused — cartridges not modelled on the Generic8080 machine.</summary>
        public event CartridgeChangedHandler? CartridgeInserted;
        /// <summary>Unused — cartridges not modelled on the Generic8080 machine.</summary>
        public event CartridgeChangedHandler? CartridgeRemoved;
#pragma warning restore CS0067

        /// <summary>Read one byte of memory at <paramref name="address"/> (address wraps at 64K).</summary>
        public byte ReadMemory(uint address)
        {
            byte value = Memory[address & 0xFFFF];
            MemoryAccessed?.Invoke(address & 0xFFFFu, space: 0, value, isWrite: false, deviceName: "ram", MemoryAccessType.Read);
            return value;
        }

        /// <summary>Write one byte of memory at <paramref name="address"/>.</summary>
        public void WriteMemory(uint address, byte value)
        {
            Memory[address & 0xFFFF] = value;
            MemoryAccessed?.Invoke(address & 0xFFFFu, space: 0, value, isWrite: true, deviceName: "ram", MemoryAccessType.Write);
        }

        /// <summary>Read a 16-bit word at <paramref name="address"/> (little-endian, matches 8080 silicon).</summary>
        public ushort ReadMemory16(uint address)
        {
            byte lo = Memory[address & 0xFFFF];
            byte hi = Memory[(address + 1) & 0xFFFF];
            return (ushort)((hi << 8) | lo);
        }

        /// <summary>Write a 16-bit word at <paramref name="address"/> (little-endian).</summary>
        public void WriteMemory16(uint address, ushort value)
        {
            Memory[address & 0xFFFF] = (byte)(value & 0xFF);
            Memory[(address + 1) & 0xFFFF] = (byte)(value >> 8);
        }

        /// <summary>32-bit reads are not meaningful on an 8080 — always returns 0.</summary>
        public uint ReadMemory32(uint address) => 0;

        /// <summary>32-bit writes are not meaningful on an 8080 — no-op.</summary>
        public void WriteMemory32(uint address, uint value) { }

        /// <summary>Read with an access-type tag — same bytes as <see cref="ReadMemory(uint)"/>, tag passed through to watchpoint handlers.</summary>
        public byte ReadMemory(uint address, MemoryAccessType accessType)
        {
            byte value = Memory[address & 0xFFFF];
            MemoryAccessed?.Invoke(address & 0xFFFFu, space: 0, value, isWrite: false, deviceName: "ram", accessType);
            return value;
        }

        /// <summary>Write with an access-type tag — same bytes as <see cref="WriteMemory(uint, byte)"/>, tag passed through to watchpoint handlers.</summary>
        public void WriteMemory(uint address, byte value, MemoryAccessType accessType)
        {
            Memory[address & 0xFFFF] = value;
            MemoryAccessed?.Invoke(address & 0xFFFFu, space: 0, value, isWrite: true, deviceName: "ram", accessType);
        }

        /// <summary>Read a word with access-type tag — same bytes as <see cref="ReadMemory16(uint)"/>.</summary>
        public ushort ReadMemory16(uint address, MemoryAccessType accessType) => ReadMemory16(address);

        /// <summary>Write a word with access-type tag — same bytes as <see cref="WriteMemory16(uint, ushort)"/>.</summary>
        public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) => WriteMemory16(address, value);

        /// <summary>32-bit read with tag — always 0 on an 8080.</summary>
        public uint ReadMemory32(uint address, MemoryAccessType accessType) => 0;

        /// <summary>32-bit write with tag — no-op on an 8080.</summary>
        public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) { }

        /// <summary>Read a byte using <see cref="ReadFlags"/> — same semantics as the tagless overload on this bus.</summary>
        public byte ReadMemory(uint address, ReadFlags flags) => Memory[address & 0xFFFF];

        /// <summary>Read a word using <see cref="ReadFlags"/> — same semantics as the tagless overload on this bus.</summary>
        public ushort ReadMemory16(uint address, ReadFlags flags) => ReadMemory16(address);

        /// <summary>32-bit read with flags — always 0 on an 8080.</summary>
        public uint ReadMemory32(uint address, ReadFlags flags) => 0;

        /// <summary>Read from an IO port — invokes <see cref="OnIORead"/> if set, otherwise returns the last value written to that port.</summary>
        public byte ReadIO(ushort port)
        {
            byte p = (byte)(port & 0xFF);
            if (OnIORead != null)
            {
                byte v = OnIORead(p);
                IOPorts[p] = v;
                return v;
            }
            return IOPorts[p];
        }

        /// <summary>Write to an IO port — stores the byte into <see cref="IOPorts"/> and invokes <see cref="OnIOWrite"/> when attached.</summary>
        public void WriteIO(ushort port, byte value)
        {
            byte p = (byte)(port & 0xFF);
            IOPorts[p] = value;
            OnIOWrite?.Invoke(p, value);
        }

        /// <summary>16-bit IO read — not used on an 8080 (which has only 256 IO ports), always returns 0.</summary>
        public ushort ReadIO16(ushort port) => 0;

        /// <summary>16-bit IO write — not used on an 8080, no-op.</summary>
        public void WriteIO16(ushort port, ushort value) { }

        /// <summary>16-bit IO word read — not used on an 8080, returns false and zero.</summary>
        public bool ReadIOWord(uint port, out ushort value) { value = 0; return false; }

        /// <summary>16-bit IO word write — not used on an 8080, returns false.</summary>
        public bool WriteIOWord(uint port, ushort value) => false;

        /// <summary>16-bit IO device attach — the Generic8080 machine does not use 16-bit IO devices.</summary>
        public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }

        /// <summary>16-bit IO device lookup — returns null on this bus.</summary>
        public IIODevice16? FindIODeviceByType(string deviceType) => null;

        /// <summary>List attached 16-bit IO devices — always empty on the Generic8080 bus.</summary>
        public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();

        /// <summary>Device name for a memory address — flat bus reports "ram".</summary>
        public string GetDeviceName(uint address) => "ram";

        /// <summary>Device name for an IO port — flat bus reports "io".</summary>
        public string GetIODeviceName(ushort port) => "io";

        /// <summary>ROM detection — the flat bus has no ROM.</summary>
        public bool IsROM(uint address) => false;

        /// <summary>True — the flat bus is memory-mapped.</summary>
        public bool IsMemoryMapped => true;

        /// <summary>Memory type tag — flat bus returns 0 (no typing).</summary>
        public ushort GetMemoryType(uint address) => 0;

        /// <summary>Attach a memory device — the Generic8080 bus does not model per-device memory.</summary>
        public void AttachMemoryDevice(IMemoryDevice device) { }

        /// <summary>Attach an IO device — the Generic8080 bus does not model per-device IO.</summary>
        public void AttachIODevice(IIODevice device) { }

        /// <summary>Detach a device by name — no-op on the Generic8080 bus.</summary>
        public void DetachDevice(string deviceName) { }

        /// <summary>IO port logging toggle — no-op on the Generic8080 bus.</summary>
        public void EnableIOPortLogging(bool enabled = true) { }

        /// <summary>Attach a graphic chip — the Generic8080 machine does not model video.</summary>
        public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) { }

        /// <summary>Insert a cartridge — the Generic8080 machine does not model cartridges.</summary>
        public void InsertCartridge(ICartridge cartridge) { }

        /// <summary>Remove a cartridge — no-op on the Generic8080 bus.</summary>
        public void RemoveCartridge() { }

        /// <summary>No cartridge is ever inserted on the Generic8080 bus.</summary>
        public ICartridge? CurrentCartridge => null;

        /// <summary>Memory banking toggle — the flat bus is unbanked, no-op.</summary>
        public void SetMemoryBank(string bankName, int bankNumber) { }

        /// <summary>Memory view creation — the Generic8080 bus does not support views, returns null.</summary>
        public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;

        /// <summary>Reset — clears RAM and IO port buffers to zero.</summary>
        public void Reset()
        {
            Array.Clear(Memory, 0, Memory.Length);
            Array.Clear(IOPorts, 0, IOPorts.Length);
        }

        /// <summary>Address-bus mask — fixed to 16 bits on the 8080, argument ignored.</summary>
        public void SetAddressBusMask(int addressBits) { }

        /// <summary>Memory streamer for disk I/O — the Generic8080 bus has no disk.</summary>
        public IMemoryStreamer? MemoryStreamer { get; set; }

        /// <summary>Chip scheduler list — the Generic8080 bus has no clocked chips, returns empty.</summary>
        public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();

        /// <summary>Endian-ness toggle — fixed little-endian on the 8080, argument ignored.</summary>
        public void SetEndian(Endian bigEndian) { }

        /// <summary>Returns <see cref="Endian.LittleEndian"/> — the 8080 is always little-endian.</summary>
        public Endian GetEndian() => Endian.LittleEndian;

        /// <summary>Word-addressed 32-bit write — not meaningful on an 8080, no-op.</summary>
        public void WriteMemory32W(uint pa, ushort value, bool isByte = false) { }

        /// <summary>Word-addressed 32-bit read — not meaningful on an 8080, returns 0.</summary>
        public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;

        /// <summary>Flat-memory bus — no per-space metadata.</summary>
        public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
    }
}
