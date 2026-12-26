//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Memory
{
    /// <summary>
    /// Classification of a single bus access — the "what kind of access
    /// was this" axis of the <see cref="Diagnostics.IMemoryStreamer"/>
    /// stream. Drives combined static + runtime analysis: which addresses
    /// were ever fetched as code, ever written as data, ever touched only
    /// by a debugger probe, etc.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is a <b>classification</b>, not a <b>width</b>. The bus emits
    /// one streamer record per CPU bus access at the access's natural
    /// width (8/16/32-bit); the width is implicit from how the CPU
    /// invoked the bus and is NOT encoded in this enum. A 16-bit
    /// instruction fetch is one event with <see cref="Execute"/> flag
    /// set, carrying the full 16-bit value — not two byte events with
    /// half the value each.
    /// </para>
    /// <para>
    /// Consumers that need byte-granular coverage (e.g. "did the program
    /// EVER touch byte 0xFE0001?") MUST decompose accesses themselves
    /// based on their own knowledge of the access width — see the
    /// remarks on <see cref="Diagnostics.IMemoryStreamer"/>.
    /// </para>
    /// </remarks>
    [Flags]
    public enum MemoryAccessType : byte
    {
        /// <summary>Regular data read from memory.</summary>
        Read = 1 << 0,
        /// <summary>Regular data write to memory.</summary>
        Write = 1 << 1,
        /// <summary>Instruction fetch (execute-path read). Drives static-analysis coverage of "what is code vs. what is data".</summary>
        Execute = 1 << 3,
        /// <summary>Read from an I/O port (separate address space from memory on Z80/8080/x86/ND-100).</summary>
        IORead = 1 << 4,
        /// <summary>Write to an I/O port.</summary>
        IOWrite = 1 << 5,
        /// <summary>DMA-sourced access (not driven by the CPU). Distinguishable from regular Read/Write so DMA channels show up as their own coverage layer.</summary>
        DMA = 1 << 6,
        /// <summary>Debugger-initiated access that must not mutate device state. Consumers can filter Debug events out of "what did the program actually do" coverage.</summary>
        Debug = 1 << 7
    }
}
