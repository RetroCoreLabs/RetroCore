//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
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

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// Stands in front of a CPU's bus while a debugger watches the program's data, and tells the debugger of every
    /// byte read or written.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For the CPUs without address translation, where the address on the bus is the one the program uses. Such a
    /// CPU keeps two references to its bus: one for instruction fetches and one for data. Only the second is
    /// changed to this object, so fetches are never reported, and with nothing to watch the CPU calls the machine's
    /// bus as it always did.
    /// </para>
    /// <para>
    /// The CPU sees every other thing of the bus unchanged. Reads by other chips (video, DMA) do not come here.
    /// </para>
    /// </remarks>
    internal sealed class LogicalAccessBus : ISystemBus
    {
        private readonly ISystemBus _bus;
        private readonly MemoryAccessedHandler _handler;
        private readonly uint _addressMask;

        /// <summary>
        /// Makes the bus.
        /// </summary>
        /// <param name="bus">
        /// The machine's bus.
        /// </param>
        /// <param name="handler">
        /// Told of each byte after its access.
        /// </param>
        /// <param name="addressMask">
        /// The address lines of the CPU: an address is reported within them.
        /// </param>
        public LogicalAccessBus(ISystemBus bus, MemoryAccessedHandler handler, uint addressMask)
        {
            _bus = bus;
            _handler = handler;
            _addressMask = addressMask;
        }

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
        public IReadOnlyList<string> ChipsOnBus => _bus.ChipsOnBus;

        /// <inheritdoc/>
        public int AccessingChip => _bus.AccessingChip;

        /// <inheritdoc/>
        public byte ReadMemory(uint address)
        {
            byte value = _bus.ReadMemory(address);
            Report(address, value, 1, isWrite: false);
            return value;
        }

        /// <inheritdoc/>
        public byte ReadMemory(uint address, MemoryAccessType accessType)
        {
            byte value = _bus.ReadMemory(address, accessType);
            if ((accessType & NotTheProgramsData) == 0) Report(address, value, 1, isWrite: false);
            return value;
        }

        /// <inheritdoc/>
        public byte ReadMemory(uint address, ReadFlags flags)
        {
            byte value = _bus.ReadMemory(address, flags);
            if (flags == ReadFlags.DataRead) Report(address, value, 1, isWrite: false);
            return value;
        }

        /// <inheritdoc/>
        public void WriteMemory(uint address, byte value)
        {
            _bus.WriteMemory(address, value);
            Report(address, value, 1, isWrite: true);
        }

        /// <inheritdoc/>
        public void WriteMemory(uint address, byte value, MemoryAccessType accessType)
        {
            _bus.WriteMemory(address, value, accessType);
            if ((accessType & NotTheProgramsData) == 0) Report(address, value, 1, isWrite: true);
        }

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address)
        {
            ushort value = _bus.ReadMemory16(address);
            Report(address, value, 2, isWrite: false);
            return value;
        }

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address, MemoryAccessType accessType)
        {
            ushort value = _bus.ReadMemory16(address, accessType);
            if ((accessType & NotTheProgramsData) == 0) Report(address, value, 2, isWrite: false);
            return value;
        }

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address, ReadFlags flags)
        {
            ushort value = _bus.ReadMemory16(address, flags);
            if (flags == ReadFlags.DataRead) Report(address, value, 2, isWrite: false);
            return value;
        }

        /// <inheritdoc/>
        public void WriteMemory16(uint address, ushort value)
        {
            _bus.WriteMemory16(address, value);
            Report(address, value, 2, isWrite: true);
        }

        /// <inheritdoc/>
        public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType)
        {
            _bus.WriteMemory16(address, value, accessType);
            if ((accessType & NotTheProgramsData) == 0) Report(address, value, 2, isWrite: true);
        }

        /// <inheritdoc/>
        public uint ReadMemory32(uint address)
        {
            uint value = _bus.ReadMemory32(address);
            Report(address, value, 4, isWrite: false);
            return value;
        }

        /// <inheritdoc/>
        public uint ReadMemory32(uint address, MemoryAccessType accessType)
        {
            uint value = _bus.ReadMemory32(address, accessType);
            if ((accessType & NotTheProgramsData) == 0) Report(address, value, 4, isWrite: false);
            return value;
        }

        /// <inheritdoc/>
        public uint ReadMemory32(uint address, ReadFlags flags)
        {
            uint value = _bus.ReadMemory32(address, flags);
            if (flags == ReadFlags.DataRead) Report(address, value, 4, isWrite: false);
            return value;
        }

        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value)
        {
            _bus.WriteMemory32(address, value);
            Report(address, value, 4, isWrite: true);
        }

        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value, MemoryAccessType accessType)
        {
            _bus.WriteMemory32(address, value, accessType);
            if ((accessType & NotTheProgramsData) == 0) Report(address, value, 4, isWrite: true);
        }

        /// <inheritdoc/>
        public ushort ReadMemory32W(uint pa, bool isByte = false) => _bus.ReadMemory32W(pa, isByte);

        /// <inheritdoc/>
        public void WriteMemory32W(uint pa, ushort value, bool isByte = false) => _bus.WriteMemory32W(pa, value, isByte);

        /// <inheritdoc/>
        public byte ReadIO(ushort port) => _bus.ReadIO(port);

        /// <inheritdoc/>
        public void WriteIO(ushort port, byte value) => _bus.WriteIO(port, value);

        /// <inheritdoc/>
        public ushort ReadIO16(ushort port) => _bus.ReadIO16(port);

        /// <inheritdoc/>
        public void WriteIO16(ushort port, ushort value) => _bus.WriteIO16(port, value);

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
        public string GetDeviceName(uint address) => _bus.GetDeviceName(address);

        /// <inheritdoc/>
        public string GetIODeviceName(ushort port) => _bus.GetIODeviceName(port);

        /// <inheritdoc/>
        public bool IsROM(uint address) => _bus.IsROM(address);

        /// <inheritdoc/>
        public ushort GetMemoryType(uint address) => _bus.GetMemoryType(address);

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

        // An access that says it is an instruction fetch or the debugger's own is not one of the program's data.
        private const MemoryAccessType NotTheProgramsData = MemoryAccessType.Execute | MemoryAccessType.Debug;

        // Tells of every byte by itself, in the order of the addresses.
        private void Report(uint address, uint value, int bytes, bool isWrite)
        {
            MemoryAccessType type = isWrite ? MemoryAccessType.Write : MemoryAccessType.Read;
            bool bigEndian = _bus.GetEndian() == Endian.BigEndian;
            for (int i = 0; i < bytes; i++)
            {
                int shift = 8 * (bigEndian ? bytes - 1 - i : i);
                _handler((address + (uint)i) & _addressMask, 0, (byte)(value >> shift), isWrite, "cpu", type);
            }
        }
    }
}
