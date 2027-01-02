//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380 SCSI Interface Chip Design Manual, sections 6.1 to 6.9
//   NCR 53C80 data sheet for the last-byte-sent bit, which only that version of the chip has
//

using System.ComponentModel;

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// Bits of the mode register.
    /// </summary>
    [Flags]
    public enum Ncr5380ModeBits : byte
    {
        /// <summary>
        /// Take part in the contest for the bus.
        /// </summary>
        [Description("Take part in the contest for the bus")]
        Arbitrate = 1 << 0,

        /// <summary>
        /// Data is moved with DMA.
        /// </summary>
        [Description("Data is moved with DMA")]
        DmaMode = 1 << 1,

        /// <summary>
        /// A lost busy line interrupts.
        /// </summary>
        [Description("A lost busy line interrupts")]
        MonitorBusy = 1 << 2,

        /// <summary>
        /// The end of a DMA transfer interrupts.
        /// </summary>
        [Description("The end of a DMA transfer interrupts")]
        EopInterrupt = 1 << 3,

        /// <summary>
        /// A parity error interrupts.
        /// </summary>
        [Description("A parity error interrupts")]
        ParityInterrupt = 1 << 4,

        /// <summary>
        /// Parity of received bytes is checked.
        /// </summary>
        [Description("Parity of received bytes is checked")]
        CheckParity = 1 << 5,

        /// <summary>
        /// Role on the bus: 1 = target, 0 = initiator.
        /// </summary>
        [Description("Role on the bus: 1 = target, 0 = initiator")]
        Target = 1 << 6,

        /// <summary>
        /// DMA request stays on for a whole block.
        /// </summary>
        [Description("DMA request stays on for a whole block")]
        BlockModeDma = 1 << 7,
    }
}
