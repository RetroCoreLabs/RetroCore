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
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Memory;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The address part of the SoftCard, between its Z80 and the bus of the Apple II. It moves each address and passes
    /// the access on; it keeps nothing.
    /// </summary>
    /// <remarks>
    /// <para>CP/M wants RAM from address 0 up, where the 6502 has its zero page and its stack. The table is in the SoftCard
    /// manual, volume 2, page 2-32.</para>
    /// <para>The Z80's lines MREQ and IORQ are not connected (drawing by P. Schaefer), so IN and OUT reach memory too.</para>
    /// <para><see cref="MemoryAccessed"/> is that of the Apple's bus: a debugger's physical address is the Apple's.</para>
    /// </remarks>
    internal sealed class SoftCardBus : ISystemBus
    {
        // Where each 4 KB of the Z80 is in the Apple.
        private static readonly ushort[] s_applePage =
        {
            0x1000, 0x2000, 0x3000, 0x4000, 0x5000, 0x6000, 0x7000, 0x8000,
            0x9000, 0xA000, 0xB000, 0xD000, 0xE000, 0xF000, 0xC000, 0x0000,
        };

        private readonly ISystemBus _bus;

        /// <summary>Makes it.</summary>
        /// <param name="bus">The bus of the Apple II.</param>
        public SoftCardBus(ISystemBus bus) => _bus = bus;

        /// <summary>Gives the address on the Apple's bus.</summary>
        /// <param name="address">The address of the Z80.</param>
        /// <returns>The address the 6502 knows it by.</returns>
        public static uint ToApple(uint address) => s_applePage[(address >> 12) & 0x0F] | (address & 0x0FFF);

        /// <inheritdoc/>
        public event IOPortLogHandler? IOPortAccessed
        {
            add => _bus.IOPortAccessed += value;
            remove => _bus.IOPortAccessed -= value;
        }

        /// <inheritdoc/>
        public event MemoryAccessedHandler? MemoryAccessed
        {
            add => _bus.MemoryAccessed += value;
            remove => _bus.MemoryAccessed -= value;
        }

        /// <inheritdoc/>
        public event IOAccessedHandler? IOAccessed
        {
            add => _bus.IOAccessed += value;
            remove => _bus.IOAccessed -= value;
        }

        /// <inheritdoc/>
        public event CartridgeChangedHandler? CartridgeInserted
        {
            add => _bus.CartridgeInserted += value;
            remove => _bus.CartridgeInserted -= value;
        }

        /// <inheritdoc/>
        public event CartridgeChangedHandler? CartridgeRemoved
        {
            add => _bus.CartridgeRemoved += value;
            remove => _bus.CartridgeRemoved -= value;
        }

        /// <inheritdoc/>
        public bool IsMemoryMapped => _bus.IsMemoryMapped;

        /// <inheritdoc/>
        public IReadOnlyList<IMemorySpace>? MemorySpaces => _bus.MemorySpaces;

        /// <inheritdoc/>
        public ICartridge? CurrentCartridge => _bus.CurrentCartridge;

        /// <inheritdoc/>
        public BoardWiring? Wiring => _bus.Wiring;

        /// <inheritdoc/>
        public IMemoryStreamer? MemoryStreamer
        {
            get => _bus.MemoryStreamer;
            set => _bus.MemoryStreamer = value;
        }

        /// <inheritdoc/>
        public byte ReadMemory(uint address) => _bus.ReadMemory(ToApple(address));

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address) => (ushort)(ReadMemory(address) | (ReadMemory(address + 1) << 8));

        /// <inheritdoc/>
        public uint ReadMemory32(uint address) => ReadMemory16(address) | ((uint)ReadMemory16(address + 2) << 16);

        /// <inheritdoc/>
        public void WriteMemory(uint address, byte value) => _bus.WriteMemory(ToApple(address), value);

        /// <inheritdoc/>
        public void WriteMemory16(uint address, ushort value)
        {
            WriteMemory(address, (byte)value);
            WriteMemory(address + 1, (byte)(value >> 8));
        }

        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value)
        {
            WriteMemory16(address, (ushort)value);
            WriteMemory16(address + 2, (ushort)(value >> 16));
        }

        /// <inheritdoc/>
        public byte ReadMemory(uint address, MemoryAccessType accessType) => _bus.ReadMemory(ToApple(address), accessType);

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address, MemoryAccessType accessType) => (ushort)(ReadMemory(address, accessType) | (ReadMemory(address + 1, accessType) << 8));

        /// <inheritdoc/>
        public uint ReadMemory32(uint address, MemoryAccessType accessType) => ReadMemory16(address, accessType) | ((uint)ReadMemory16(address + 2, accessType) << 16);

        /// <inheritdoc/>
        public void WriteMemory(uint address, byte value, MemoryAccessType accessType) => _bus.WriteMemory(ToApple(address), value, accessType);

        /// <inheritdoc/>
        public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType)
        {
            WriteMemory(address, (byte)value, accessType);
            WriteMemory(address + 1, (byte)(value >> 8), accessType);
        }

        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value, MemoryAccessType accessType)
        {
            WriteMemory16(address, (ushort)value, accessType);
            WriteMemory16(address + 2, (ushort)(value >> 16), accessType);
        }

        /// <inheritdoc/>
        public byte ReadMemory(uint address, ReadFlags flags) => _bus.ReadMemory(ToApple(address), flags);

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address, ReadFlags flags) => (ushort)(ReadMemory(address, flags) | (ReadMemory(address + 1, flags) << 8));

        /// <inheritdoc/>
        public uint ReadMemory32(uint address, ReadFlags flags) => ReadMemory16(address, flags) | ((uint)ReadMemory16(address + 2, flags) << 16);

        /// <inheritdoc/>
        public ushort ReadMemory32W(uint pa, bool isByte = false) => isByte ? ReadMemory(pa) : ReadMemory16(pa);

        /// <inheritdoc/>
        public void WriteMemory32W(uint pa, ushort value, bool isByte = false)
        {
            if (isByte) WriteMemory(pa, (byte)value);
            else WriteMemory16(pa, value);
        }

        /// <summary>IN: a read of memory, because the card does not look at the line that tells them apart.</summary>
        /// <param name="port">The 16 address lines.</param>
        /// <returns>The byte.</returns>
        public byte ReadIO(ushort port) => ReadMemory(port);

        /// <summary>OUT: a write to memory, for the same reason as <see cref="ReadIO"/>.</summary>
        /// <param name="port">The 16 address lines.</param>
        /// <param name="value">The byte.</param>
        public void WriteIO(ushort port, byte value) => WriteMemory(port, value);

        /// <inheritdoc/>
        public ushort ReadIO16(ushort port) => ReadMemory16(port);

        /// <inheritdoc/>
        public void WriteIO16(ushort port, ushort value) => WriteMemory16(port, value);

        /// <inheritdoc/>
        public bool ReadIOWord(uint port, out ushort value) => _bus.ReadIOWord(port, out value);

        /// <inheritdoc/>
        public bool WriteIOWord(uint port, ushort value) => _bus.WriteIOWord(port, value);

        /// <inheritdoc/>
        public void AttachIODevice16(IIODevice16 device, string? deviceType = null) => _bus.AttachIODevice16(device, deviceType);

        /// <inheritdoc/>
        public IIODevice16? FindIODeviceByType(string deviceType) => _bus.FindIODeviceByType(deviceType);

        /// <inheritdoc/>
        public IReadOnlyList<IIODevice16> GetIODevices16() => _bus.GetIODevices16();

        /// <inheritdoc/>
        public string GetDeviceName(uint address) => _bus.GetDeviceName(ToApple(address));

        /// <inheritdoc/>
        public string GetIODeviceName(ushort port) => _bus.GetIODeviceName(port);

        /// <inheritdoc/>
        public bool IsROM(uint address) => _bus.IsROM(ToApple(address));

        /// <inheritdoc/>
        public ushort GetMemoryType(uint address) => _bus.GetMemoryType(ToApple(address));

        /// <inheritdoc/>
        public void AttachMemoryDevice(IMemoryDevice device) => _bus.AttachMemoryDevice(device);

        /// <inheritdoc/>
        public void AttachIODevice(IIODevice device) => _bus.AttachIODevice(device);

        /// <inheritdoc/>
        public void RegisterDevice(IChip device) => _bus.RegisterDevice(device);

        /// <inheritdoc/>
        public IReadOnlyList<IChip> GetRegisteredDevices() => _bus.GetRegisteredDevices();

        /// <inheritdoc/>
        public IReadOnlyList<IMemoryDevice> GetMemoryDevices() => _bus.GetMemoryDevices();

        /// <inheritdoc/>
        public IReadOnlyList<MemoryRegionInfo> GetMemoryRegions() => _bus.GetMemoryRegions();

        /// <inheritdoc/>
        public IReadOnlyList<IIODevice> GetIODevices() => _bus.GetIODevices();

        /// <inheritdoc/>
        public void DetachDevice(string deviceName) => _bus.DetachDevice(deviceName);

        /// <inheritdoc/>
        public void EnableIOPortLogging(bool enabled = true) => _bus.EnableIOPortLogging(enabled);

        /// <inheritdoc/>
        public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) => _bus.AttachGraphicChip(chip, frequency, name, frequencyExplicitlySet);

        /// <inheritdoc/>
        public void InsertCartridge(ICartridge cartridge) => _bus.InsertCartridge(cartridge);

        /// <inheritdoc/>
        public void RemoveCartridge() => _bus.RemoveCartridge();

        /// <inheritdoc/>
        public void InstallOverlay(uint startAddress, uint endAddress, byte[] data, bool readOnly, string name, bool enabled = false) => _bus.InstallOverlay(startAddress, endAddress, data, readOnly, name, enabled);

        /// <inheritdoc/>
        public bool SetOverlayEnabled(string name, bool enabled) => _bus.SetOverlayEnabled(name, enabled);

        /// <inheritdoc/>
        public void SetMemoryBank(string bankName, int bankNumber) => _bus.SetMemoryBank(bankName, bankNumber);

        /// <inheritdoc/>
        public IMemoryView CreateMemoryView(string name, uint start, uint end) => _bus.CreateMemoryView(name, start, end);

        /// <inheritdoc/>
        public void Reset() => _bus.Reset();

        /// <inheritdoc/>
        public void ClearVolatileMemory() => _bus.ClearVolatileMemory();

        /// <inheritdoc/>
        public void SetAddressBusMask(int addressBits) => _bus.SetAddressBusMask(addressBits);

        /// <inheritdoc/>
        public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => _bus.GetScheduledChips();

        /// <inheritdoc/>
        public ClockedDeviceSource? ClockedDevices
        {
            get => _bus.ClockedDevices;
            set => _bus.ClockedDevices = value;
        }

        /// <inheritdoc/>
        public void SetEndian(Endian bigEndian) => _bus.SetEndian(bigEndian);

        /// <inheritdoc/>
        public Endian GetEndian() => _bus.GetEndian();
    }
}
