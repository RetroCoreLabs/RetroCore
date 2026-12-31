//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Memory;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// Minimal contract for memory-access streaming consumed by debugger
    /// frontends. The concrete high-performance implementation
    /// (ring-buffered, zero-allocation) lives outside Abstractions — here
    /// we expose only the record hook that a bus implementation must call
    /// on every memory access when a streamer is attached.
    /// </summary>
    /// <remarks>
    /// <para><b>Per-access semantics — read before you consume.</b></para>
    /// <para>
    /// The bus emits ONE <see cref="RecordMemoryAccess(uint, uint, MemoryAccessType)"/> (or, for an access to a memory space, <see cref="RecordMemoryAccess(uint, uint, MemoryAccessType, int)"/>) call per
    /// CPU-initiated bus access, at the access's NATURAL WIDTH (8, 16,
    /// or 32 bits, decided by which <c>ReadMemory*</c> / <c>WriteMemory*</c>
    /// / <c>ReadIO*</c> / <c>WriteIO*</c> the CPU invoked). A misaligned or
    /// MMIO 16-bit fetch produces ONE record carrying the full 16-bit
    /// value, NOT two byte records. A 32-bit fetch produces ONE record
    /// carrying the full 32-bit value, NOT four byte records.
    /// </para>
    /// <para>
    /// <see cref="MemoryAccessEvent.Address"/> is the BASE address of the
    /// access; the access COVERS <c>address</c>..<c>address + width/8 - 1</c>.
    /// The width is implicit from how the CPU made the call — there is no
    /// width field on the event today. (If a consumer needs to disambiguate
    /// byte / word / long after the fact, the streamer implementation may
    /// stamp the width into <see cref="MemoryAccessType"/> in the future;
    /// the byte/word/long flag bits are reserved.)
    /// </para>
    /// <para>
    /// <b>What the contract is for.</b> The stream is the read / write /
    /// fetch / IO classification feed for combined static + runtime
    /// analysis: "which addresses were ever fetched as code, which were
    /// ever written as data, which were DMA'd, which are MMIO touched only
    /// by Debug reads." Consumers compose this with disassembly,
    /// symbol-table coverage, and watchpoint trees.
    /// </para>
    /// <para>
    /// <b>What the contract is NOT for.</b> Counting records-per-instruction
    /// or records-per-byte-touched. A consumer that needs byte granularity
    /// MUST decompose itself: walk the address range
    /// <c>address</c>..<c>address + width/8 - 1</c> based on its own
    /// knowledge of the access width. The bus does not double-record
    /// 16/32-bit accesses to preserve hot-path performance.
    /// </para>
    /// </remarks>
    public interface IMemoryStreamer
    {
        /// <summary>
        /// True when the streamer is actively recording. When false, callers should
        /// skip the RecordMemoryAccess call entirely to preserve zero-overhead-when-disabled.
        /// </summary>
        bool IsEnabled { get; }

        /// <summary>
        /// Record a single memory access. Must be safe to call millions of times per second.
        /// Implementations are expected to be lock-free / allocation-free on the hot path.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The bus calls this EXACTLY ONCE per CPU bus access, at the
        /// natural access width (8/16/32-bit). <paramref name="value"/>
        /// carries the FULL widened value; <paramref name="address"/> is
        /// the BASE address. See the type-level remarks on
        /// <see cref="IMemoryStreamer"/> for the full contract — in
        /// particular, this hook is NOT byte-granular for 16/32-bit
        /// accesses, and consumers that need per-byte coverage must
        /// decompose themselves.
        /// </para>
        /// </remarks>
        /// <param name="address">Physical base address of the access (memory) or port number (I/O).</param>
        /// <param name="value">Value read or written, widened to 32 bits — covers the full 8/16/32-bit width.</param>
        /// <param name="accessType">Nature of the access — Read/Write/Execute/IORead/IOWrite/DMA/Debug.</param>
        void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType);

        /// <summary>
        /// Record a single access to one of the bus's memory spaces. Same contract as the overload
        /// without a space, plus the space the access went to.
        /// </summary>
        /// <remarks>
        /// A bus with several memory spaces (the Sun on-board memory and on-board I/O spaces, the
        /// VME spaces, the MicroSPARC fetch and data spaces) can have the same address in more than
        /// one space: address 0 in on-board I/O is not address 0 in on-board memory. Without the
        /// space a trace cannot tell the two apart, so the bus calls this overload for every
        /// access to a space. The overload without a space is for a bus with one flat map, and
        /// records <see cref="MemoryAccessEvent.NoSpace"/>.
        /// </remarks>
        /// <param name="address">
        /// Physical base address of the access within <paramref name="space"/>.
        /// </param>
        /// <param name="value">
        /// Value read or written, widened to 32 bits — covers the full 8/16/32-bit width.
        /// </param>
        /// <param name="accessType">
        /// Nature of the access — Read/Write/Execute/IORead/IOWrite/DMA/Debug.
        /// </param>
        /// <param name="space">
        /// The bus's memory-space number (the index the machine configured the space at), 0 or more.
        /// </param>
        void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType, int space);

        /// <summary>
        /// Records an access that a chip made by itself, without the processor: a video chip that reads its picture, a
        /// memory card that copies.
        /// </summary>
        /// <remarks>
        /// A recorder that does not tell chips apart gets the access as any other, with
        /// <see cref="MemoryAccessType.DMA"/> added to its type.
        /// </remarks>
        /// <param name="address">
        /// Physical base address of the access.
        /// </param>
        /// <param name="value">
        /// Value read or written.
        /// </param>
        /// <param name="accessType">
        /// <see cref="MemoryAccessType.Read"/> or <see cref="MemoryAccessType.Write"/>.
        /// </param>
        /// <param name="space">
        /// The memory-space number, or <see cref="MemoryAccessEvent.NoSpace"/>.
        /// </param>
        /// <param name="chip">
        /// The number of the chip, from <see cref="ISystemBus.ChipsOnBus"/>.
        /// </param>
        void RecordChipAccess(uint address, uint value, MemoryAccessType accessType, int space, int chip)
        {
            if (space == MemoryAccessEvent.NoSpace) RecordMemoryAccess(address, value, accessType | MemoryAccessType.DMA);
            else RecordMemoryAccess(address, value, accessType | MemoryAccessType.DMA, space);
        }
    }
}
