//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Memory;

namespace RetroCore.CPU.RiscV;

/// <summary>
/// A debugger that watches the program's data: gives each byte its virtual address.
/// </summary>
/// <remarks>
/// A load, a store and an atomic instruction look for a trigger match before anything else, when a trigger is armed
/// (<see cref="CSRFile.TriggerArm"/>). The watch arms that look, so the virtual address is noted there, and a hart
/// that is not watched does nothing more than before. The bytes themselves come from the object in front of the bus.
/// </remarks>
internal sealed class LogicalAccessWatch
{
    private readonly CpuRiscV _cpu;
    private readonly MemoryAccessedHandler _handler;
    private ulong _address;

    /// <summary>
    /// Makes the watch of one hart.
    /// </summary>
    /// <param name="cpu">
    /// The hart.
    /// </param>
    /// <param name="handler">
    /// Told of each byte after its access.
    /// </param>
    public LogicalAccessWatch(CpuRiscV cpu, MemoryAccessedHandler handler)
    {
        _cpu = cpu;
        _handler = handler;
    }

    /// <summary>
    /// Notes the virtual address of the access that starts now.
    /// </summary>
    /// <param name="address">
    /// The address of its first byte.
    /// </param>
    public void Begin(ulong address) => _address = address;

    /// <summary>
    /// Passes one byte on with its virtual address: the byte of the access with the same place in its page. The
    /// upper 32 bits of a 64-bit address are left out, as everywhere in the debugger.
    /// </summary>
    /// <param name="physical">
    /// The physical address.
    /// </param>
    /// <param name="space">
    /// The address space.
    /// </param>
    /// <param name="value">
    /// The byte.
    /// </param>
    /// <param name="isWrite">
    /// True for a store.
    /// </param>
    /// <param name="region">
    /// The name of the memory region.
    /// </param>
    /// <param name="accessType">
    /// The kind of access.
    /// </param>
    public void Report(uint physical, int space, byte value, bool isWrite, string region, MemoryAccessType accessType)
    {
        if (_cpu.State.NoMemory != 0) return;   // nothing answered: the access traps
        ulong address = _address + ((physical - _address) & 0xFFFul);
        _handler((uint)address, space, value, isWrite, region, accessType);
    }
}
