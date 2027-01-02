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

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// A bus for the tests that writes down at which T-state of a <see cref="RecordingBusClock"/> each byte moved.
    /// </summary>
    internal sealed class TimedTestBus : ISystemBus
    {
        private const int Most = 64;
        private readonly RecordingBusClock _clock;

        /// <inheritdoc/>
        public event IOPortLogHandler? IOPortAccessed { add { } remove { } }

        /// <inheritdoc/>
        public event MemoryAccessedHandler? MemoryAccessed { add { } remove { } }

        /// <inheritdoc/>
        public event IOAccessedHandler? IOAccessed { add { } remove { } }

        /// <inheritdoc/>
        public event CartridgeChangedHandler? CartridgeInserted { add { } remove { } }

        /// <inheritdoc/>
        public event CartridgeChangedHandler? CartridgeRemoved { add { } remove { } }

        /// <summary>
        /// Makes the bus.
        /// </summary>
        /// <param name="clock">
        /// The clock that counts the T-states.
        /// </param>
        public TimedTestBus(RecordingBusClock clock)
        {
            _clock = clock;
        }


        /// <summary>
        /// Gets the memory.
        /// </summary>
        public byte[] Memory { get; } = new byte[0x10000];

        /// <summary>
        /// Gets what each access was: 'r' and 'w' for memory, 'i' and 'o' for a port.
        /// </summary>
        public char[] Kinds { get; } = new char[Most];

        /// <summary>
        /// Gets the address of each access.
        /// </summary>
        public int[] Addresses { get; } = new int[Most];

        /// <summary>
        /// Gets the T-states that had passed on the clock when each access was made.
        /// </summary>
        public int[] Times { get; } = new int[Most];

        /// <summary>
        /// Gets the number of accesses.
        /// </summary>
        public int Count { get; private set; }

        /// <inheritdoc/>
        public IReadOnlyList<IMemorySpace>? MemorySpaces => null;

        /// <inheritdoc/>
        public bool IsMemoryMapped => true;

        /// <inheritdoc/>
        public ICartridge? CurrentCartridge => null;

        /// <inheritdoc/>
        public IMemoryStreamer? MemoryStreamer { get; set; }

        /// <summary>
        /// Forgets the accesses.
        /// </summary>
        public void Clear() => Count = 0;

        /// <inheritdoc/>
        public byte ReadMemory(uint address)
        {
            Note('r', address);
            return Memory[address & 0xFFFF];
        }

        /// <inheritdoc/>
        public void WriteMemory(uint address, byte value)
        {
            Note('w', address);
            Memory[address & 0xFFFF] = value;
        }

        /// <inheritdoc/>
        public byte ReadIO(ushort port)
        {
            Note('i', port);
            return 0xFF;
        }

        /// <inheritdoc/>
        public void WriteIO(ushort port, byte value) => Note('o', port);

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address) => (ushort)(ReadMemory(address) | (ReadMemory(address + 1) << 8));

        /// <inheritdoc/>
        public void WriteMemory16(uint address, ushort value)
        {
            WriteMemory(address, (byte)value);
            WriteMemory(address + 1, (byte)(value >> 8));
        }

        /// <inheritdoc/>
        public uint ReadMemory32(uint address) => 0;

        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value)
        {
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
        public uint ReadMemory32(uint address, MemoryAccessType accessType) => 0;

        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value, MemoryAccessType accessType)
        {
        }

        /// <inheritdoc/>
        public byte ReadMemory(uint address, ReadFlags flags) => ReadMemory(address);

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address, ReadFlags flags) => ReadMemory16(address);

        /// <inheritdoc/>
        public uint ReadMemory32(uint address, ReadFlags flags) => 0;

        /// <inheritdoc/>
        public ushort ReadIO16(ushort port) => 0;

        /// <inheritdoc/>
        public void WriteIO16(ushort port, ushort value)
        {
        }

        /// <inheritdoc/>
        public bool ReadIOWord(uint port, out ushort value)
        {
            value = 0;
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
        public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;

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
        public Endian GetEndian() => Endian.LittleEndian;

        /// <inheritdoc/>
        public void WriteMemory32W(uint pa, ushort value, bool isByte = false)
        {
        }

        /// <inheritdoc/>
        public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;

        private void Note(char kind, uint address)
        {
            Kinds[Count] = kind;
            Addresses[Count] = (int)(address & 0xFFFF);
            Times[Count] = _clock.Now;
            Count++;
        }
    }
}
