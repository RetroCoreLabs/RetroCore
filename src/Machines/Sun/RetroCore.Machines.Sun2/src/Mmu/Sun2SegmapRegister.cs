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
    /// FC=3 SEGMAP chip wrapper — exposes the Sun-2 MMU's per-segment PMEG
    /// numbers. Mapped into the Sun-2 machine's <c>ControlSpace</c> (FC=3)
    /// memory space.
    ///
    /// <para>Per <c>Emulated.HW/Sun/MMU/Sun2/HelperEnum.cs:20-33</c>, the
    /// low 4 bits of the FC=3 byte address select the register class. The
    /// segmap consumes byte offsets 4 and 5:</para>
    /// <list type="bullet">
    ///   <item><description>0x4 → segmap high byte (always 0 on Sun-2 — only 8-bit PMEG)</description></item>
    ///   <item><description>0x5 → segmap low byte (PMEG number, 0–255)</description></item>
    /// </list>
    ///
    /// <para>The upper bits of the FC=3 address are the virtual address used
    /// to index the segmap. <see cref="Sun2MMU.ReadSegmap"/> / <see
    /// cref="Sun2MMU.WriteSegmap"/> perform the lookup using the USER
    /// context register (Sun-2 hardware quirk).</para>
    /// </summary>
    // NOTE on chip browser metadata (retrocore-chip-cli-decoration):
    // No [ChipRegisterMap] on purpose. The byte this window returns is not a
    // fixed register at a fixed offset: it is the segment map entry picked by
    // the virtual address bits of the access AND the MMU's current USER
    // context register. chip.read reads StartAddress + offset, which here
    // means "the PMEG of the segment holding virtual address <offset> in
    // whatever user context is current" (offset low nibble 0x5) -- a flat
    // register table would claim more than that. A raw
    // `chip.read "Sun-2 SEGMAP" <offset>` still works and is side-effect free.
    [Chip(0,
        Name = "Sun-2 SEGMAP",
        Description = "Sun-2 MMU segment map window (FC=3, low nibble 0x4/0x5) -- the PMEG number for a segment of the current user context",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-2 Segment map")]
    public sealed class Sun2SegmapRegister : ChipBase, IMemoryDevice
    {
        private const uint Sun2VaMask = 0x00FF_FFFF;

        private readonly Sun2MMU _mmu;
        private ushort _memoryType;

        /// <summary>Construct a segmap chip wrapper backed by the supplied <paramref name="mmu"/>.</summary>
        public Sun2SegmapRegister(Sun2MMU mmu)
        {
            _mmu = mmu;
            Name = "Sun-2 SEGMAP";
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
            return sel == 0x04 || sel == 0x05;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint sel = address & 0x0F;
            // 0x4 = high byte (always 0 on Sun-2); 0x5 = low byte = PMEG.
            if (sel == 0x04) return 0;
            return _mmu.ReadSegmap(address);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint sel = address & 0x0F;
            // High byte (0x4) writes are silently ignored — always 0 on Sun-2.
            if (sel == 0x04) return;
            _mmu.WriteSegmap(address, value);
        }
    }
}
