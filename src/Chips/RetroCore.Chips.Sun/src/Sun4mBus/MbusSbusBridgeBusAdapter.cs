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
    /// Bus adapter for the <see cref="MbusSbusBridge"/> register window: byte traffic in, word
    /// register accesses out.
    /// </summary>
    [Chip(0,
        Name = "SS10/SS20 MBus-to-SBus bridge",
        Description = "SPARCstation 10 / 20 MBus-to-SBus bridge registers at PA 0xF_E0000000: IOMMU control and base, SBus arbiter enable, module ID.",
        Manufacturer = "Sun Microsystems",
        PartNumber = "",
        Year = 1992)]
    [ChipRegisterMap(typeof(MbusSbusBridgeRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class MbusSbusBridgeBusAdapter : MmioRegisterAdapter
    {
        private readonly MbusSbusBridge _bridge;

        /// <summary>
        /// Creates the adapter for <paramref name="bridge"/> at <paramref name="baseAddress"/>.
        /// </summary>
        /// <param name="bridge">
        /// The bridge whose registers the window holds.
        /// </param>
        /// <param name="baseAddress">
        /// The bus address of offset 0 (bits 31:0; the machine picks the bus space).
        /// </param>
        public MbusSbusBridgeBusAdapter(MbusSbusBridge bridge, uint baseAddress)
            : base(baseAddress, MbusSbusBridge.WindowSize)
        {
            _bridge = bridge;
            Name = "MBus-to-SBus bridge";
        }

        /// <inheritdoc/>
        protected override uint ReadRegister(uint wordOffset) => _bridge.ReadRegister(wordOffset);

        /// <inheritdoc/>
        /// <remarks>
        /// No register built here has a read side effect.
        /// </remarks>
        protected override uint PeekRegister(uint wordOffset) => _bridge.ReadRegister(wordOffset);

        /// <inheritdoc/>
        protected override void WriteRegister(uint wordOffset, uint value) => _bridge.WriteRegister(wordOffset, value);
    }
}
