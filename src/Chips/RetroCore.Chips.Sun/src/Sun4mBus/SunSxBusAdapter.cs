//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// Puts the register window of a <see cref="SunSx"/> on the bus.
    /// </summary>
    [Chip(0,
        Name = "SX",
        Description = "Pixel processor of the SPARCstation 20: only its reset is built",
        Manufacturer = "Sun Microsystems",
        PartNumber = "SX")]
    [ChipRegisterMap(typeof(SunSxRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class SunSxBusAdapter : MmioRegisterAdapter
    {
        private readonly SunSx _sx;

        /// <summary>
        /// Creates the adapter for <paramref name="sx"/> at <paramref name="baseAddress"/>.
        /// </summary>
        /// <param name="sx">
        /// The SX whose registers the window holds.
        /// </param>
        /// <param name="baseAddress">
        /// The bus address of offset 0 (bits 31:0; the machine picks the bus space).
        /// </param>
        public SunSxBusAdapter(SunSx sx, uint baseAddress)
            : base(baseAddress, SunSx.WindowSize)
        {
            _sx = sx;
            Name = "SX";
        }

        /// <inheritdoc/>
        protected override uint ReadRegister(uint wordOffset) => _sx.ReadRegister(wordOffset);

        /// <inheritdoc/>
        /// <remarks>
        /// No register read is built, so a peek throws as a read does.
        /// </remarks>
        protected override uint PeekRegister(uint wordOffset) => _sx.ReadRegister(wordOffset);

        /// <inheritdoc/>
        protected override void WriteRegister(uint wordOffset, uint value) => _sx.WriteRegister(wordOffset, value);
    }
}
