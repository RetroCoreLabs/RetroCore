//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380-53C80 SCSI Interface Chip Design Manual (NCR Microelectronics, SP-1051, 3/86),
//   section 6 "Internal Registers", pages 10 to 17
//

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// Kinds of log lines the chip can write. Each kind is switched on by its bit in
    /// <c>NCR5380SCSI.Trace</c>.
    /// </summary>
    [Flags]
    public enum NCR5380Trace
    {
        /// <summary>
        /// No log lines.
        /// </summary>
        None = 0,

        /// <summary>
        /// Every register read and write.
        /// </summary>
        Registers = 1 << 0,

        /// <summary>
        /// Every byte moved by a DMA cycle.
        /// </summary>
        DmaData = 1 << 1,

        /// <summary>
        /// Every change of the lines the chip drives.
        /// </summary>
        BusSignals = 1 << 2,

        /// <summary>
        /// Arbitration, selection and the start and end of a DMA transfer.
        /// </summary>
        Phases = 1 << 3,

        /// <summary>
        /// Every cause that sets the interrupt latch, and its clearing.
        /// </summary>
        Interrupts = 1 << 4,

        /// <summary>
        /// Parity errors and loss of BSY.
        /// </summary>
        Errors = 1 << 5,

        /// <summary>
        /// Phases, interrupts and errors.
        /// </summary>
        Default = Phases | Interrupts | Errors,

        /// <summary>
        /// Every kind.
        /// </summary>
        All = Registers | DmaData | BusSignals | Phases | Interrupts | Errors,
    }
}
