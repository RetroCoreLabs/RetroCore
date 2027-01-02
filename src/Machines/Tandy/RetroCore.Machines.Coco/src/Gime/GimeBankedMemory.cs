//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Coco.Chips
{
    /// <summary>
    /// Bus facet exposing the GIME's banked RAM/ROM view over <c>$0000-$FEFF</c>.
    /// Every CPU read/write in that range is routed through the
    /// <see cref="Gime"/> MMU (and ROM gating) to its physical RAM array.
    /// </summary>
    /// <remarks>
    /// The I/O page (<c>$FF00-$FFFF</c>) is owned by the PIAs, the GIME register
    /// facet (<see cref="GimeRegisters"/>) and the reset-vector overlay — so this
    /// device deliberately stops at <c>$FEFF</c>.
    /// </remarks>
    // One face of a part that carries its maker and part number elsewhere: none is stated here.
    // "The MMU consists of a multiplexer and a 16 x 6-bit of RAM array", whose registers pick "the proper 8K segment of memory"
    // and "are divided into 2 sets, 8 registers per set", at $FFA0 to $FFAF: Color Computer 3 Service Manual (Tandy),
    // "Memory Management Unit (MMU)".
    [Chip(0,
        Name = "GIME memory view $0000-$FEFF",
        Description = "The RAM and ROM of the Color Computer 3 as the processor sees them through the eight 8 KB pages of the GIME's MMU.")]
    public sealed class GimeBankedMemory : ChipBase, IMemoryDevice
    {
        private const uint RangeStart = 0x0000;
        private const uint RangeEnd = 0xFEFF;

        private readonly Gime _gime;
        private ushort _memoryType;

        /// <summary>Construct the banked-memory facet over <paramref name="gime"/>.</summary>
        /// <param name="gime">The GIME that owns the physical RAM and MMU.</param>
        public GimeBankedMemory(Gime gime)
        {
            _gime = gime;
            Name = "GIME-RAM";
        }

        /// <inheritdoc/>
        public uint StartAddress => RangeStart;

        /// <inheritdoc/>
        public uint EndAddress => RangeEnd;

        /// <inheritdoc/>
        public uint Size => RangeEnd - RangeStart + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address <= RangeEnd;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _gime.ReadCpu((ushort)address);

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => _gime.WriteCpu((ushort)address, value);

        /// <inheritdoc/>
        public override void Reset()
        {
            // The GIME owns reset of the banking state; nothing device-local here.
        }
    }
}
