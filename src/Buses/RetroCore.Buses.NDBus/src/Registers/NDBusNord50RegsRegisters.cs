//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-06.005.01 NORD-10 - NORD-50 Communication System, sections 2.2.1.1 and 2.2.2 (PDF pages 11 and 15) and appendix A (page 22)
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Data registers between the NORD-10 and the NORD-50, as word registers from the device number.
    /// </summary>
    public enum NDBusNord50DataRegister
    {
        /// <summary>
        /// Read right half of the program counter PC, IOX 60.
        /// </summary>
        [Description("Read right half of the program counter PC, IOX 60 (RRPC): bits 0-15")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadRightPc = 0,

        /// <summary>
        /// Write right half of the break point register 1 BP, IOX 61.
        /// </summary>
        [Description("Write right half of the break point register 1 BP, IOX 61 (WRBP): bits 0-15")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteRightBp = 1,

        /// <summary>
        /// Read left half of the program counter PC, IOX 62.
        /// </summary>
        [Description("Read left half of the program counter PC, IOX 62 (RLPC): bits 16-31")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadLeftPc = 2,

        /// <summary>
        /// Write left half of the break point register 1 BP, IOX 63.
        /// </summary>
        [Description("Write left half of the break point register 1 BP, IOX 63 (WLBP): bits 16-31")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteLeftBp = 3,

        /// <summary>
        /// Read right half of the simulated address register SA, IOX 64.
        /// </summary>
        [Description("Read right half of the simulated address register SA, IOX 64 (RRSA): bits 0-15")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadRightSa = 4,

        /// <summary>
        /// Write right half of the break point register 2 BQ, IOX 65.
        /// </summary>
        [Description("Write right half of the break point register 2 BQ, IOX 65 (WRBQ): bits 0-15")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteRightBq = 5,

        /// <summary>
        /// Read left half of the simulated address register SA, IOX 66.
        /// </summary>
        [Description("Read left half of the simulated address register SA, IOX 66 (RLSA): bits 16-31")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadLeftSa = 6,

        /// <summary>
        /// Write left half of the break point register 2 BQ, IOX 67.
        /// </summary>
        [Description("Write left half of the break point register 2 BQ, IOX 67 (WLBQ): bits 16-31")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteLeftBq = 7,

        /// <summary>
        /// Read right half of the test address register TA, IOX 70.
        /// </summary>
        [Description("Read right half of the test address register TA, IOX 70 (RRTA): bits 0-15")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadRightTa = 8,

        /// <summary>
        /// Write right half of the simulated address register SA, IOX 71.
        /// </summary>
        [Description("Write right half of the simulated address register SA, IOX 71 (WRSA): bits 0-15")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteRightSa = 9,

        /// <summary>
        /// Read left half of the test address register TA, IOX 72.
        /// </summary>
        [Description("Read left half of the test address register TA, IOX 72 (RLTA): bits 16-31")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadLeftTa = 10,

        /// <summary>
        /// Write left half of the simulated address register SA, IOX 73.
        /// </summary>
        [Description("Write left half of the simulated address register SA, IOX 73 (WLSA): bits 16-31")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteLeftSa = 11,

        /// <summary>
        /// Read right half of the test data register TD, IOX 74.
        /// </summary>
        [Description("Read right half of the test data register TD, IOX 74 (RRTD): bits 0-15")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadRightTd = 12,

        /// <summary>
        /// Write right half of the simulated data register SD, IOX 75.
        /// </summary>
        [Description("Write right half of the simulated data register SD, IOX 75 (WRSD): bits 0-15")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteRightSd = 13,

        /// <summary>
        /// Read left half of the test data register TD, IOX 76.
        /// </summary>
        [Description("Read left half of the test data register TD, IOX 76 (RLTD): bits 16-31")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadLeftTd = 14,

        /// <summary>
        /// Write left half of the simulated data register SD, IOX 77.
        /// </summary>
        [Description("Write left half of the simulated data register SD, IOX 77 (WLSD): bits 16-31")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteLeftSd = 15,
    }
}
