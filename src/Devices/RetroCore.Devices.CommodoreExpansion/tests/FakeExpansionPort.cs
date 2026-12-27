//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base.Expansion;

namespace RetroCore.Devices.CommodoreExpansion.Tests
{
    /// <summary>
    /// A made-up computer side of the expansion port for the register tests: 64 KB of RAM a
    /// device reaches with its DMA calls, and the state of the IRQ line.
    /// </summary>
    internal sealed class FakeExpansionPort : ICommodoreExpansionPort
    {
        /// <summary>The computer's RAM.</summary>
        public byte[] Ram { get; } = new byte[0x10000];

        /// <summary>True while the device pulls IRQ.</summary>
        public bool IrqAsserted { get; private set; }

        /// <summary>How many bytes the device read from the RAM.</summary>
        public int ReadCount { get; private set; }

        /// <summary>How many bytes the device wrote to the RAM.</summary>
        public int WriteCount { get; private set; }

        /// <inheritdoc/>
        public byte ReadDmaRam(ushort address)
        {
            ReadCount++;
            return Ram[address];
        }

        /// <inheritdoc/>
        public void WriteDmaRam(ushort address, byte value)
        {
            WriteCount++;
            Ram[address] = value;
        }

        /// <inheritdoc/>
        /// <remarks>The made-up computer has RAM only, so the banked view is the RAM.</remarks>
        public byte ReadDmaBanked(ushort address) => ReadDmaRam(address);

        /// <inheritdoc/>
        /// <remarks>The made-up computer has RAM only, so the banked view is the RAM.</remarks>
        public void WriteDmaBanked(ushort address, byte value) => WriteDmaRam(address, value);

        /// <inheritdoc/>
        public void SetIrq(bool asserted)
        {
            IrqAsserted = asserted;
        }
    }
}
