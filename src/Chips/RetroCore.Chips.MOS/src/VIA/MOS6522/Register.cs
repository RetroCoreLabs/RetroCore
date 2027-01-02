//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    /// <summary>
    /// Register selector for the 6522 VIA — 16 logical registers indexed 0..15.
    /// </summary>
    public enum Register : byte
    {
        /// <summary>
        /// ORB/IRB, port B.
        /// </summary>
        /// <remarks>
        /// Write: Output Register B. Read: Input Register B.
        /// </remarks>
        [Description("Port B. Reading it clears the CB1 and CB2 interrupt flags")]
        [ChipRegisterBits(typeof(ViaPortBits), Access = RegisterAccess.ReadHasSideEffects)]
        RB,

        /// <summary>
        /// ORA/IRA, port A.
        /// </summary>
        /// <remarks>
        /// Write: Output Register A. Read: Input Register A.
        /// </remarks>
        [Description("Port A. Reading it clears the CA1 and CA2 interrupt flags")]
        [ChipRegisterBits(typeof(ViaPortBits), Access = RegisterAccess.ReadHasSideEffects)]
        RA,

        /// <summary>
        /// DDRB: Data Direction Register B.
        /// </summary>
        [Description("Port B direction, one bit for each pin: 1 = output")]
        [ChipRegisterBits(typeof(ViaPortBits), Access = RegisterAccess.ReadWrite)]
        DDRB,

        /// <summary>
        /// DDRA: Data Direction Register A.
        /// </summary>
        [Description("Port A direction, one bit for each pin: 1 = output")]
        [ChipRegisterBits(typeof(ViaPortBits), Access = RegisterAccess.ReadWrite)]
        DDRA,

        /// <summary>
        /// T1C-L: timer 1, low order.
        /// </summary>
        /// <remarks>
        /// Write: Timer 1 Low-Order Latches. Read: Timer 1 Low-Order Counter.
        /// </remarks>
        [Description("Timer 1, low byte of the count. Reading it clears the timer 1 interrupt flag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        T1CL,

        /// <summary>
        /// T1C-H: Timer 1 High-Order Counter.
        /// </summary>
        [Description("Timer 1, high byte of the count. Writing it starts the timer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        T1CH,

        /// <summary>
        /// T1L-L: Timer 1 Low-Order Latches.
        /// </summary>
        [Description("Timer 1, low byte of the start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        T1LL,

        /// <summary>
        /// T1L-H: Timer 1 High-Order Latches.
        /// </summary>
        [Description("Timer 1, high byte of the start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        T1LH,

        /// <summary>
        /// T2C-L: timer 2, low order.
        /// </summary>
        /// <remarks>
        /// Write: Timer 2 Low-Order Latches. Read: Timer 2 Low-Order Counter.
        /// </remarks>
        [Description("Timer 2, low byte of the count. Reading it clears the timer 2 interrupt flag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        T2CL,

        /// <summary>
        /// T2C-H: Timer 2 High-Order Counter.
        /// </summary>
        [Description("Timer 2, high byte of the count. Writing it starts the timer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        T2CH,

        /// <summary>
        /// SR: Shift Register.
        /// </summary>
        [Description("Shift register. Reading it clears its interrupt flag and starts the next shift")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        SR,

        /// <summary>
        /// ACR: Auxiliary Control Register.
        /// </summary>
        [Description("Auxiliary control: timer modes, shift register mode, port latches")]
        [ChipRegisterBits(typeof(ViaAuxiliaryControlBits), Access = RegisterAccess.ReadWrite)]
        ACR,

        /// <summary>
        /// PCR: Peripheral Control Register.
        /// </summary>
        [Description("Peripheral control: what the CA1, CA2, CB1 and CB2 pins do")]
        [ChipRegisterBits(typeof(ViaPeripheralControlBits), Access = RegisterAccess.ReadWrite)]
        PCR,

        /// <summary>
        /// IFR: Interrupt Flag Register.
        /// </summary>
        [Description("Interrupt flags. Write a 1 to a bit to clear it")]
        [ChipRegisterBits(typeof(ViaInterruptBits), Access = RegisterAccess.ReadWrite)]
        IFR,

        /// <summary>
        /// IER: Interrupt Enable Register.
        /// </summary>
        [Description("Which flags may interrupt. Written with bit 7 = 1 the ones set bits, with 0 they clear them. Bit 7 reads 1")]
        [ChipRegisterBits(typeof(ViaInterruptBits), Access = RegisterAccess.ReadWrite)]
        IER,

        /// <summary>
        /// ORA/IRA again: the same as <see cref="RA"/> (register 1), except no "handshake".
        /// </summary>
        [Description("Port A again, without clearing any flag")]
        [ChipRegisterBits(typeof(ViaPortBits), Access = RegisterAccess.ReadWrite)]
        RANoHandshake,
    }
}
