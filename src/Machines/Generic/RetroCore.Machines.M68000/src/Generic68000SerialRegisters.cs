//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Generic68000Serial.cs; the console addresses are those of Tiny BASIC for the 68000, version 1.2. This is not a real chip, there is no data sheet
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.M68000
{
    /// <summary>
    /// Registers of the console port.
    /// </summary>
    public enum Generic68000SerialRegister
    {
        /// <summary>
        /// Always 0xFF: a character can be sent.
        /// </summary>
        [Description("Always 0xFF: a character can be sent")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        TransmitReady = 0,

        /// <summary>
        /// Character to send.
        /// </summary>
        [Description("Character to send")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        TransmitData = 1,

        /// <summary>
        /// 0xFF = a character is waiting, 0 = none.
        /// </summary>
        [Description("0xFF = a character is waiting, 0 = none")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReceiveReady = 2,

        /// <summary>
        /// The waiting character; a read takes it.
        /// </summary>
        [Description("The waiting character; a read takes it")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReceiveData = 3,
    }
}
