//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Motorola.ACIA.MC6850
{
    /// <summary>
    /// What the MC6850 holds but does not give back on a read.
    /// </summary>
    public enum MC6850WrittenRegister
    {
        /// <summary>
        /// Clock divider, word format, interrupts. Write only; shows the value last written.
        /// </summary>
        [Description("Clock divider, word format, interrupts. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(MC6850ControlFields))]
        Control = 0x00,
    }

    /// <summary>
    /// The control register as fields.
    /// </summary>
    [Flags]
    public enum MC6850ControlFields : byte
    {
        /// <summary>
        /// Clock divided by: 0 = 1, 1 = 16, 2 = 64, 3 = master reset.
        /// </summary>
        [Description("Clock divided by: 0 = 1, 1 = 16, 2 = 64, 3 = master reset")]
        Divider = 0x03,

        /// <summary>
        /// 0 7E2, 1 7O2, 2 7E1, 3 7O1, 4 8N2, 5 8N1, 6 8E1, 7 8O1 (bits, parity, stop bits).
        /// </summary>
        [Description("0 7E2, 1 7O2, 2 7E1, 3 7O1, 4 8N2, 5 8N1, 6 8E1, 7 8O1 (bits, parity, stop bits)")]
        Word = 0x1C,

        /// <summary>
        /// 0 RTS low, 1 RTS low and interrupt, 2 RTS high, 3 RTS low and sends a break.
        /// </summary>
        [Description("0 RTS low, 1 RTS low and interrupt, 2 RTS high, 3 RTS low and sends a break")]
        Transmitter = 0x60,

        /// <summary>
        /// A received byte interrupts.
        /// </summary>
        [Description("A received byte interrupts")]
        ReceiveInterrupt = 1 << 7,
    }
}
