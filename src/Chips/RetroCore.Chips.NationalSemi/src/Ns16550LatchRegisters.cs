//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   National Semiconductor PC16550D data sheet, table II (register addresses), sections on the FIFO control, interrupt identification and divisor registers
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.NationalSemi
{
    /// <summary>
    /// Registers behind another one at the same address.
    /// </summary>
    public enum Ns16550LatchRegister
    {
        /// <summary>
        /// Divider of the bit rate, low byte (DLL).
        /// </summary>
        [Description("Divider of the bit rate, low byte (DLL)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        DivisorLow = 0,

        /// <summary>
        /// Divider of the bit rate, high byte (DLM).
        /// </summary>
        [Description("Divider of the bit rate, high byte (DLM)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        DivisorHigh = 1,

        /// <summary>
        /// IER, also while the divider is reached at its address.
        /// </summary>
        [Description("IER, also while the divider is reached at its address")]
        [ChipRegisterBits(typeof(Ns16550IerBits), Access = RegisterAccess.ReadOnly)]
        InterruptEnable = 2,

        /// <summary>
        /// FCR: what was last written about the FIFOs.
        /// </summary>
        [Description("FCR: what was last written about the FIFOs")]
        [ChipRegisterBits(typeof(Ns16550FcrBits), Access = RegisterAccess.ReadOnly)]
        FifoControl = 3,
    }

    /// <summary>
    /// Bits of the interrupt register (IIR).
    /// </summary>
    [Flags]
    public enum Ns16550IirBits : byte
    {
        /// <summary>
        /// 1 = no interrupt waits.
        /// </summary>
        [Description("1 = no interrupt waits")]
        NoInterrupt = 1 << 0,

        /// <summary>
        /// Cause: 3 error, 2 data came, 6 data waits too long, 1 room to send, 0 modem line.
        /// </summary>
        [Description("Cause: 3 error, 2 data came, 6 data waits too long, 1 room to send, 0 modem line")]
        Cause = 0x0E,

        /// <summary>
        /// 3 = the FIFOs are on.
        /// </summary>
        [Description("3 = the FIFOs are on")]
        FifosOn = 0xC0,
    }

    /// <summary>
    /// Bits of the FIFO control register (FCR).
    /// </summary>
    [Flags]
    public enum Ns16550FcrBits : byte
    {
        /// <summary>
        /// The FIFOs are on.
        /// </summary>
        [Description("The FIFOs are on")]
        Enable = 1 << 0,

        /// <summary>
        /// Empties the receive FIFO; goes back to 0 by itself.
        /// </summary>
        [Description("Empties the receive FIFO; goes back to 0 by itself")]
        ClearReceive = 1 << 1,

        /// <summary>
        /// Empties the send FIFO; goes back to 0 by itself.
        /// </summary>
        [Description("Empties the send FIFO; goes back to 0 by itself")]
        ClearTransmit = 1 << 2,

        /// <summary>
        /// How RXRDY and TXRDY work.
        /// </summary>
        [Description("How RXRDY and TXRDY work")]
        DmaMode = 1 << 3,

        /// <summary>
        /// Bytes that give an interrupt: 0 = 1, 1 = 4, 2 = 8, 3 = 14.
        /// </summary>
        [Description("Bytes that give an interrupt: 0 = 1, 1 = 4, 2 = 8, 3 = 14")]
        ReceiveTrigger = 0xC0,
    }
}
