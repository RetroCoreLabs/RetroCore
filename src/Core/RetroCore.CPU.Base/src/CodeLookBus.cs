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

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// The memory of a CPU as its next fetch would see it, read without any effect on the machine.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A CPU whose fetch reads memory as it decodes cannot list code with that fetch: a listing over a chip's
    /// registers would read the chip for real. Its disassembler makes a second CPU of the same type on this bus and
    /// fetches with that one. The listing then comes from the same decoder as the program, and the running CPU's
    /// fetch has nothing in it for the debugger and costs what it did.
    /// </para>
    /// <para>
    /// Every read goes to <see cref="CpuBase.ReadCodeByteForDebugger"/> of the running CPU, so banks and page tables
    /// are those of this moment. Writes, I/O and devices do nothing: the second CPU never runs an instruction.
    /// </para>
    /// </remarks>
    public sealed class CodeLookBus : ISystemBus
    {
        private readonly CpuBase _cpu;

        /// <summary>
        /// Makes the bus.
        /// </summary>
        /// <param name="cpu">
        /// The CPU whose memory is looked at.
        /// </param>
        public CodeLookBus(CpuBase cpu)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
        }

#pragma warning disable CS0067 // The interface asks for these events; nothing happens on this bus that could raise them.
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
        public bool IsMemoryMapped => true;

        /// <inheritdoc/>
        public IReadOnlyList<IMemorySpace>? MemorySpaces => null;

        /// <inheritdoc/>
        public ICartridge? CurrentCartridge => null;

        /// <inheritdoc/>
        public IMemoryStreamer? MemoryStreamer { get; set; }

        /// <inheritdoc/>
        public byte ReadMemory(uint address) => _cpu.ReadCodeByteForDebugger(address);

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address) => _cpu.ReadCode16ForDebugger(address);

        /// <inheritdoc/>
        public uint ReadMemory32(uint address) => _cpu.ReadCode32ForDebugger(address);

        /// <inheritdoc/>
        public byte ReadMemory(uint address, MemoryAccessType accessType) => ReadMemory(address);

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address, MemoryAccessType accessType) => ReadMemory16(address);

        /// <inheritdoc/>
        public uint ReadMemory32(uint address, MemoryAccessType accessType) => ReadMemory32(address);

        /// <inheritdoc/>
        public byte ReadMemory(uint address, ReadFlags flags) => ReadMemory(address);

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address, ReadFlags flags) => ReadMemory16(address);

        /// <inheritdoc/>
        public uint ReadMemory32(uint address, ReadFlags flags) => ReadMemory32(address);

        /// <inheritdoc/>
        public ushort ReadMemory32W(uint pa, bool isByte = false) => isByte ? ReadMemory(pa) : ReadMemory16(pa);

        /// <inheritdoc/>
        public void WriteMemory(uint address, byte value)
        {
        }

        /// <inheritdoc/>
        public void WriteMemory16(uint address, ushort value)
        {
        }

        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value)
        {
        }

        /// <inheritdoc/>
        public void WriteMemory(uint address, byte value, MemoryAccessType accessType)
        {
        }

        /// <inheritdoc/>
        public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType)
        {
        }

        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value, MemoryAccessType accessType)
        {
        }

        /// <inheritdoc/>
        public void WriteMemory32W(uint pa, ushort value, bool isByte = false)
        {
        }

        /// <inheritdoc/>
        public byte ReadIO(ushort port) => 0xFF;

        /// <inheritdoc/>
        public void WriteIO(ushort port, byte value)
        {
        }

        /// <inheritdoc/>
        public ushort ReadIO16(ushort port) => 0xFFFF;

        /// <inheritdoc/>
        public void WriteIO16(ushort port, ushort value)
        {
        }

        /// <inheritdoc/>
        public bool ReadIOWord(uint port, out ushort value)
        {
            value = 0xFFFF;
            return false;
        }

        /// <inheritdoc/>
        public bool WriteIOWord(uint port, ushort value) => false;

        /// <inheritdoc/>
        public void AttachIODevice16(IIODevice16 device, string? deviceType = null)
        {
        }

        /// <inheritdoc/>
        public IIODevice16? FindIODeviceByType(string deviceType) => null;

        /// <inheritdoc/>
        public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();

        /// <inheritdoc/>
        public string GetDeviceName(uint address) => string.Empty;

        /// <inheritdoc/>
        public string GetIODeviceName(ushort port) => string.Empty;

        /// <inheritdoc/>
        public bool IsROM(uint address) => false;

        /// <inheritdoc/>
        public ushort GetMemoryType(uint address) => 0;

        /// <inheritdoc/>
        public void AttachMemoryDevice(IMemoryDevice device)
        {
        }

        /// <inheritdoc/>
        public void AttachIODevice(IIODevice device)
        {
        }

        /// <inheritdoc/>
        public void DetachDevice(string deviceName)
        {
        }

        /// <inheritdoc/>
        public void EnableIOPortLogging(bool enabled = true)
        {
        }

        /// <inheritdoc/>
        public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet)
        {
        }

        /// <inheritdoc/>
        public void InsertCartridge(ICartridge cartridge)
        {
        }

        /// <inheritdoc/>
        public void RemoveCartridge()
        {
        }

        /// <inheritdoc/>
        public void SetMemoryBank(string bankName, int bankNumber)
        {
        }

        /// <inheritdoc/>
        public IMemoryView CreateMemoryView(string name, uint start, uint end) => throw new NotSupportedException();

        /// <inheritdoc/>
        public void Reset()
        {
        }

        /// <inheritdoc/>
        public void SetAddressBusMask(int addressBits)
        {
        }

        /// <inheritdoc/>
        public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();

        /// <inheritdoc/>
        public void SetEndian(Endian bigEndian)
        {
        }

        /// <inheritdoc/>
        public Endian GetEndian() => _cpu.Endian;
    }
}
