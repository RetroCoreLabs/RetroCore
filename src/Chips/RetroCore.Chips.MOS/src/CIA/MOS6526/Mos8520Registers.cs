//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The registers of the 8520 CIA of the Amiga. It has a counter of 24 bits where the 6526 has a clock.
    /// </summary>
    /// <remarks>
    /// Amiga Hardware Reference Manual, appendix F, 8520 Complex Interface Adapters.
    /// </remarks>
    public enum Mos8520Register : byte
    {
        /// <summary>
        /// Port A. An output pin reads what was written, an input pin the level on the pin.
        /// </summary>
        [Description("Port A. An output pin reads what was written, an input pin the level on the pin")]
        [ChipRegisterBits(typeof(CiaPortBits), Access = RegisterAccess.ReadWrite)]
        PRA = 0x00,

        /// <summary>
        /// Port B. As port A, but pins 6 and 7 show the timers when CRA or CRB asks for it.
        /// </summary>
        [Description("Port B. As port A, but pins 6 and 7 show the timers when CRA or CRB asks for it")]
        [ChipRegisterBits(typeof(CiaPortBits), Access = RegisterAccess.ReadWrite)]
        PRB = 0x01,

        /// <summary>
        /// Port A direction, one bit for each pin: 1 = output.
        /// </summary>
        [Description("Port A direction, one bit for each pin: 1 = output")]
        [ChipRegisterBits(typeof(CiaPortBits), Access = RegisterAccess.ReadWrite)]
        DDRA = 0x02,

        /// <summary>
        /// Port B direction, one bit for each pin: 1 = output.
        /// </summary>
        [Description("Port B direction, one bit for each pin: 1 = output")]
        [ChipRegisterBits(typeof(CiaPortBits), Access = RegisterAccess.ReadWrite)]
        DDRB = 0x03,

        /// <summary>
        /// Timer A, low byte. Read: the count now. Write: the start value.
        /// </summary>
        [Description("Timer A, low byte. Read: the count now. Write: the start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TALO = 0x04,

        /// <summary>
        /// Timer A, high byte. Read: the count now. Write: the start value.
        /// </summary>
        [Description("Timer A, high byte. Read: the count now. Write: the start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TAHI = 0x05,

        /// <summary>
        /// Timer B, low byte. Read: the count now. Write: the start value.
        /// </summary>
        [Description("Timer B, low byte. Read: the count now. Write: the start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TBLO = 0x06,

        /// <summary>
        /// Timer B, high byte. Read: the count now. Write: the start value.
        /// </summary>
        [Description("Timer B, high byte. Read: the count now. Write: the start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TBHI = 0x07,

        /// <summary>
        /// Event counter, bits 7 to 0. Reading it lets the count that was held go on.
        /// </summary>
        [Description("Event counter, bits 7 to 0. Reading it lets the count that was held go on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        TODLO = 0x08,

        /// <summary>
        /// Event counter, bits 15 to 8.
        /// </summary>
        [Description("Event counter, bits 15 to 8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TODMID = 0x09,

        /// <summary>
        /// Event counter, bits 23 to 16. Reading it holds the count shown until the low byte is read.
        /// </summary>
        [Description("Event counter, bits 23 to 16. Reading it holds the count shown until the low byte is read")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        TODHI = 0x0A,

        /// <summary>
        /// Nothing here.
        /// </summary>
        [Description("Nothing here")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        NotConnected = 0x0B,

        /// <summary>
        /// Serial data: the byte to send, or the last one that came in.
        /// </summary>
        [Description("Serial data: the byte to send, or the last one that came in")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SDR = 0x0C,

        /// <summary>
        /// Interrupt flags. Reading clears them all. Writing sets or clears the mask (see the mask register).
        /// </summary>
        [Description("Interrupt flags. Reading clears them all. Writing sets or clears the mask (see the mask register)")]
        [ChipRegisterBits(typeof(CiaInterruptBits), Access = RegisterAccess.ReadHasSideEffects)]
        ICR = 0x0D,

        /// <summary>
        /// Control register A: timer A and serial port direction.
        /// </summary>
        [Description("Control register A: timer A and serial port direction")]
        [ChipRegisterBits(typeof(Mos8520ControlABits), Access = RegisterAccess.ReadWrite)]
        CRA = 0x0E,

        /// <summary>
        /// Control register B: timer B, and whether writes to the counter set the alarm.
        /// </summary>
        [Description("Control register B: timer B, and whether writes to the counter set the alarm")]
        [ChipRegisterBits(typeof(CiaControlBBits), Access = RegisterAccess.ReadWrite)]
        CRB = 0x0F,
    }

    /// <summary>
    /// Bits of control register A of the 8520. Bit 7 is not used and reads 0.
    /// </summary>
    [Flags]
    public enum Mos8520ControlABits : byte
    {
        /// <summary>
        /// Timer A runs.
        /// </summary>
        [Description("Timer A runs")]
        START = 1 << 0,

        /// <summary>
        /// Timer A shows on pin PB6.
        /// </summary>
        [Description("Timer A shows on pin PB6")]
        PBON = 1 << 1,

        /// <summary>
        /// PB6: 1 = changes at each underflow, 0 = one short pulse.
        /// </summary>
        [Description("PB6: 1 = changes at each underflow, 0 = one short pulse")]
        OUTMODE = 1 << 2,

        /// <summary>
        /// 1 = counts down once, 0 = starts over.
        /// </summary>
        [Description("1 = counts down once, 0 = starts over")]
        RUNMODE = 1 << 3,

        /// <summary>
        /// Written 1: load the start value now. Reads 0.
        /// </summary>
        [Description("Written 1: load the start value now. Reads 0")]
        LOAD = 1 << 4,

        /// <summary>
        /// Timer A counts: 1 = pulses on CNT, 0 = clock cycles.
        /// </summary>
        [Description("Timer A counts: 1 = pulses on CNT, 0 = clock cycles")]
        INMODE = 1 << 5,

        /// <summary>
        /// Serial port: 1 = output, 0 = input.
        /// </summary>
        [Description("Serial port: 1 = output, 0 = input")]
        SPMODE = 1 << 6,
    }
}
