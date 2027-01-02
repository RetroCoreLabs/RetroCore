//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// Where a supervisor access goes when the NF bit suppressed its fault.
    /// </summary>
    /// <remarks>
    /// TMS390S10 guide 4.0.5.1: with NF set, "the supervisor accesses which cause exceptions will
    /// not be signaled to the processor (will be captured in the SFSR)". The access happens as far
    /// as the processor can tell, but nothing is read or written. The guide does not say what such
    /// a load returns. ASSUMPTION, not a documented value: it reads 0, the value the CPU memory
    /// interface also gives a faulted load; a store is dropped. See BUGS.md.
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // The NF bit: SPARCclassic Engine OEM Technical Manual, Part Two, microSPARC Reference (801-3137-10, April 1993), section
    // 4.0.5.1, the words quoted in the remarks. That a load gets 0 is the choice of this program, as the remarks say.
    [Chip(0,
        Name = "No-fault access sink (microSPARC)",
        Description = "Where a supervisor access goes when the NF bit of the MMU held back its fault: nothing is read or written, and a load gets 0.")]
    public sealed class MicroSparcNoFaultSink : ChipBase, IMemoryDevice
    {
        /// <summary>
        /// Creates the sink.
        /// </summary>
        public MicroSparcNoFaultSink()
        {
            Name = "microSPARC NF sink";
        }

        /// <inheritdoc/>
        public uint StartAddress => 0;

        /// <inheritdoc/>
        public uint EndAddress => MicroSparcMemorySystem.MemorySpaceEnd - 1;

        /// <inheritdoc/>
        public uint Size => MicroSparcMemorySystem.MemorySpaceEnd;

        /// <summary>
        /// Memory-type tag.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address < MicroSparcMemorySystem.MemorySpaceEnd;

        /// <summary>
        /// No state.
        /// </summary>
        public override void Reset() { }

        /// <summary>
        /// A suppressed load.
        /// </summary>
        /// <param name="address">
        /// The physical address, ignored.
        /// </param>
        /// <returns>
        /// 0.
        /// </returns>
        public byte ReadByte(uint address) => 0;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <summary>
        /// A suppressed store.
        /// </summary>
        /// <param name="address">
        /// The physical address, ignored.
        /// </param>
        /// <param name="value">
        /// The byte, dropped.
        /// </param>
        public void WriteByte(uint address, byte value)
        {
        }
    }
}
