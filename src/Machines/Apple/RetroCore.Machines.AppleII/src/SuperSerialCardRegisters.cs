//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Apple IIe Technical Reference Manual, appendix H, table H-10: Address Register Bits Interpretation
//   Super Serial Card Installation and Operating Manual, the address list ($C081, $C082 and $C088-$C08B plus the slot)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// Switch registers of the Super Serial Card.
    /// </summary>
    public enum SuperSerialCardRegister
    {
        /// <summary>
        /// Switch block 1, 0 is on.
        /// </summary>
        [Description("Switch block 1, 0 is on")]
        [ChipRegisterBits(typeof(SuperSerialSwitches1Bits), Access = RegisterAccess.ReadOnly)]
        Switches1 = 1,

        /// <summary>
        /// Switch block 2 and the CTS line, 0 is on.
        /// </summary>
        [Description("Switch block 2 and the CTS line, 0 is on")]
        [ChipRegisterBits(typeof(SuperSerialSwitches2Bits), Access = RegisterAccess.ReadOnly)]
        Switches2 = 2,
    }

    /// <summary>
    /// Switch block 1; a switch that is on reads 0.
    /// </summary>
    [Flags]
    public enum SuperSerialSwitches1Bits : byte
    {
        /// <summary>
        /// Switch 1-6 off, bit 0.
        /// </summary>
        [Description("Switch 1-6 off, bit 0: mode, with switch 5")]
        Switch6 = 1 << 0,

        /// <summary>
        /// Switch 1-5 off, bit 1.
        /// </summary>
        [Description("Switch 1-5 off, bit 1: mode, with switch 6")]
        Switch5 = 1 << 1,

        /// <summary>
        /// Switch 1-4 off, bit 4.
        /// </summary>
        [Description("Switch 1-4 off, bit 4: baud rate")]
        Switch4 = 1 << 4,

        /// <summary>
        /// Switch 1-3 off, bit 5.
        /// </summary>
        [Description("Switch 1-3 off, bit 5: baud rate")]
        Switch3 = 1 << 5,

        /// <summary>
        /// Switch 1-2 off, bit 6.
        /// </summary>
        [Description("Switch 1-2 off, bit 6: baud rate")]
        Switch2 = 1 << 6,

        /// <summary>
        /// Switch 1-1 off, bit 7.
        /// </summary>
        [Description("Switch 1-1 off, bit 7: baud rate")]
        Switch1 = 1 << 7,
    }

    /// <summary>
    /// Switch block 2; a switch that is on reads 0.
    /// </summary>
    [Flags]
    public enum SuperSerialSwitches2Bits : byte
    {
        /// <summary>
        /// Clear To Send, bit 0.
        /// </summary>
        [Description("Clear To Send, bit 0: 0 when the line is true")]
        NotClearToSend = 1 << 0,

        /// <summary>
        /// Switch 2-5 off, bit 1.
        /// </summary>
        [Description("Switch 2-5 off, bit 1: no line feed after a return")]
        Switch5 = 1 << 1,

        /// <summary>
        /// Switch 2-4 off, bit 2.
        /// </summary>
        [Description("Switch 2-4 off, bit 2: line width or parity")]
        Switch4 = 1 << 2,

        /// <summary>
        /// Switch 2-3 off, bit 3.
        /// </summary>
        [Description("Switch 2-3 off, bit 3: line width or parity")]
        Switch3 = 1 << 3,

        /// <summary>
        /// Switch 2-2 off, bit 5.
        /// </summary>
        [Description("Switch 2-2 off, bit 5: delay after a return, or data bits")]
        Switch2 = 1 << 5,

        /// <summary>
        /// Switch 2-1 off, bit 7.
        /// </summary>
        [Description("Switch 2-1 off, bit 7: stop bits")]
        Switch1 = 1 << 7,
    }
}
