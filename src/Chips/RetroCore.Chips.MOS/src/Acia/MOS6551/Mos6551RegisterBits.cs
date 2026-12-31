//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Acia.MOS6551
{
    /// <summary>
    /// Fields of the command register.
    /// </summary>
    [Flags]
    public enum MOS6551CommandBits : byte
    {
        /// <summary>
        /// Receiver on and DTR low (terminal ready).
        /// </summary>
        [Description("Receiver on and DTR low (terminal ready)")]
        DTR = 1 << 0,

        /// <summary>
        /// 1 = a received byte does not interrupt.
        /// </summary>
        [Description("1 = a received byte does not interrupt")]
        ReceiveIrqOff = 1 << 1,

        /// <summary>
        /// Sender: 0 off, 1 on with interrupt, 2 on without interrupt, 3 sends a break.
        /// </summary>
        [Description("Sender: 0 off, 1 on with interrupt, 2 on without interrupt, 3 sends a break")]
        Transmitter = 0x0C,

        /// <summary>
        /// Received bytes are sent back.
        /// </summary>
        [Description("Received bytes are sent back")]
        Echo = 1 << 4,

        /// <summary>
        /// Parity is used.
        /// </summary>
        [Description("Parity is used")]
        ParityOn = 1 << 5,

        /// <summary>
        /// Parity: 0 odd, 1 even, 2 mark sent and not checked, 3 space sent and not checked.
        /// </summary>
        [Description("Parity: 0 odd, 1 even, 2 mark sent and not checked, 3 space sent and not checked")]
        ParityKind = 0xC0,
    }

    /// <summary>
    /// Fields of the control register.
    /// </summary>
    [Flags]
    public enum MOS6551ControlBits : byte
    {
        /// <summary>
        /// Speed: 0 external clock, 1 50, 2 75, 3 110, 4 135, 5 150, 6 300, 7 600, 8 1200, 9 1800, A 2400, B 3600, C
        /// 4800, D 7200, E 9600, F 19200.
        /// </summary>
        [Description("Speed: 0 external clock, 1 50, 2 75, 3 110, 4 135, 5 150, 6 300, 7 600, 8 1200, 9 1800, A 2400, B 3600, C 4800, D 7200, E 9600, F 19200")]
        Baud = 0x0F,

        /// <summary>
        /// Receiver clock: 1 = same speed as the sender, 0 = external clock.
        /// </summary>
        [Description("Receiver clock: 1 = same speed as the sender, 0 = external clock")]
        InternalClock = 1 << 4,

        /// <summary>
        /// Word length: 0 = 8 bits, 1 = 7, 2 = 6, 3 = 5.
        /// </summary>
        [Description("Word length: 0 = 8 bits, 1 = 7, 2 = 6, 3 = 5")]
        WordLength = 0x60,

        /// <summary>
        /// 1 = two stop bits (one and a half with 5 bits and no parity), 0 = one.
        /// </summary>
        [Description("1 = two stop bits (one and a half with 5 bits and no parity), 0 = one")]
        TwoStopBits = 1 << 7,
    }
}
