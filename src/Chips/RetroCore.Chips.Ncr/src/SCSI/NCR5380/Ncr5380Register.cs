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

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// The eight register addresses of the NCR 5380. The value of each name is the address on the chip's
    /// three address lines.
    /// </summary>
    /// <remarks>
    /// Most addresses hold one register for reading and another for writing (design manual, page 10).
    /// </remarks>
    public enum Ncr5380Register : byte
    {
        /// <summary>
        /// Read: Current SCSI Data, the data lines as they are now. Write: Output Data.
        /// </summary>
        [Description("Read: the data lines of the SCSI bus now. Write: byte to put on them")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data = 0,

        /// <summary>
        /// Initiator Command.
        /// </summary>
        [Description("Control lines an initiator drives, and the result of the bus contest")]
        [ChipRegisterBits(typeof(Ncr5380InitiatorCommandBits), Access = RegisterAccess.ReadWrite)]
        InitiatorCommand = 1,

        /// <summary>
        /// Mode.
        /// </summary>
        [Description("Mode: transfers, checks and interrupts")]
        [ChipRegisterBits(typeof(Ncr5380ModeBits), Access = RegisterAccess.ReadWrite)]
        Mode = 2,

        /// <summary>
        /// Target Command.
        /// </summary>
        [Description("Phase lines a target drives, or the phase an initiator expects")]
        [ChipRegisterBits(typeof(Ncr5380TargetCommandBits), Access = RegisterAccess.ReadWrite)]
        TargetCommand = 3,

        /// <summary>
        /// Read: Current SCSI Bus Status. Write: Select Enable.
        /// </summary>
        [Description("Read: control lines of the SCSI bus now. Write: SCSI numbers that may select this chip")]
        [ChipRegisterBits(typeof(Ncr5380BusStatusBits), Access = RegisterAccess.ReadWrite)]
        CurrentStatusOrSelectEnable = 4,

        /// <summary>
        /// Read: Bus and Status. Write: Start DMA Send.
        /// </summary>
        [Description("Read: transfer state and errors. Write: starts sending with DMA")]
        [ChipRegisterBits(typeof(Ncr5380BusAndStatusBits), Access = RegisterAccess.ReadWrite)]
        BusAndStatusOrStartDmaSend = 5,

        /// <summary>
        /// Read: Input Data. Write: Start DMA Target Receive.
        /// </summary>
        [Description("Read: last byte taken in. Write: starts receiving with DMA as target")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        InputDataOrStartDmaTargetReceive = 6,

        /// <summary>
        /// Read: Reset Parity/Interrupts. Write: Start DMA Initiator Receive.
        /// </summary>
        [Description("Read: clears the interrupt and error bits. Write: starts receiving with DMA as initiator")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ResetParityIrqOrStartDmaInitiatorReceive = 7,
    }
}
