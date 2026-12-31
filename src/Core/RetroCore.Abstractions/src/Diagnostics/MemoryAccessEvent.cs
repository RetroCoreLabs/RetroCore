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
    /// Zero-allocation record of a single memory / I/O access. Consumed in
    /// batches by streaming debugger frontends via
    /// <see cref="IMemoryStreamer"/>. Declared <c>readonly struct</c> so it
    /// can live inside a ring buffer without per-event GC pressure.
    /// </summary>
    /// <remarks>
    /// One event per CPU bus access, at the access's natural width
    /// (8/16/32-bit). A 16-bit fetch is ONE event carrying the full
    /// 16-bit value at the base address — not two byte events covering
    /// <see cref="Address"/> and <see cref="Address"/>+1. See the
    /// type-level remarks on <see cref="IMemoryStreamer"/> for the full
    /// contract.
    /// </remarks>
    public readonly struct MemoryAccessEvent
    {
        /// <summary>Physical address (for memory access) or port number (for I/O access). This is the BASE address of the access; the access covers <c>Address</c>..<c>Address + width/8 - 1</c> where the width is implicit from how the CPU invoked the bus.</summary>
        public readonly uint Address;

        /// <summary>Value read or written, widened to 32 bits — carries the FULL 8/16/32-bit value, not just the byte at <see cref="Address"/>.</summary>
        public readonly uint Value;

        /// <summary>Classification of the access — Read/Write/Execute/IORead/IOWrite/DMA/Debug. Drives static + runtime analysis (which addresses were ever fetched as code vs. written as data, etc.). Does NOT encode the access width — that is consumer-side knowledge.</summary>
        public readonly MemoryAccessType AccessType;

        /// <summary>
        /// The bus's memory-space number the access went to (the index the machine configured the
        /// space at), or <see cref="NoSpace"/> for a bus with one flat map and for port accesses.
        /// The same address in two spaces is two different places, so a consumer that keys on
        /// <see cref="Address"/> alone must check this as well on a machine with spaces.
        /// </summary>
        public readonly int Space;

        /// <summary>
        /// The number of the chip that made the access, from <see cref="ISystemBus.ChipsOnBus"/>; 0 for the processor.
        /// </summary>
        public readonly int Chip;

        /// <summary>
        /// The <see cref="Space"/> value of an access that went to no memory space: a flat bus, or a port.
        /// </summary>
        public const int NoSpace = -1;

        /// <summary>
        /// Construct a record of an access on a bus with one flat map, or of a port access.
        /// </summary>
        /// <param name="address">
        /// Base address or port number.
        /// </param>
        /// <param name="value">
        /// Value read or written.
        /// </param>
        /// <param name="accessType">
        /// Nature of the access.
        /// </param>
        public MemoryAccessEvent(uint address, uint value, MemoryAccessType accessType)
            : this(address, value, accessType, NoSpace)
        {
        }

        /// <summary>
        /// Construct a record of an access to one memory space.
        /// </summary>
        /// <param name="address">
        /// Base address within the space.
        /// </param>
        /// <param name="value">
        /// Value read or written.
        /// </param>
        /// <param name="accessType">
        /// Nature of the access.
        /// </param>
        /// <param name="space">
        /// The space number, or <see cref="NoSpace"/>.
        /// </param>
        public MemoryAccessEvent(uint address, uint value, MemoryAccessType accessType, int space)
            : this(address, value, accessType, space, 0)
        {
        }

        /// <summary>
        /// Construct a record of an access that a chip made by itself.
        /// </summary>
        /// <param name="address">
        /// Base address within the space.
        /// </param>
        /// <param name="value">
        /// Value read or written.
        /// </param>
        /// <param name="accessType">
        /// Nature of the access.
        /// </param>
        /// <param name="space">
        /// The space number, or <see cref="NoSpace"/>.
        /// </param>
        /// <param name="chip">
        /// The number of the chip, 0 for the processor.
        /// </param>
        public MemoryAccessEvent(uint address, uint value, MemoryAccessType accessType, int space, int chip)
        {
            Chip = chip;
            Address = address;
            Value = value;
            AccessType = accessType;
            Space = space;
        }

        /// <summary>String rendering for diagnostic output.</summary>
        public override string ToString() => Space == NoSpace
            ? $"{AccessType} ${Address:X4} = ${Value:X2}"
            : $"{AccessType} space {Space} ${Address:X4} = ${Value:X2}";
    }
}
