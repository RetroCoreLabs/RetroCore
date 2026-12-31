//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   IBM, PC AT Technical Reference, 1502494, March 1984, volume 2, Fixed Disk and Diskette Adapter: Digital Input Register p.11 and 12, I/O addresses p.28 (3F7h read and write)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The digital input register as read; bits 6-0 belong to the fixed disk that is selected.
    /// </summary>
    [Flags]
    public enum AtDisketteInputBits : byte
    {
        /// <summary>
        /// Fixed disk drive select lines.
        /// </summary>
        [Description("Fixed disk drive select lines")]
        DriveSelect = 3 << 0,

        /// <summary>
        /// Fixed disk head select lines.
        /// </summary>
        [Description("Fixed disk head select lines")]
        HeadSelect = 15 << 2,

        /// <summary>
        /// Fixed disk write gate.
        /// </summary>
        [Description("Fixed disk write gate")]
        WriteGate = 1 << 6,

        /// <summary>
        /// The diskette has been changed or the door opened.
        /// </summary>
        [Description("The diskette has been changed or the door opened")]
        DisketteChange = 1 << 7,
    }
}
