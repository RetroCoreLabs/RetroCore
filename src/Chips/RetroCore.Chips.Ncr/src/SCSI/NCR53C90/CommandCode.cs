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
    /// Command codes, bits 6 to 0 of the command register.
    /// </summary>
    /// <remarks>
    /// 53C90 data sheet page 30 (command table); 53C90A manual page 24 (table 19) and page 28
    /// (reset ATN); 53C94 data sheet page 28 (table 19).
    /// </remarks>
    public enum CommandCode : byte
    {
        /// <summary>
        /// No operation.
        /// </summary>
        NOP = 0x00,

        /// <summary>
        /// Empty the FIFO.
        /// </summary>
        FlushFIFO = 0x01,

        /// <summary>
        /// Reset the chip.
        /// </summary>
        ResetChip = 0x02,

        /// <summary>
        /// Reset the SCSI bus.
        /// </summary>
        ResetSCSIBus = 0x03,

        /// <summary>
        /// Target: stop a DMA transfer. Not on the first 53C90.
        /// </summary>
        TargetAbortDMA = 0x04,

        /// <summary>
        /// Initiator: transfer information in the phase the target asks for.
        /// </summary>
        TransferInfo = 0x10,

        /// <summary>
        /// Initiator: receive the status byte and the message byte.
        /// </summary>
        InitiatorCommandComplete = 0x11,

        /// <summary>
        /// Initiator: release ACK after a message.
        /// </summary>
        MessageAccepted = 0x12,

        /// <summary>
        /// Initiator: send zero bytes or throw received bytes away.
        /// </summary>
        TransferPad = 0x18,

        /// <summary>
        /// Initiator: assert ATN.
        /// </summary>
        SetATN = 0x1A,

        /// <summary>
        /// Initiator: release ATN. Not on the first 53C90.
        /// </summary>
        ResetATN = 0x1B,

        /// <summary>
        /// Target: send message bytes.
        /// </summary>
        SendMessage = 0x20,

        /// <summary>
        /// Target: send status bytes.
        /// </summary>
        SendStatus = 0x21,

        /// <summary>
        /// Target: send data bytes.
        /// </summary>
        SendData = 0x22,

        /// <summary>
        /// Target: send two message bytes and leave the bus.
        /// </summary>
        DisconnectSequence = 0x23,

        /// <summary>
        /// Target: send status and message and leave the bus.
        /// </summary>
        TerminateSequence = 0x24,

        /// <summary>
        /// Target: send status and message and stay on the bus.
        /// </summary>
        TargetCommandComplete = 0x25,

        /// <summary>
        /// Target: leave the bus.
        /// </summary>
        Disconnect = 0x27,

        /// <summary>
        /// Target: receive message bytes.
        /// </summary>
        ReceiveMessage = 0x28,

        /// <summary>
        /// Target: receive command bytes.
        /// </summary>
        ReceiveCommand = 0x29,

        /// <summary>
        /// Target: receive data bytes.
        /// </summary>
        ReceiveData = 0x2A,

        /// <summary>
        /// Target: receive a whole command block, its length taken from the first byte.
        /// </summary>
        ReceiveCommandSequence = 0x2B,

        /// <summary>
        /// Disconnected: reselect an initiator.
        /// </summary>
        Reselect = 0x40,

        /// <summary>
        /// Disconnected: select a target and send the command block.
        /// </summary>
        SelectWithoutATN = 0x41,

        /// <summary>
        /// Disconnected: select a target with ATN, send one message byte and the command block.
        /// </summary>
        SelectWithATN = 0x42,

        /// <summary>
        /// Disconnected: select a target with ATN, send one message byte and stop.
        /// </summary>
        SelectWithATNAndStop = 0x43,

        /// <summary>
        /// Disconnected: answer when another device selects or reselects the chip.
        /// </summary>
        EnableSelectionReselection = 0x44,

        /// <summary>
        /// Disconnected: do not answer a selection or reselection any more.
        /// </summary>
        DisableSelectionReselection = 0x45,

        /// <summary>
        /// Disconnected: select a target with ATN, send three message bytes and the command
        /// block. Not on the first 53C90.
        /// </summary>
        SelectWithATN3 = 0x46,
    }
}
