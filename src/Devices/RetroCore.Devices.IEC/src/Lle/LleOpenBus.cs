//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.CPU.MOS6502;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// Addresses of a drive board where no chip answers. A read finds the byte that was on the data bus last
    /// (openbus programs of the C64 test collection, which pass on real 1541 drives); a write is lost.
    /// </summary>
    internal sealed class LleOpenBus : ChipBase, IMemoryDevice
    {
        /// <summary>Makes the empty range.</summary>
        /// <param name="startAddress">First address.</param>
        /// <param name="endAddress">Last address.</param>
        /// <param name="name">Name for diagnostics.</param>
        public LleOpenBus(uint startAddress, uint endAddress, string name)
        {
            StartAddress = startAddress;
            EndAddress = endAddress;
            Name = name;
        }

        /// <summary>
        /// The processor on this bus, which knows the last byte. Set once the board has one.
        /// </summary>
        public CpuMOS6502? Cpu { get; set; }

        /// <inheritdoc/>
        public uint StartAddress { get; }

        /// <inheritdoc/>
        public uint EndAddress { get; }

        /// <inheritdoc/>
        public uint Size => EndAddress - StartAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;

        /// <inheritdoc/>
        public override void Reset()
        {
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Cpu?.LastBusByte ?? 0xFF;

        /// <inheritdoc/>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
        }
    }
}
