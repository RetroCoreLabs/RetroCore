//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   T5900FC DBRI data sheet, pages 17 to 21 (tables 7 to 11)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Bits of REG0.
    /// </summary>
    [Flags]
    public enum SunDbriReg0Bits : uint
    {
        /// <summary>
        /// R: resets the chip; clears itself.
        /// </summary>
        [Description("R: resets the chip; clears itself")]
        SoftReset = 1u << 0,

        /// <summary>
        /// H: stops transfers of long data pipes.
        /// </summary>
        [Description("H: stops transfers of long data pipes")]
        Halt = 1u << 1,

        /// <summary>
        /// D: stops all transfers to and from memory.
        /// </summary>
        [Description("D: stops all transfers to and from memory")]
        DisableMaster = 1u << 2,

        /// <summary>
        /// F: forces the sanity timer to run out.
        /// </summary>
        [Description("F: forces the sanity timer to run out")]
        ForceTimeout = 1u << 3,

        /// <summary>
        /// C: turns on the CHI interface, used for sound.
        /// </summary>
        [Description("C: turns on the CHI interface, used for sound")]
        EnableChi = 1u << 4,

        /// <summary>
        /// N: turns on the ISDN network side.
        /// </summary>
        [Description("N: turns on the ISDN network side")]
        EnableNt = 1u << 5,

        /// <summary>
        /// T: turns on the ISDN telephone side.
        /// </summary>
        [Description("T: turns on the ISDN telephone side")]
        EnableTe = 1u << 6,

        /// <summary>
        /// X: holds the sanity timer in reset.
        /// </summary>
        [Description("X: holds the sanity timer in reset")]
        DisableSanityTimer = 1u << 7,

        /// <summary>
        /// E: allows bursts of 8 words.
        /// </summary>
        [Description("E: allows bursts of 8 words")]
        Burst8 = 1u << 12,

        /// <summary>
        /// S: allows bursts of 16 words.
        /// </summary>
        [Description("S: allows bursts of 16 words")]
        Burst16 = 1u << 13,

        /// <summary>
        /// G: allows bursts of 4 words.
        /// </summary>
        [Description("G: allows bursts of 4 words")]
        Burst4 = 1u << 14,

        /// <summary>
        /// P: the command list is being carried out.
        /// </summary>
        [Description("P: the command list is being carried out")]
        CommandQueueValid = 1u << 15,
    }

    /// <summary>
    /// Bits of REG2.
    /// </summary>
    [Flags]
    public enum SunDbriReg2Bits : uint
    {
        /// <summary>
        /// State of pins PIO3 to PIO0.
        /// </summary>
        [Description("State of pins PIO3 to PIO0")]
        Pins = 0x0000000Fu,

        /// <summary>
        /// Which of the four pins the chip drives itself.
        /// </summary>
        [Description("Which of the four pins the chip drives itself")]
        DrivePins = 0x000000F0u,
    }
}
