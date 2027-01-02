//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// The eight SCSI information-transfer phases, named from the MSG / C-D / I-O control bits.
    /// </summary>
    public enum ScsiPhase
    {
        /// <summary>
        /// Initiator → target data (no phase bits set).
        /// </summary>
        DataOut,

        /// <summary>
        /// Target → initiator data (I/O).
        /// </summary>
        DataIn,

        /// <summary>
        /// Initiator → target command descriptor block (C/D).
        /// </summary>
        Command,

        /// <summary>
        /// Target → initiator status byte (C/D + I/O).
        /// </summary>
        Status,

        /// <summary>
        /// Initiator → target message (MSG + C/D).
        /// </summary>
        MessageOut,

        /// <summary>
        /// Target → initiator message (MSG + C/D + I/O).
        /// </summary>
        MessageIn,

        /// <summary>
        /// An undefined phase-bit combination (4 or 5).
        /// </summary>
        Unknown
    }
}
