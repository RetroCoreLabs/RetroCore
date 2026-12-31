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
    /// What the CIA holds but does not give back on a read.
    /// </summary>
    public enum CiaWrittenRegister
    {
        /// <summary>
        /// Which sources may interrupt: the bits set through writes to register 13.
        /// </summary>
        [Description("Which sources may interrupt: the bits set through writes to register 13")]
        [ChipRegisterBits(typeof(CiaInterruptMaskBits), Access = RegisterAccess.ReadOnly)]
        InterruptMask = 0x00,
    }

    /// <summary>
    /// The eight pins of a port.
    /// </summary>
    [Flags]
    public enum CiaPortBits : byte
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
    /// The interrupt flags, as read from register 13.
    /// </summary>
    [Flags]
    public enum CiaInterruptBits : byte
    {
        /// <summary>
        /// Timer A ran out.
        /// </summary>
        [Description("Timer A ran out")]
        TA = 1 << 0,

        /// <summary>
        /// Timer B ran out.
        /// </summary>
        [Description("Timer B ran out")]
        TB = 1 << 1,

        /// <summary>
        /// The time of day reached the alarm.
        /// </summary>
        [Description("The time of day reached the alarm")]
        ALRM = 1 << 2,

        /// <summary>
        /// The serial port has sent or received a whole byte.
        /// </summary>
        [Description("The serial port has sent or received a whole byte")]
        SP = 1 << 3,

        /// <summary>
        /// The FLAG pin went low.
        /// </summary>
        [Description("The FLAG pin went low")]
        FLG = 1 << 4,

        /// <summary>
        /// The chip pulls its interrupt line.
        /// </summary>
        [Description("The chip pulls its interrupt line")]
        IR = 1 << 7,
    }

    /// <summary>
    /// The interrupt mask, as set through writes to register 13.
    /// </summary>
    [Flags]
    public enum CiaInterruptMaskBits : byte
    {
        /// <summary>
        /// Timer A may interrupt.
        /// </summary>
        [Description("Timer A may interrupt")]
        TA = 1 << 0,

        /// <summary>
        /// Timer B may interrupt.
        /// </summary>
        [Description("Timer B may interrupt")]
        TB = 1 << 1,

        /// <summary>
        /// The alarm may interrupt.
        /// </summary>
        [Description("The alarm may interrupt")]
        ALRM = 1 << 2,

        /// <summary>
        /// The serial port may interrupt.
        /// </summary>
        [Description("The serial port may interrupt")]
        SP = 1 << 3,

        /// <summary>
        /// The FLAG pin may interrupt.
        /// </summary>
        [Description("The FLAG pin may interrupt")]
        FLG = 1 << 4,
    }

    /// <summary>
    /// Bits of control register A.
    /// </summary>
    [Flags]
    public enum CiaControlABits : byte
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

        /// <summary>
        /// Mains frequency on the TOD pin: 1 = 50 Hz, 0 = 60 Hz.
        /// </summary>
        [Description("Mains frequency on the TOD pin: 1 = 50 Hz, 0 = 60 Hz")]
        TODIN = 1 << 7,
    }

    /// <summary>
    /// Bits of control register B.
    /// </summary>
    [Flags]
    public enum CiaControlBBits : byte
    {
        /// <summary>
        /// Timer B runs.
        /// </summary>
        [Description("Timer B runs")]
        START = 1 << 0,

        /// <summary>
        /// Timer B shows on pin PB7.
        /// </summary>
        [Description("Timer B shows on pin PB7")]
        PBON = 1 << 1,

        /// <summary>
        /// PB7: 1 = changes at each underflow, 0 = one short pulse.
        /// </summary>
        [Description("PB7: 1 = changes at each underflow, 0 = one short pulse")]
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
        /// Timer B counts: 0 clock cycles, 1 CNT pulses, 2 underflows of timer A, 3 the same while CNT is high.
        /// </summary>
        [Description("Timer B counts: 0 clock cycles, 1 CNT pulses, 2 underflows of timer A, 3 the same while CNT is high")]
        INMODE = 0x60,

        /// <summary>
        /// Writes to the time registers set: 1 = the alarm, 0 = the clock.
        /// </summary>
        [Description("Writes to the time registers set: 1 = the alarm, 0 = the clock")]
        ALARM = 1 << 7,
    }

    /// <summary>
    /// Tenths of a second.
    /// </summary>
    [Flags]
    public enum CiaTodTenthsBits : byte
    {
        /// <summary>
        /// Tenths of a second, 0 to 9.
        /// </summary>
        [Description("Tenths of a second, 0 to 9")]
        Tenths = 0x0F,
    }

    /// <summary>
    /// Two decimal digits, 00 to 59.
    /// </summary>
    [Flags]
    public enum CiaTodSixtyBits : byte
    {
        /// <summary>
        /// Units, 0 to 9.
        /// </summary>
        [Description("Units, 0 to 9")]
        Units = 0x0F,

        /// <summary>
        /// Tens, 0 to 5.
        /// </summary>
        [Description("Tens, 0 to 5")]
        Tens = 0x70,
    }

    /// <summary>
    /// The hours, 01 to 12.
    /// </summary>
    [Flags]
    public enum CiaTodHoursBits : byte
    {
        /// <summary>
        /// Units, 0 to 9.
        /// </summary>
        [Description("Units, 0 to 9")]
        Units = 0x0F,

        /// <summary>
        /// Tens, 0 or 1.
        /// </summary>
        [Description("Tens, 0 or 1")]
        Tens = 1 << 4,

        /// <summary>
        /// After noon.
        /// </summary>
        [Description("After noon")]
        PM = 1 << 7,
    }
}
