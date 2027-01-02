//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.WesternDigital.SCSI.WD33C93
{
    /// <summary>
    /// The values of the SCSI status register this chip can give (data sheet, section 6.2.19). For the
    /// values that end in the bus phase, the three lines MSG, C/D and I/O are added.
    /// </summary>
    public enum WD33C93Status : byte
    {
        /// <summary>
        /// Reset done.
        /// </summary>
        Reset = 0x00,

        /// <summary>
        /// Reset done, advanced features on.
        /// </summary>
        ResetAdvanced = 0x01,

        /// <summary>
        /// The target is selected.
        /// </summary>
        Selected = 0x11,

        /// <summary>
        /// Select-and-Transfer is done.
        /// </summary>
        SelectAndTransferDone = 0x16,

        /// <summary>
        /// Transfer Info is done; plus the phase the target asks for next.
        /// </summary>
        TransferDone = 0x18,

        /// <summary>
        /// A message byte came in; ACK is held.
        /// </summary>
        MessageInPaused = 0x20,

        /// <summary>
        /// A Save Data Pointer message came in during Select-and-Transfer; ACK is held.
        /// </summary>
        SaveDataPointer = 0x21,

        /// <summary>
        /// The selection was stopped by Abort.
        /// </summary>
        SelectAborted = 0x22,

        /// <summary>
        /// The transfer was stopped by Abort; plus the phase of the bus.
        /// </summary>
        TransferAborted = 0x28,

        /// <summary>
        /// The command does not exist or cannot be given now.
        /// </summary>
        InvalidCommand = 0x40,

        /// <summary>
        /// The target left the bus in the middle of a command.
        /// </summary>
        UnexpectedDisconnect = 0x41,

        /// <summary>
        /// No target answered.
        /// </summary>
        SelectTimeout = 0x42,

        /// <summary>
        /// The target asks for a phase the command does not expect; plus that phase.
        /// </summary>
        UnexpectedPhase = 0x48,

        /// <summary>
        /// The target left the bus.
        /// </summary>
        Disconnected = 0x85,

        /// <summary>
        /// The target raised REQ with no command running; plus the phase.
        /// </summary>
        ServiceRequired = 0x88
    }
}
