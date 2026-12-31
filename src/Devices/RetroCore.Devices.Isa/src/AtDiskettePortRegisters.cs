//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   IBM, PC AT Technical Reference, 1502494, March 1984, volume 2, Fixed Disk and Diskette Adapter: Digital Output Register p.11, Diskette Controller p.12, I/O addresses p.28
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Nec.Floppy.UPD765;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The diskette ports of the AT disk adapter below the control port, by their offset from 3F0h or 370h.
    /// </summary>
    public enum AtDisketteRegister
    {
        /// <summary>
        /// Digital output register.
        /// </summary>
        [Description("Digital output register: drive select, motors, reset, interrupt and DMA enable; write only on the IBM card, readable here")]
        [ChipRegisterBits(typeof(DigitalOutputRegister), Access = RegisterAccess.ReadWrite)]
        DigitalOutput = 2,

        /// <summary>
        /// Main status register of the uPD765.
        /// </summary>
        [Description("Main status register of the uPD765")]
        [ChipRegisterBits(typeof(MainStatusRegister), Access = RegisterAccess.ReadOnly)]
        MainStatus = 4,

        /// <summary>
        /// Data register of the uPD765, command, result or disk byte.
        /// </summary>
        [Description("Data register of the uPD765, command, result or disk byte; the read takes the next byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 5,
    }
}
