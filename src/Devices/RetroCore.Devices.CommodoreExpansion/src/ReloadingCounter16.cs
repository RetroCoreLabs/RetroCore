//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.CommodoreExpansion
{
    /// <summary>
    /// One register pair of the RAM Expansion Controller: a 16-bit counter that the transfer moves
    /// and the processor reads, and behind it a 16-bit start value that only the processor writes.
    /// </summary>
    /// <remarks>
    /// Source: "Technical Reference Documentation, Commodore RAM Expansion Unit Controller, 8726R1"
    /// by Wolfgang Moser, version 1.0, section 3.2, tested on real units:
    ///  - the processor's write goes to one half of the start value;
    ///  - the start value goes to the counter with all 16 bits at once, on every such write and at
    ///    the end of a transfer with autoload;
    ///  - a read gives the counter.
    /// So a write of one half after a transfer also puts the other half of the counter back.
    /// </remarks>
    internal struct ReloadingCounter16
    {
        /// <summary>
        /// What the processor reads and the transfer counts.
        /// </summary>
        public ushort Count;

        private ushort _start;

        /// <summary>
        /// Puts one value in the start value and the counter, as the reset line does.
        /// </summary>
        /// <param name="value">
        /// The value after a reset.
        /// </param>
        public void Reset(ushort value)
        {
            _start = value;
            Count = value;
        }

        /// <summary>
        /// The processor writes the low half.
        /// </summary>
        /// <param name="value">
        /// Bits 7-0.
        /// </param>
        public void WriteLow(byte value)
        {
            _start = (ushort)((_start & 0xFF00) | value);
            Reload();
        }

        /// <summary>
        /// The processor writes the high half.
        /// </summary>
        /// <param name="value">
        /// Bits 15-8.
        /// </param>
        public void WriteHigh(byte value)
        {
            _start = (ushort)((_start & 0x00FF) | (value << 8));
            Reload();
        }

        /// <summary>
        /// Moves the start value into the counter, all 16 bits.
        /// </summary>
        public void Reload()
        {
            Count = _start;
        }
    }
}
