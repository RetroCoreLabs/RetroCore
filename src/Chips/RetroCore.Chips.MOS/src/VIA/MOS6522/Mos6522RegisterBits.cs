//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    /// <summary>
    /// The eight pins of a port.
    /// </summary>
    [Flags]
    public enum ViaPortBits : byte
    {
        /// <summary>
        /// Pin 0.
        /// </summary>
        [Description("Pin 0")]
        P0 = 1 << 0,

        /// <summary>
        /// Pin 1.
        /// </summary>
        [Description("Pin 1")]
        P1 = 1 << 1,

        /// <summary>
        /// Pin 2.
        /// </summary>
        [Description("Pin 2")]
        P2 = 1 << 2,

        /// <summary>
        /// Pin 3.
        /// </summary>
        [Description("Pin 3")]
        P3 = 1 << 3,

        /// <summary>
        /// Pin 4.
        /// </summary>
        [Description("Pin 4")]
        P4 = 1 << 4,

        /// <summary>
        /// Pin 5.
        /// </summary>
        [Description("Pin 5")]
        P5 = 1 << 5,

        /// <summary>
        /// Pin 6.
        /// </summary>
        [Description("Pin 6")]
        P6 = 1 << 6,

        /// <summary>
        /// Pin 7.
        /// </summary>
        [Description("Pin 7")]
        P7 = 1 << 7,
    }

    /// <summary>
    /// The interrupt sources.
    /// </summary>
    [Flags]
    public enum ViaInterruptBits : byte
    {
        /// <summary>
        /// Edge on CA2.
        /// </summary>
        [Description("Edge on CA2")]
        CA2 = 1 << 0,

        /// <summary>
        /// Edge on CA1.
        /// </summary>
        [Description("Edge on CA1")]
        CA1 = 1 << 1,

        /// <summary>
        /// Shift register: eight bits done.
        /// </summary>
        [Description("Shift register: eight bits done")]
        ShiftRegister = 1 << 2,

        /// <summary>
        /// Edge on CB2.
        /// </summary>
        [Description("Edge on CB2")]
        CB2 = 1 << 3,

        /// <summary>
        /// Edge on CB1.
        /// </summary>
        [Description("Edge on CB1")]
        CB1 = 1 << 4,

        /// <summary>
        /// Timer 2 ran out.
        /// </summary>
        [Description("Timer 2 ran out")]
        Timer2 = 1 << 5,

        /// <summary>
        /// Timer 1 ran out.
        /// </summary>
        [Description("Timer 1 ran out")]
        Timer1 = 1 << 6,

        /// <summary>
        /// In the flags: the chip asks for an interrupt. In the enable register: set or clear.
        /// </summary>
        [Description("In the flags: the chip asks for an interrupt. In the enable register: set or clear")]
        IrqBit7 = 1 << 7,
    }

    /// <summary>
    /// Fields of the auxiliary control register.
    /// </summary>
    [Flags]
    public enum ViaAuxiliaryControlBits : byte
    {
        /// <summary>
        /// Port A holds its input at the CA1 edge.
        /// </summary>
        [Description("Port A holds its input at the CA1 edge")]
        LatchA = 1 << 0,

        /// <summary>
        /// Port B holds its input at the CB1 edge.
        /// </summary>
        [Description("Port B holds its input at the CB1 edge")]
        LatchB = 1 << 1,

        /// <summary>
        /// Shift: 0 off; in by 1 timer 2, 2 clock, 3 CB1; out 4 all the time by timer 2, 5 by timer 2, 6 by clock, 7 by
        /// CB1.
        /// </summary>
        [Description("Shift: 0 off; in by 1 timer 2, 2 clock, 3 CB1; out 4 all the time by timer 2, 5 by timer 2, 6 by clock, 7 by CB1")]
        ShiftMode = 0x1C,

        /// <summary>
        /// Timer 2 counts pulses on PB6 (0 = clock cycles).
        /// </summary>
        [Description("Timer 2 counts pulses on PB6 (0 = clock cycles)")]
        Timer2CountsPulses = 1 << 5,

        /// <summary>
        /// Timer 1 starts over by itself (0 = once).
        /// </summary>
        [Description("Timer 1 starts over by itself (0 = once)")]
        Timer1Repeats = 1 << 6,

        /// <summary>
        /// Timer 1 shows on PB7.
        /// </summary>
        [Description("Timer 1 shows on PB7")]
        Timer1OnPb7 = 1 << 7,
    }

    /// <summary>
    /// Fields of the peripheral control register.
    /// </summary>
    [Flags]
    public enum ViaPeripheralControlBits : byte
    {
        /// <summary>
        /// CA1 interrupt at the rising edge (0 = falling).
        /// </summary>
        [Description("CA1 interrupt at the rising edge (0 = falling)")]
        CA1RisingEdge = 1 << 0,

        /// <summary>
        /// CA2: 0 falling edge, 1 falling edge kept over a port access, 2 rising, 3 rising kept, 4 handshake, 5 pulse,
        /// 6 low, 7 high.
        /// </summary>
        [Description("CA2: 0 falling edge, 1 falling edge kept over a port access, 2 rising, 3 rising kept, 4 handshake, 5 pulse, 6 low, 7 high")]
        CA2Mode = 0x0E,

        /// <summary>
        /// CB1 interrupt at the rising edge (0 = falling).
        /// </summary>
        [Description("CB1 interrupt at the rising edge (0 = falling)")]
        CB1RisingEdge = 1 << 4,

        /// <summary>
        /// CB2: 0 falling edge, 1 falling edge kept over a port access, 2 rising, 3 rising kept, 4 handshake, 5 pulse,
        /// 6 low, 7 high.
        /// </summary>
        [Description("CB2: 0 falling edge, 1 falling edge kept over a port access, 2 rising, 3 rising kept, 4 handshake, 5 pulse, 6 low, 7 high")]
        CB2Mode = 0xE0,
    }
}
