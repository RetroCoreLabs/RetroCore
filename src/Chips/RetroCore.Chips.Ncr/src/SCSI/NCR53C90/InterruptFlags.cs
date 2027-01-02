//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 29 to 34 and 39 to 44
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 12 to 31
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 13 to 35
//

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// Bits of the interrupt register (read address 05).
    /// </summary>
    /// <remarks>
    /// 53C90 data sheet pages 31 and 32.
    /// </remarks>
    [Flags]
    public enum InterruptFlags : byte
    {
        /// <summary>
        /// Selected as target without ATN.
        /// </summary>
        Selected = 0x01,

        /// <summary>
        /// Selected as target with ATN.
        /// </summary>
        SelectedWithATN = 0x02,

        /// <summary>
        /// Reselected as initiator.
        /// </summary>
        Reselected = 0x04,

        /// <summary>
        /// The command is done.
        /// </summary>
        FunctionComplete = 0x08,

        /// <summary>
        /// The other device asks for service.
        /// </summary>
        BusService = 0x10,

        /// <summary>
        /// The other device left the bus, or nobody answered a selection.
        /// </summary>
        Disconnect = 0x20,

        /// <summary>
        /// The command is unknown or belongs to another state.
        /// </summary>
        IllegalCommand = 0x40,

        /// <summary>
        /// The SCSI bus was reset.
        /// </summary>
        SCSIReset = 0x80,
    }
}
