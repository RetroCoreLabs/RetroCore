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
    /// Puts the register window of a <see cref="SunEccMemoryController"/> on the bus.
    /// </summary>
    [Chip(0,
        Name = "ECC memory controller",
        Description = "Memory controller of the SPARCstation 10 and 20: refresh, error check and correct",
        Manufacturer = "Sun Microsystems",
        PartNumber = "EMC")]
    [ChipRegisterMap(typeof(SunEccMemoryRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class SunEccMemoryControllerBusAdapter : MmioRegisterAdapter
    {
        private readonly SunEccMemoryController _controller;

        /// <summary>
        /// Creates the adapter for <paramref name="controller"/> at <paramref name="baseAddress"/>.
        /// </summary>
        /// <param name="controller">
        /// The memory controller whose registers the window holds.
        /// </param>
        /// <param name="baseAddress">
        /// The bus address of offset 0 (bits 31:0; the machine picks the bus space).
        /// </param>
        public SunEccMemoryControllerBusAdapter(SunEccMemoryController controller, uint baseAddress)
            : base(baseAddress, SunEccMemoryController.WindowSize)
        {
            _controller = controller;
            Name = "ECC memory controller";
        }

        /// <inheritdoc/>
        protected override uint ReadRegister(uint wordOffset) => _controller.ReadRegister(wordOffset);

        /// <inheritdoc/>
        /// <remarks>
        /// No register built here has a read side effect.
        /// </remarks>
        protected override uint PeekRegister(uint wordOffset) => _controller.ReadRegister(wordOffset);

        /// <inheritdoc/>
        protected override void WriteRegister(uint wordOffset, uint value) => _controller.WriteRegister(wordOffset, value);
    }
}
