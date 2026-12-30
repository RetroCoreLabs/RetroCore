//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Memory;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// The way to memory while a debugger watches the program's data: does each access as the CPU would, and tells the
/// debugger of every byte of data.
/// </summary>
/// <remarks>
/// It takes the place of the machine's own memory path (<see cref="CpuState.MemoryPath"/>), or stands in front of the
/// translator or the flat bus when there is none, and of the machine's handlers for the instructions that name an
/// address space. The virtual address is at hand in all of them. A CPU that is not watched does not see it.
/// </remarks>
internal sealed class LogicalAccessPath : ISparcMemoryPath
{
    private const int UserData = 0x0A;
    private const int SupervisorData = 0x0B;

    private readonly SPARCCpu _cpu;
    private readonly MemoryAccessedHandler _handler;
    private readonly ISparcMemoryPath? _path;
    private readonly DataWindow? _dataWindow;
    private readonly CpuState.AsiReadDelegate? _asiRead;
    private readonly CpuState.AsiWriteDelegate? _asiWrite;

    /// <summary>
    /// Puts the watch in the CPU's ways to memory.
    /// </summary>
    /// <param name="cpu">
    /// The CPU.
    /// </param>
    /// <param name="handler">
    /// Told of each byte after its access.
    /// </param>
    public LogicalAccessPath(SPARCCpu cpu, MemoryAccessedHandler handler)
    {
        _cpu = cpu;
        _handler = handler;
        ref CpuState state = ref cpu.State;
        _path = state.MemoryPath;
        _dataWindow = state.DataWindow;
        _asiRead = state.AsiRead;
        _asiWrite = state.AsiWrite;
        state.MemoryPath = this;
        // Through its window the CPU would take most loads and stores without asking this path.
        state.DataWindow = null;
        state.AsiRead = ReadSpace;
        state.AsiWrite = WriteSpace;
    }

    /// <summary>
    /// Gives the CPU its own ways to memory back.
    /// </summary>
    public void Remove()
    {
        ref CpuState state = ref _cpu.State;
        state.MemoryPath = _path;
        state.DataWindow = _dataWindow;
        state.AsiRead = _asiRead;
        state.AsiWrite = _asiWrite;
    }

    /// <inheritdoc/>
    public bool Read(uint virtualAddress, AccessKind kind, int asi, int sizeBytes, out uint value, out TranslationFault fault)
    {
        bool done = _path != null
            ? _path.Read(virtualAddress, kind, asi, sizeBytes, out value, out fault)
            : ReadWithoutPath(virtualAddress, kind, asi, sizeBytes, out value, out fault);
        if (done && kind != AccessKind.InstructionFetch) Tell(virtualAddress, value, sizeBytes, isWrite: false);
        return done;
    }

    /// <inheritdoc/>
    public bool Write(uint virtualAddress, int asi, int sizeBytes, uint value, out TranslationFault fault)
    {
        bool done = _path != null
            ? _path.Write(virtualAddress, asi, sizeBytes, value, out fault)
            : WriteWithoutPath(virtualAddress, asi, sizeBytes, value, out fault);
        if (done) Tell(virtualAddress, value, sizeBytes, isWrite: true);
        return done;
    }

    /// <inheritdoc/>
    public void UpdateCachesForDebugger(uint virtualAddress, uint physicalAddress, int space, byte value)
        => _path?.UpdateCachesForDebugger(virtualAddress, physicalAddress, space, value);

    /// <inheritdoc/>
    public bool TryReadStoredForDebugger(uint physicalAddress, int space, out byte value)
    {
        value = 0;
        return _path != null && _path.TryReadStoredForDebugger(physicalAddress, space, out value);
    }

    // The accesses of MemoryAccess when the machine has no memory path: through the translator, or straight on the bus.
    private bool ReadWithoutPath(uint address, AccessKind kind, int asi, int sizeBytes, out uint value, out TranslationFault fault)
    {
        ref CpuState state = ref _cpu.State;
        fault = TranslationFault.None;
        value = 0;
        if (state.Translator == null)
        {
            value = ReadBus(address, sizeBytes);
            return true;
        }
        if (!state.Translator.Translate(address, kind, asi, out uint physical, out int space, out fault)) return false;
        RetroCore.SystemBus.SystemBus bus = state.PhysicalBus!;
        value = sizeBytes switch
        {
            1 => bus.ReadPhysical(physical, space),
            2 => bus.ReadPhysical16(physical, space),
            _ => bus.ReadPhysical32(physical, space),
        };
        return true;
    }

    private bool WriteWithoutPath(uint address, int asi, int sizeBytes, uint value, out TranslationFault fault)
    {
        ref CpuState state = ref _cpu.State;
        fault = TranslationFault.None;
        if (state.Translator == null)
        {
            WriteBus(address, sizeBytes, value);
            return true;
        }
        if (!state.Translator.Translate(address, AccessKind.Write, asi, out uint physical, out int space, out fault)) return false;
        RetroCore.SystemBus.SystemBus bus = state.PhysicalBus!;
        switch (sizeBytes)
        {
            case 1: bus.WritePhysical(physical, space, (byte)value); break;
            case 2: bus.WritePhysical16(physical, space, (ushort)value); break;
            default: bus.WritePhysical32(physical, space, value); break;
        }
        return true;
    }

    private uint ReadBus(uint address, int sizeBytes) => sizeBytes switch
    {
        1 => _cpu.State.Bus.ReadMemory(address),
        2 => _cpu.State.Bus.ReadMemory16(address),
        _ => _cpu.State.Bus.ReadMemory32(address),
    };

    private void WriteBus(uint address, int sizeBytes, uint value)
    {
        switch (sizeBytes)
        {
            case 1: _cpu.State.Bus.WriteMemory(address, (byte)value); break;
            case 2: _cpu.State.Bus.WriteMemory16(address, (ushort)value); break;
            default: _cpu.State.Bus.WriteMemory32(address, value); break;
        }
    }

    // LDA, STA and the others: the machine decides what a space is, and without a machine it is the bus. Only the two
    // data spaces hold the program's addresses.
    private uint ReadSpace(uint address, int asi, int sizeBytes)
    {
        uint value = _asiRead != null ? _asiRead(address, asi, sizeBytes) : ReadBus(address, sizeBytes);
        if (asi is UserData or SupervisorData) Tell(address, value, sizeBytes, isWrite: false);
        return value;
    }

    private void WriteSpace(uint address, int asi, int sizeBytes, uint value)
    {
        if (_asiWrite != null) _asiWrite(address, asi, sizeBytes, value);
        else WriteBus(address, sizeBytes, value);
        if (asi is UserData or SupervisorData) Tell(address, value, sizeBytes, isWrite: true);
    }

    // The bytes as they stand in memory, the highest-order one first. An access that ended in a trap was none.
    private void Tell(uint address, uint value, int sizeBytes, bool isWrite)
    {
        if (_cpu.State.AccessTrapTaken != 0) return;
        for (int i = 0; i < sizeBytes; i++)
        {
            _handler(address + (uint)i, 0, (byte)(value >> (8 * (sizeBytes - 1 - i))), isWrite, "cpu", isWrite ? MemoryAccessType.Write : MemoryAccessType.Read);
        }
    }
}
