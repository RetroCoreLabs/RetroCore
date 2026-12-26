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
using RetroCore.CPU.Base;

namespace RetroCore.Hosting.Tests.Fakes
{
    /// <summary>
    /// Minimal <see cref="ISystemBus"/> so a test machine can be constructed.
    /// </summary>
    /// <remarks>
    /// Every member returns a default: the engine-level tests that use this never execute a single
    /// instruction, they only exercise attach / detach and the display-selection rules. Mirrors the
    /// same stub in the SDL2 host tests; each test project keeps its own copy rather than the
    /// production packages shipping a fake nobody outside the tests should see.
    /// </remarks>
    internal sealed class NullBus : ISystemBus
    {
        public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
        public byte ReadMemory(uint address) => 0;
        public void WriteMemory(uint address, byte value) { }
        public ushort ReadMemory16(uint address) => 0;
        public void WriteMemory16(uint address, ushort value) { }
        public uint ReadMemory32(uint address) => 0;
        public void WriteMemory32(uint address, uint value) { }
        public byte ReadMemory(uint address, MemoryAccessType accessType) => 0;
        public void WriteMemory(uint address, byte value, MemoryAccessType accessType) { }
        public ushort ReadMemory16(uint address, MemoryAccessType accessType) => 0;
        public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) { }
        public uint ReadMemory32(uint address, MemoryAccessType accessType) => 0;
        public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) { }
        public byte ReadMemory(uint address, ReadFlags flags) => 0;
        public ushort ReadMemory16(uint address, ReadFlags flags) => 0;
        public uint ReadMemory32(uint address, ReadFlags flags) => 0;
        public byte ReadIO(ushort port) => 0;
        public void WriteIO(ushort port, byte value) { }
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

    /// <summary>Minimal <see cref="CpuBase"/> — CpuBase declares no abstract members, so this is enough to construct a machine.</summary>
    internal sealed class StubCpu : CpuBase
    {
        /// <summary>Construct the stub against a bus.</summary>
        /// <param name="bus">Bus the CPU reads through; never actually used here.</param>
        public StubCpu(ISystemBus bus) : base(bus) { }
    }
}
