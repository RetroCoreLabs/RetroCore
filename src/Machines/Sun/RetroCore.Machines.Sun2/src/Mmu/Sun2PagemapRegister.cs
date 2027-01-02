//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Sun;

namespace RetroCore.Machines.Sun2.Mmu
{
    /// <summary>
    /// FC=3 PGMAP chip wrapper — exposes the Sun-2 MMU's per-VPN page-table
    /// entries one byte at a time. Mapped into the Sun-2 machine's
    /// <c>ControlSpace</c> (FC=3) memory space.
    ///
    /// <para>Per <c>Emulated.HW/Sun/MMU/Sun2/HelperEnum.cs:20-33</c>, the
    /// low 4 bits of the FC=3 byte address select the register class. The
    /// pagemap consumes byte offsets 0..3:</para>
    /// <list type="bullet">
    ///   <item><description>0x0 → PTE byte 0 (bits 31:24, high byte)</description></item>
    ///   <item><description>0x1 → PTE byte 1 (bits 23:16)</description></item>
    ///   <item><description>0x2 → PTE byte 2 (bits 15:8)</description></item>
    ///   <item><description>0x3 → PTE byte 3 (bits 7:0, low byte)</description></item>
    /// </list>
    ///
    /// <para>The upper bits of the FC=3 address are the virtual address used
    /// to index the segmap → PMEG → page-map walk. <see cref="Sun2MMU"/>
    /// already exposes <c>ReadPagemapByte</c> / <c>WritePagemapByte</c>
    /// helpers that perform this walk using the USER context register (Sun-2
    /// hardware quirk).</para>
    ///
    /// <para><b>Sun-2 vs Sun-3 watch-out:</b> Sun-2 uses the LOW 4 bits of
    /// the FC=3 address to select register class. Sun-3 uses the upper 4
    /// bits — different decode order.</para>
    /// </summary>
    // NOTE on chip browser metadata (retrocore-chip-cli-decoration):
    // No [ChipRegisterMap] on purpose. The byte this window returns is not a
    // fixed register at a fixed offset: it is one byte of the page table
    // entry reached through the segmap walk for the virtual address bits of
    // the access, in the MMU's current USER context. chip.read reads
    // StartAddress + offset, which here means "byte (offset AND 3) of the PTE
    // for virtual address <offset> in whatever user context is current" -- a
    // flat register table would claim more than that. A raw
    // `chip.read "Sun-2 PGMAP" <offset>` still works and is side-effect free.
    [Chip(0,
        Name = "Sun-2 PGMAP",
        Description = "Sun-2 MMU page map window (FC=3, low nibble 0x0-0x3) -- one byte of the page table entry for a virtual address",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-2 Page map")]
    public sealed class Sun2PagemapRegister : ChipBase, IMemoryDevice
    {
        // Cover the full 24-bit Sun-2 virtual address window — every FC=3
        // access with low 4 bits ∈ {0..3} is a pagemap byte access on this
        // VA. MemoryMapper does first-match lookup against IsMappedAddress,
        // so the per-register filter below decides whether this chip claims
        // the access.
        private const uint Sun2VaMask = 0x00FF_FFFF;

        private readonly Sun2MMU _mmu;
        private ushort _memoryType;

        /// <summary>Construct a pagemap chip wrapper backed by the supplied <paramref name="mmu"/>.</summary>
        /// <param name="mmu">The MMU instance whose page-table entries this wrapper exposes.</param>
        public Sun2PagemapRegister(Sun2MMU mmu)
        {
            _mmu = mmu;
            Name = "Sun-2 PGMAP";
        }

        /// <inheritdoc/>
        public override void Reset() { /* state lives in Sun2MMU; reset there. */ }

        /// <inheritdoc/>
        public uint StartAddress => 0;

        /// <inheritdoc/>
        public uint EndAddress => Sun2VaMask;

        /// <inheritdoc/>
        public uint Size => Sun2VaMask + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
        {
            uint sel = address & 0x0F;
            return sel <= 0x03;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            int byteIndex = (int)(address & 0x03);
            return _mmu.ReadPagemapByte(address, byteIndex);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            int byteIndex = (int)(address & 0x03);
            _mmu.WritePagemapByte(address, byteIndex, value);
        }
    }
}
