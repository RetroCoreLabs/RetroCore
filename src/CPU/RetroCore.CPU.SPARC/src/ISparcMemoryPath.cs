//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// A machine's whole path from a virtual address to the data: what the CPU uses instead of
/// <see cref="CpuState.Translator"/> and <see cref="CpuState.PhysicalBus"/> when the machine has
/// a cache that is looked up by virtual address before any translation.
/// </summary>
/// <remarks>
/// <para><b>Why it exists</b></para>
/// A translator turns a virtual address into a physical one, and the CPU then reads the bus at
/// that address. A cache tagged by virtual address does not fit that order: on a read hit the
/// data comes from the cache and the MMU takes no part at all (the Sun-4c S4-Cache, "Cache
/// Hits", decides a hit from the tag and the virtual address alone). The machine therefore
/// takes the whole access.
/// <para><b>Contract</b></para>
/// The CPU calls it for instruction fetches and for loads and stores in its default spaces
/// (ASI 0x08 to 0x0B), one call per byte, halfword or word; a doubleword is two word calls.
/// A translation fault is returned as <c>false</c> with the fault, and the CPU raises the trap.
/// A bus or memory error found during the access is reported the same way as on the translator
/// path, through <see cref="SPARCCpu.SignalAccessError"/>, and the call still returns <c>true</c>.
/// </remarks>
public interface ISparcMemoryPath
{
    /// <summary>
    /// A load or an instruction fetch.
    /// </summary>
    /// <param name="virtualAddress">
    /// The address the CPU presents.
    /// </param>
    /// <param name="kind">
    /// <see cref="AccessKind.Read"/> or <see cref="AccessKind.InstructionFetch"/>.
    /// </param>
    /// <param name="asi">
    /// The address space identifier of the access.
    /// </param>
    /// <param name="sizeBytes">
    /// 1, 2 or 4.
    /// </param>
    /// <param name="value">
    /// The data, right-aligned; 0 when the access faulted.
    /// </param>
    /// <param name="fault">
    /// Why the access failed, or <see cref="TranslationFault.None"/>.
    /// </param>
    /// <returns>
    /// <c>false</c> when the access faulted.
    /// </returns>
    bool Read(uint virtualAddress, AccessKind kind, int asi, int sizeBytes, out uint value, out TranslationFault fault);

    /// <summary>
    /// A store.
    /// </summary>
    /// <param name="virtualAddress">
    /// The address the CPU presents.
    /// </param>
    /// <param name="asi">
    /// The address space identifier of the access.
    /// </param>
    /// <param name="sizeBytes">
    /// 1, 2 or 4.
    /// </param>
    /// <param name="value">
    /// The data, right-aligned.
    /// </param>
    /// <param name="fault">
    /// Why the access failed, or <see cref="TranslationFault.None"/>.
    /// </param>
    /// <returns>
    /// <c>false</c> when the access faulted.
    /// </returns>
    bool Write(uint virtualAddress, int asi, int sizeBytes, uint value, out TranslationFault fault);

    /// <summary>
    /// Opens <see cref="CpuState.FetchWindow"/> at an address the CPU fetches next, for generated code, when the
    /// instruction cache answers the fetch.
    /// </summary>
    /// <remarks>
    /// The cache is then as after that fetch, which the CPU takes from the window. Nothing at all changes when the
    /// fetch needs the bus or a table walk, or would fault: the CPU makes it with <see cref="Read"/>. It throws nothing.
    /// </remarks>
    /// <param name="virtualAddress">
    /// The address of the instruction.
    /// </param>
    /// <param name="asi">
    /// 0x08 for user mode, 0x09 for supervisor mode.
    /// </param>
    /// <returns>
    /// <c>true</c> when the window holds the address now. A path that does not say otherwise never opens it.
    /// </returns>
    bool TryOpenFetchWindow(uint virtualAddress, int asi) => false;

    /// <summary>
    /// The debugger has changed a byte of memory: every cache line that a load or a fetch of the
    /// running program would take that byte from gets it too. Nothing else changes: no line is
    /// filled, dropped or marked, and no time passes.
    /// </summary>
    /// <param name="virtualAddress">
    /// The address the debugger wrote to.
    /// </param>
    /// <param name="physicalAddress">
    /// Where it lies in memory.
    /// </param>
    /// <param name="space">
    /// The bus space of <paramref name="physicalAddress"/>.
    /// </param>
    /// <param name="value">
    /// The new byte.
    /// </param>
    void UpdateCachesForDebugger(uint virtualAddress, uint physicalAddress, int space, byte value);

    /// <summary>
    /// A byte the program has stored that is in a cache and not in memory yet, for the debugger.
    /// Nothing changes and no time passes.
    /// </summary>
    /// <param name="physicalAddress">
    /// Where it lies in memory.
    /// </param>
    /// <param name="space">
    /// The bus space of <paramref name="physicalAddress"/>.
    /// </param>
    /// <param name="value">
    /// The byte, or 0.
    /// </param>
    /// <returns>
    /// <c>false</c> when memory has the byte, which it always has behind a write-through cache: that
    /// is the answer of a path that does not say otherwise.
    /// </returns>
    bool TryReadStoredForDebugger(uint physicalAddress, int space, out byte value)
    {
        value = 0;
        return false;
    }
}
