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
    /// Bus facet exposing the GIME control / MMU / palette registers over
    /// <c>$FF90-$FFBF</c>. Reads and writes are routed to the <see cref="Gime"/>
    /// register file. This is the GIME's bus-visible register face — it carries
    /// the chip-browser identity and register map for the whole GIME.
    /// </summary>
    [Chip(14_318_180,
        Name = "GIME TCC1014",
        Description = "Graphics Interrupt Memory Enhancer — banking MMU + enhanced video + interrupt/timer (control registers $FF90-$FFBF)",
        Manufacturer = "Tandy",
        PartNumber = "TCC1014",
        Year = 1986)]
    [ChipRegisterMap(typeof(GimeRegister))]
    [ChipIndirectRegisterMap(typeof(GimeWrittenRegister), RegionName = "Written")]
    public sealed class GimeRegisters : ChipBase, IMemoryDevice, IIndirectRegisterFile
    {
        private const uint RangeStart = 0xFF90;
        private const uint RangeEnd = 0xFFBF;

        // Reading these two registers acknowledges (clears) the interrupt latch.
        private const uint IrqAckAddress = 0xFF92;
        private const uint FirqAckAddress = 0xFF93;

        private readonly Gime _gime;
        private ushort _memoryType;

        /// <summary>Construct the register facet over <paramref name="gime"/>.</summary>
        /// <param name="gime">The GIME whose registers this facet exposes.</param>
        public GimeRegisters(Gime gime)
        {
            _gime = gime;
            Name = "GIME TCC1014";
        }

        /// <inheritdoc/>
        public uint StartAddress => RangeStart;

        /// <inheritdoc/>
        public uint EndAddress => RangeEnd;

        /// <inheritdoc/>
        public uint Size => RangeEnd - RangeStart + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= RangeStart && address <= RangeEnd;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _gime.ReadRegister(address);

        /// <summary>
        /// Debug-safe peek. Reading <c>$FF92</c> / <c>$FF93</c> on the live path
        /// acknowledges (clears) the interrupt latch, so the debugger peek must
        /// NOT route through <see cref="ReadByte"/> for those two addresses.
        /// </summary>
        /// <param name="address">Address to peek.</param>
        /// <returns>The register value; for the two ack registers the sources that have fired, which stay as they are.</returns>
        public override byte PeekByte(uint address)
        {
            if (address == IrqAckAddress) return (byte)_gime.PendingIrq;
            if (address == FirqAckAddress) return (byte)_gime.PendingFirq;
            return _gime.ReadRegister(address);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Which sources may interrupt: a program can write that, and reads the sources that have fired at the same address.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0) return 0;
            switch ((GimeWrittenRegister)registerIndex)
            {
                case GimeWrittenRegister.IrqEnable: return _gime.IrqSources;
                case GimeWrittenRegister.FirqEnable: return _gime.FirqSources;
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => _gime.WriteRegister(address, value);

        /// <inheritdoc/>
        public override void Reset()
        {
            // The GIME owns register reset; nothing device-local here.
        }
    }
}
