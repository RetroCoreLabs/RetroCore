//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The internal ID register of the DMA2 (NCR89C100): the word 0xFE810103, read only.
    /// </summary>
    /// <remarks>
    /// NCR89C100 data manual, "SBus Identification" (page 3-12): "hardwired to the 32-bit value
    /// 0xfe810103". Bytes and halfwords can be read too, and the whole 4 MB of the ID field reads
    /// the same word (notes of its register table). A store changes nothing: the power-on test of
    /// the SS10 boot PROM (OBP 2.25, offset 0x7280) checks both.
    /// </remarks>
    [Chip(0, Name = "DMA2 ID", Description = "Identity word of the DMA2 chip", Manufacturer = "NCR", PartNumber = "NCR89C100")]
    [ChipRegisterMap(typeof(Dma2IdRegisterMap), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class Dma2IdRegister : IMemoryDevice
    {
        /// <summary>
        /// The size of the ID field.
        /// </summary>
        public const uint FieldSize = 0x40_0000;

        private const uint Identity = 0xFE81_0103u;

        /// <summary>
        /// Creates the register.
        /// </summary>
        /// <param name="start">
        /// The first address of the ID field.
        /// </param>
        public Dma2IdRegister(uint start)
        {
            StartAddress = start;
        }

        /// <inheritdoc/>
        public string Name => "DMA2 ID";

        /// <inheritdoc/>
        public string ChipType => nameof(Dma2IdRegister);

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public uint StartAddress { get; }

        /// <inheritdoc/>
        public uint EndAddress => StartAddress + FieldSize - 1;

        /// <inheritdoc/>
        public uint Size => FieldSize;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public void Reset()
        {
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
        {
            return address - StartAddress < FieldSize;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            return PeekByte(address);
        }

        /// <inheritdoc/>
        public byte PeekByte(uint address)
        {
            return (byte)(Identity >> (int)((3 - (address & 3)) * 8));
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
        }
    }
}
