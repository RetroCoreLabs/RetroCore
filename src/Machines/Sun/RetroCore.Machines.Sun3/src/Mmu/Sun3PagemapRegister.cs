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
    /// FC=3 PGMAP chip wrapper -- exposes the Sun-3 MMU's per-page page-table
    /// entries (4096 x 32-bit PTEs) one byte at a time. Mapped into the Sun-3
    /// machine's <c>ControlSpace</c> (FC=3) memory space, register type
    /// <c>0x1</c> (upper nibble of the 32-bit FC=3 address).
    /// </summary>
    /// <remarks>
    /// <para>Per the briefing section "The four FC=3 chip wrappers", FC=3
    /// accesses with upper-4-bit value <c>0x1</c> read/write a single byte
    /// of the 32-bit PTE indexed by the lower 28 bits. The wrapper forwards
    /// to <see cref="Sun3MMU.ReadPagemapByte"/> /
    /// <see cref="Sun3MMU.WritePagemapByte"/>, which:</para>
    /// <list type="bullet">
    ///   <item><description>Walk segment-map -> PMEG -> PTE using the current context.</description></item>
    ///   <item><description>Use address bits [1:0] to select byte within the 32-bit PTE.</description></item>
    /// </list>
    ///
    /// <para><b>Sun-2 vs Sun-3 watch-out:</b> Sun-2 uses the LOW 4 bits of
    /// the FC=3 address to select register class. Sun-3 uses the UPPER 4
    /// bits -- different decode order.</para>
    /// </remarks>
    // NOTE on chip browser metadata (retrocore-chip-cli-decoration):
    // No [ChipRegisterMap] on purpose. The byte this window returns is one
    // byte of the page table entry reached by walking segment map -> PMEG ->
    // PTE with the virtual address bits of the access and the MMU's current
    // context. Which entry an offset reaches changes whenever the segment
    // map or the context changes, so a flat register table would be wrong.
    // A raw `chip.read "Sun-3 PGMAP" <offset>` still works and is
    // side-effect free (the read does not touch the REF/MOD bits).
    [Chip(0,
        Name = "Sun-3 PGMAP",
        Description = "Sun-3 MMU page map window (FC=3 type 0x1) -- one byte of the page table entry for a virtual address",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 Page map")]
    public sealed class Sun3PagemapRegister : ChipBase, IMemoryDevice
    {
        private const uint Type1WindowBase = 0x1000_0000u;
        private const uint Type1WindowEnd = 0x1FFF_FFFFu;

        private readonly Sun3MMU _mmu;
        private ushort _memoryType;

        /// <summary>Construct a pagemap chip wrapper backed by the supplied <paramref name="mmu"/>.</summary>
        /// <param name="mmu">The MMU instance whose page-table entries this wrapper exposes.</param>
        public Sun3PagemapRegister(Sun3MMU mmu)
        {
            _mmu = mmu;
            Name = "Sun-3 PGMAP";
        }

        /// <inheritdoc/>
        public override void Reset() { /* state lives in Sun3MMU; reset there. */ }

        /// <inheritdoc/>
        public uint StartAddress => Type1WindowBase;

        /// <inheritdoc/>
        public uint EndAddress => Type1WindowEnd;

        /// <inheritdoc/>
        public uint Size => Type1WindowEnd - Type1WindowBase + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => ((address >> 28) & 0xF) == 0x1;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _mmu.ReadPagemapByte(address);

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => _mmu.WritePagemapByte(address, value);
    }
}
