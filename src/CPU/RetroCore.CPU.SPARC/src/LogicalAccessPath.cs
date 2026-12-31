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
/// debugger of every byte of data by its virtual address, or by its physical one when the cache answered and the bus
/// saw nothing.
/// </summary>
/// <remarks>
/// It takes the place of the machine's own memory path (<see cref="CpuState.MemoryPath"/>), or stands in front of the
/// translator or the flat bus when there is none, and of the machine's handlers for the instructions that name an
/// address space. The virtual address is at hand in all of them. A CPU that is not watched does not see it.
/// <para><b>What the cache answers</b></para>
/// The caches of the machines are built in different ways, so none of them is asked. This class listens on the bus
/// during the access: when the bus told of the address, the debugger has heard it there, and otherwise the cache
/// answered. A store to a line that is brought in for it is such an access too: the bus sees the line read, and not
/// the store.
/// </remarks>
internal sealed class LogicalAccessPath : ISparcMemoryPath
{
    private const int UserData = 0x0A;
    private const int SupervisorData = 0x0B;

    // The bypass spaces: the address is PA[31:0], and the low four bits of the space are PA[35:32].
    private const int FirstBypass = 0x20;
    private const int LastBypass = 0x2F;

    private readonly SPARCCpu _cpu;
    private MemoryAccessedHandler? _handler;
    private MemoryAccessedHandler? _cachedHandler;
    // The access in progress, by physical address, while the cache's answers are watched.
    private bool _isOnTheWay;
    private bool _isKnown;
    private bool _busTold;
    private bool _isWrite;
    private uint _physical;
    private int _space;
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
    public LogicalAccessPath(SPARCCpu cpu)
    {
        _cpu = cpu;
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
    /// Told of each byte after its access, by virtual address; null for nobody.
    /// </summary>
    public MemoryAccessedHandler? Handler
    {
        get => _handler;
        set => _handler = value;
    }

    /// <summary>
    /// Told of each byte the bus did not tell of, by physical address; null for nobody.
    /// </summary>
    public MemoryAccessedHandler? CachedHandler
    {
        get => _cachedHandler;
        set
        {
            if (_cachedHandler != null) _cpu.Bus.MemoryAccessed -= OnBus;
            _cachedHandler = value;
            if (value != null) _cpu.Bus.MemoryAccessed += OnBus;
        }
    }

    /// <summary>
    /// Gives the CPU its own ways to memory back.
    /// </summary>
    public void Remove()
    {
        CachedHandler = null;
        ref CpuState state = ref _cpu.State;
        state.MemoryPath = _path;
        state.DataWindow = _dataWindow;
        state.AsiRead = _asiRead;
        state.AsiWrite = _asiWrite;
    }

    /// <inheritdoc/>
    public bool Read(uint virtualAddress, AccessKind kind, int asi, int sizeBytes, out uint value, out TranslationFault fault)
    {
        if (kind != AccessKind.InstructionFetch) Begin(virtualAddress, asi, isWrite: false);
        bool done = _path != null
            ? _path.Read(virtualAddress, kind, asi, sizeBytes, out value, out fault)
            : ReadWithoutPath(virtualAddress, kind, asi, sizeBytes, out value, out fault);
        if (kind != AccessKind.InstructionFetch) End(virtualAddress, value, sizeBytes, isWrite: false, isDone: done, isProgramAddress: true);
        return done;
    }

    /// <inheritdoc/>
    public bool Write(uint virtualAddress, int asi, int sizeBytes, uint value, out TranslationFault fault)
    {
        Begin(virtualAddress, asi, isWrite: true);
        bool done = _path != null
            ? _path.Write(virtualAddress, asi, sizeBytes, value, out fault)
            : WriteWithoutPath(virtualAddress, asi, sizeBytes, value, out fault);
        End(virtualAddress, value, sizeBytes, isWrite: true, isDone: done, isProgramAddress: true);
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
    // data spaces hold the program's addresses, and those and the bypass spaces reach memory.
    private uint ReadSpace(uint address, int asi, int sizeBytes)
    {
        Begin(address, asi, isWrite: false);
        uint value = _asiRead != null ? _asiRead(address, asi, sizeBytes) : ReadBus(address, sizeBytes);
        End(address, value, sizeBytes, isWrite: false, isDone: true, isProgramAddress: asi is UserData or SupervisorData);
        return value;
    }

    private void WriteSpace(uint address, int asi, int sizeBytes, uint value)
    {
        Begin(address, asi, isWrite: true);
        if (_asiWrite != null) _asiWrite(address, asi, sizeBytes, value);
        else WriteBus(address, sizeBytes, value);
        End(address, value, sizeBytes, isWrite: true, isDone: true, isProgramAddress: asi is UserData or SupervisorData);
    }

    // Finds where the access goes, before it is made: a store may change the tables it was translated with. The
    // translation is the debugger's, which changes nothing and is not told of. Without a memory path there is no cache.
    private void Begin(uint address, int asi, bool isWrite)
    {
        _isKnown = false;
        if (_cachedHandler == null || _path == null) return;
        if (asi is >= FirstBypass and <= LastBypass)
        {
            _physical = address;
            _space = asi & 0xF;
            _isKnown = true;
        }
        else if (asi is UserData or SupervisorData && _cpu.State.Translator != null)
        {
            _isKnown = _cpu.State.Translator.TranslateAtContext(address, isWrite ? AccessKind.Write : AccessKind.Read, asi, -1, out _physical, out _space, out _);
        }
        _isWrite = isWrite;
        _busTold = false;
        _isOnTheWay = _isKnown;
    }

    private void End(uint address, uint value, int sizeBytes, bool isWrite, bool isDone, bool isProgramAddress)
    {
        _isOnTheWay = false;
        // An access that ended in a trap was none.
        if (!isDone || _cpu.State.AccessTrapTaken != 0) return;
        if (isProgramAddress) Tell(_handler, address, 0, value, sizeBytes, isWrite);
        if (_isKnown && !_busTold) Tell(_cachedHandler, _physical, _space, value, sizeBytes, isWrite);
    }

    // The space is not compared: a machine may use the bus spaces for more than PA[35:32].
    private void OnBus(uint address, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType)
    {
        if (_isOnTheWay && address == _physical && isWrite == _isWrite) _busTold = true;
    }

    // The bytes as they stand in memory, the highest-order one first.
    private static void Tell(MemoryAccessedHandler? handler, uint address, int space, uint value, int sizeBytes, bool isWrite)
    {
        if (handler == null) return;
        for (int i = 0; i < sizeBytes; i++)
        {
            handler(address + (uint)i, space, (byte)(value >> (8 * (sizeBytes - 1 - i))), isWrite, "cpu", isWrite ? MemoryAccessType.Write : MemoryAccessType.Read);
        }
    }
}
