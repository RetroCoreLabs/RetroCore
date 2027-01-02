//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.WesternDigital.SCSI.WD33C93
{
    /// <summary>
    /// The commands (data sheet, section 7.1). Bit 7 of the register is not part of the command.
    /// </summary>
    public enum WD33C93Command : byte
    {
        /// <summary>
        /// Start again, with the own ID register taken into use.
        /// </summary>
        Reset = 0x00,

        /// <summary>
        /// Stop the running command.
        /// </summary>
        Abort = 0x01,

        /// <summary>
        /// Raise ATN.
        /// </summary>
        AssertAtn = 0x02,

        /// <summary>
        /// Let go of ACK after a message or an unexpected byte.
        /// </summary>
        NegateAck = 0x03,

        /// <summary>
        /// Let go of the bus.
        /// </summary>
        Disconnect = 0x04,

        /// <summary>
        /// Select a target with ATN raised.
        /// </summary>
        SelectWithAtn = 0x06,

        /// <summary>
        /// Select a target.
        /// </summary>
        Select = 0x07,

        /// <summary>
        /// The whole SCSI command, with an Identify message.
        /// </summary>
        SelectWithAtnAndTransfer = 0x08,

        /// <summary>
        /// The whole SCSI command, without an Identify message.
        /// </summary>
        SelectAndTransfer = 0x09,

        /// <summary>
        /// Set the bit that asks for an interrupt when the target disconnects.
        /// </summary>
        SetIntermediateDisconnect = 0x0F,

        /// <summary>
        /// Move bytes in the phase the target has set.
        /// </summary>
        TransferInfo = 0x20
    }
}
