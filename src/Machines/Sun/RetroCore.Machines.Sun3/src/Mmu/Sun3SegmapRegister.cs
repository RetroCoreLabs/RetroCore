//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Sun;

namespace RetroCore.Machines.Sun3.Mmu
{
    /// <summary>
    /// FC=3 SEGMAP chip wrapper -- exposes the Sun-3 MMU's per-segment PMEG
    /// numbers. Mapped into the Sun-3 machine's <c>ControlSpace</c> (FC=3)
    /// memory space, register type <c>0x2</c> (upper nibble of the 32-bit
    /// FC=3 address).
    /// </summary>
    /// <remarks>
    /// <para>Per the briefing section "The four FC=3 chip wrappers", FC=3
    /// accesses with upper-4-bit value <c>0x2</c> read/write the segment-map
    /// entry indexed by the lower 28 bits of the address (the virtual
    /// address). The wrapper forwards to <see cref="Sun3MMU.ReadSegmap"/> /
    /// <see cref="Sun3MMU.WriteSegmap"/>, which use the current context.</para>
    ///
    /// <para><b>Sun-2 vs Sun-3 watch-out:</b> Sun-2 uses the LOW 4 bits of
    /// the FC=3 address to select register class. Sun-3 uses the UPPER 4
    /// bits -- different decode order.</para>
    /// </remarks>
    // NOTE on chip browser metadata (retrocore-chip-cli-decoration):
    // No [ChipRegisterMap] on purpose. The byte this window returns is not a
    // fixed register at a fixed offset: it is the segment map entry picked by
    // the virtual address bits of the access AND the MMU's current context
    // register. chip.read reads StartAddress + offset, which here means
    // "segment N of whatever context is current" -- a flat register table
    // would claim more than that. A raw `chip.read "Sun-3 SEGMAP" <offset>`
    // still works and is side-effect free.
    [Chip(0,
        Name = "Sun-3 SEGMAP",
        Description = "Sun-3 MMU segment map window (FC=3 type 0x2) -- the PMEG number for a segment of the current context",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 Segment map")]
    public sealed class Sun3SegmapRegister : ChipBase, IMemoryDevice
    {
        private const uint Type2WindowBase = 0x2000_0000u;
        private const uint Type2WindowEnd = 0x2FFF_FFFFu;

        // Mask off the low 2 bits so multi-byte / mis-aligned reads land on
        // the same segment-index slot -- consistent with the briefing's
        // documented (address & 0x0FFFFFFC) decode and the legacy MMU dispatch.
        private const uint SegmapAddressMask = 0x0FFF_FFFCu;

        private readonly Sun3MMU _mmu;
        private ushort _memoryType;

        /// <summary>Construct a segmap chip wrapper backed by the supplied <paramref name="mmu"/>.</summary>
        /// <param name="mmu">The MMU instance whose segment map this wrapper exposes.</param>
        public Sun3SegmapRegister(Sun3MMU mmu)
        {
            _mmu = mmu;
            Name = "Sun-3 SEGMAP";
        }

        /// <inheritdoc/>
        public override void Reset() { /* state lives in Sun3MMU; reset there. */ }

        /// <inheritdoc/>
        public uint StartAddress => Type2WindowBase;

        /// <inheritdoc/>
        public uint EndAddress => Type2WindowEnd;

        /// <inheritdoc/>
        public uint Size => Type2WindowEnd - Type2WindowBase + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => ((address >> 28) & 0xF) == 0x2;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _mmu.ReadSegmap(address & SegmapAddressMask);

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => _mmu.WriteSegmap(address & SegmapAddressMask, value);
    }
}
