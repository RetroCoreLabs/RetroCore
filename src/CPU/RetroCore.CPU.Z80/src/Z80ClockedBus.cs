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

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// The bus the instructions move their data on while an <see cref="IZ80BusClock"/> is attached: it tells the clock
    /// of each memory and port cycle, lets the T-states up to the moment of the data pass, and then hands the access
    /// to the machine's bus.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It stands in front of the bus only while a clock is attached, so a machine without one runs the instructions
    /// on its own bus as before.
    /// </para>
    /// <para>
    /// When the data moves, counted in T-states of the cycle that have passed (Zilog, "Z80 CPU User Manual",
    /// UM008011-0816): a memory read after all three, its byte is taken in T3 (p. 9, figure 6); a memory write after
    /// two, WR falls in T2 (p. 9, figure 6); a port read after all four, its byte is taken in T3, the last one
    /// (p. 10, figure 7); a port write after two, WR falls in T2 (p. 10, figure 7). A word is two cycles, the low byte
    /// first.
    /// </para>
    /// </remarks>
    internal sealed class Z80ClockedBus : ISystemBus
    {
        private const int MemoryTStates = 3;
        private const int TStatesBeforeWrite = 2;

        private readonly CpuZ80 _cpu;
        private readonly ISystemBus _bus;

        /// <summary>
        /// Puts the clock of a CPU in front of a bus.
        /// </summary>
        /// <param name="cpu">
        /// The CPU, which counts the T-states and knows the clock.
        /// </param>
        /// <param name="bus">
        /// The bus that does the accesses.
        /// </param>
        public Z80ClockedBus(CpuZ80 cpu, ISystemBus bus)
        {
            _cpu = cpu;
            _bus = bus;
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
        public ClockedDeviceSource? ClockedDevices
        {
            get => _bus.ClockedDevices;
            set => _bus.ClockedDevices = value;
        }

        /// <inheritdoc/>
        public byte ReadMemory(uint address)
        {
            _cpu.StartCycle(Z80BusCycle.MemoryRead, (ushort)address, MemoryTStates);
            _cpu.PassAll();
            return _bus.ReadMemory(address);
        }

        /// <inheritdoc/>
        public byte ReadMemory(uint address, MemoryAccessType accessType)
        {
            _cpu.StartCycle(Z80BusCycle.MemoryRead, (ushort)address, MemoryTStates);
            _cpu.PassAll();
            return _bus.ReadMemory(address, accessType);
        }

        /// <inheritdoc/>
        public byte ReadMemory(uint address, ReadFlags flags)
        {
            _cpu.StartCycle(Z80BusCycle.MemoryRead, (ushort)address, MemoryTStates);
            _cpu.PassAll();
            return _bus.ReadMemory(address, flags);
        }

        /// <inheritdoc/>
        public void WriteMemory(uint address, byte value)
        {
            _cpu.StartCycle(Z80BusCycle.MemoryWrite, (ushort)address, MemoryTStates);
            _cpu.PassAllBut(MemoryTStates - TStatesBeforeWrite);
            _bus.WriteMemory(address, value);
        }

        /// <inheritdoc/>
        public void WriteMemory(uint address, byte value, MemoryAccessType accessType)
        {
            _cpu.StartCycle(Z80BusCycle.MemoryWrite, (ushort)address, MemoryTStates);
            _cpu.PassAllBut(MemoryTStates - TStatesBeforeWrite);
            _bus.WriteMemory(address, value, accessType);
        }

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address)
        {
            byte low = ReadMemory(address);
            return (ushort)(low | (ReadMemory(NextAddress(address)) << 8));
        }

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address, MemoryAccessType accessType)
        {
            byte low = ReadMemory(address, accessType);
            return (ushort)(low | (ReadMemory(NextAddress(address), accessType) << 8));
        }

        /// <inheritdoc/>
        public ushort ReadMemory16(uint address, ReadFlags flags)
        {
            byte low = ReadMemory(address, flags);
            return (ushort)(low | (ReadMemory(NextAddress(address), flags) << 8));
        }

        /// <inheritdoc/>
        public void WriteMemory16(uint address, ushort value)
        {
            WriteMemory(address, (byte)value);
            WriteMemory(NextAddress(address), (byte)(value >> 8));
        }

        /// <inheritdoc/>
        public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType)
        {
            WriteMemory(address, (byte)value, accessType);
            WriteMemory(NextAddress(address), (byte)(value >> 8), accessType);
        }

        /// <inheritdoc/>
        public uint ReadMemory32(uint address) => throw NoSuchCycle();

        /// <inheritdoc/>
        public uint ReadMemory32(uint address, MemoryAccessType accessType) => throw NoSuchCycle();

        /// <inheritdoc/>
        public uint ReadMemory32(uint address, ReadFlags flags) => throw NoSuchCycle();

        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value) => throw NoSuchCycle();

        /// <inheritdoc/>
        public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) => throw NoSuchCycle();

        /// <inheritdoc/>
        public ushort ReadMemory32W(uint pa, bool isByte = false) => throw NoSuchCycle();

        /// <inheritdoc/>
        public void WriteMemory32W(uint pa, ushort value, bool isByte = false) => throw NoSuchCycle();

        /// <inheritdoc/>
        public byte ReadIO(ushort port)
        {
            _cpu.StartCycle(Z80BusCycle.PortRead, port, 1);
            _cpu.StartCycle(Z80BusCycle.PortT2, port, 1);
            _cpu.StartCycle(Z80BusCycle.PortTW, port, 1);
            _cpu.StartCycle(Z80BusCycle.PortT3, port, 1);
            _cpu.PassAll();
            return _bus.ReadIO(port);
        }

        /// <inheritdoc/>
        public void WriteIO(ushort port, byte value)
        {
            _cpu.StartCycle(Z80BusCycle.PortWrite, port, 1);
            _cpu.StartCycle(Z80BusCycle.PortT2, port, 1);
            _cpu.PassAll();
            _bus.WriteIO(port, value);
            _cpu.StartCycle(Z80BusCycle.PortTW, port, 1);
            _cpu.StartCycle(Z80BusCycle.PortT3, port, 1);
        }

        /// <inheritdoc/>
        public ushort ReadIO16(ushort port) => throw NoSuchCycle();

        /// <inheritdoc/>
        public void WriteIO16(ushort port, ushort value) => throw NoSuchCycle();

        /// <inheritdoc/>
        public bool ReadIOWord(uint port, out ushort value) => throw NoSuchCycle();

        /// <inheritdoc/>
        public bool WriteIOWord(uint port, ushort value) => throw NoSuchCycle();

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
        public void SetEndian(Endian bigEndian) => _bus.SetEndian(bigEndian);

        /// <inheritdoc/>
        public Endian GetEndian() => _bus.GetEndian();

        // The address bus has 16 lines, so the byte after $FFFF is at $0000.
        private static uint NextAddress(uint address) => (address + 1) & 0xFFFF;

        // The Z80 moves one byte in a cycle. An instruction that asks for more at once would lose its T-states here.
        private static NotSupportedException NoSuchCycle() => new NotSupportedException("The Z80 has no bus cycle for this access.");
    }
}
