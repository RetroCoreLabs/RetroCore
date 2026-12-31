//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Rtc.RTC72421
{
    /// <summary>
    /// The registers of the RTC-72421 clock: 16 of four bits.
    /// </summary>
    /// <remarks>
    /// Epson RTC-72421 application manual MQ162-01, pages 9 to 15.
    /// </remarks>
    public enum RTC72421Register
    {
        /// <summary>
        /// Seconds, units.
        /// </summary>
        [Description("Seconds, units")]
        S1 = 0x00,

        /// <summary>
        /// Seconds, tens.
        /// </summary>
        [Description("Seconds, tens")]
        S10 = 0x01,

        /// <summary>
        /// Minutes, units.
        /// </summary>
        [Description("Minutes, units")]
        MI1 = 0x02,

        /// <summary>
        /// Minutes, tens.
        /// </summary>
        [Description("Minutes, tens")]
        MI10 = 0x03,

        /// <summary>
        /// Hours, units.
        /// </summary>
        [Description("Hours, units")]
        H1 = 0x04,

        /// <summary>
        /// Hours, tens.
        /// </summary>
        [Description("Hours, tens")]
        [ChipRegisterBits(typeof(RTC72421HourBits))]
        H10 = 0x05,

        /// <summary>
        /// Day, units.
        /// </summary>
        [Description("Day, units")]
        D1 = 0x06,

        /// <summary>
        /// Day, tens.
        /// </summary>
        [Description("Day, tens")]
        D10 = 0x07,

        /// <summary>
        /// Month, units.
        /// </summary>
        [Description("Month, units")]
        MO1 = 0x08,

        /// <summary>
        /// Month, tens.
        /// </summary>
        [Description("Month, tens")]
        MO10 = 0x09,

        /// <summary>
        /// Year, units.
        /// </summary>
        [Description("Year, units")]
        Y1 = 0x0A,

        /// <summary>
        /// Year, tens.
        /// </summary>
        [Description("Year, tens")]
        Y10 = 0x0B,

        /// <summary>
        /// Day of the week, 0 to 6.
        /// </summary>
        [Description("Day of the week, 0 to 6")]
        W = 0x0C,

        /// <summary>
        /// Control register D: hold, busy, interrupt, adjust.
        /// </summary>
        [Description("Control register D: hold, busy, interrupt, adjust")]
        [ChipRegisterBits(typeof(RTC72421ControlDBits))]
        CD = 0x0D,

        /// <summary>
        /// Control register E: the timed output.
        /// </summary>
        [Description("Control register E: the timed output")]
        [ChipRegisterBits(typeof(RTC72421ControlEBits))]
        CE = 0x0E,

        /// <summary>
        /// Control register F: stop, reset, 12 or 24 hours.
        /// </summary>
        [Description("Control register F: stop, reset, 12 or 24 hours")]
        [ChipRegisterBits(typeof(RTC72421ControlFBits))]
        CF = 0x0F,
    }

    /// <summary>
    /// Fields of the tens of hours.
    /// </summary>
    [Flags]
    public enum RTC72421HourBits : byte
    {
        /// <summary>
        /// Tens of hours.
        /// </summary>
        [Description("Tens of hours")]
        Tens = 0x03,

        /// <summary>
        /// After noon, in 12 hour mode.
        /// </summary>
        [Description("After noon, in 12 hour mode")]
        PM = 1 << 2,
    }

    /// <summary>
    /// Bits of control register D.
    /// </summary>
    [Flags]
    public enum RTC72421ControlDBits : byte
    {
        /// <summary>
        /// The digits stand still so that they can be read.
        /// </summary>
        [Description("The digits stand still so that they can be read")]
        Hold = 1 << 0,

        /// <summary>
        /// The digits are about to change; wait.
        /// </summary>
        [Description("The digits are about to change; wait")]
        Busy = 1 << 1,

        /// <summary>
        /// The timed output has fired.
        /// </summary>
        [Description("The timed output has fired")]
        IrqFlag = 1 << 2,

        /// <summary>
        /// Written 1: go to the nearest whole minute.
        /// </summary>
        [Description("Written 1: go to the nearest whole minute")]
        Adjust30 = 1 << 3,
    }

    /// <summary>
    /// Fields of control register E.
    /// </summary>
    [Flags]
    public enum RTC72421ControlEBits : byte
    {
        /// <summary>
        /// The timed output is off.
        /// </summary>
        [Description("The timed output is off")]
        Mask = 1 << 0,

        /// <summary>
        /// Timed output: 1 = stays until cleared, 0 = a pulse.
        /// </summary>
        [Description("Timed output: 1 = stays until cleared, 0 = a pulse")]
        Interrupt = 1 << 1,

        /// <summary>
        /// Period: 0 = 1/64 second, 1 = 1 second, 2 = 1 minute, 3 = 1 hour.
        /// </summary>
        [Description("Period: 0 = 1/64 second, 1 = 1 second, 2 = 1 minute, 3 = 1 hour")]
        Period = 0x0C,
    }

    /// <summary>
    /// Bits of control register F.
    /// </summary>
    [Flags]
    public enum RTC72421ControlFBits : byte
    {
        /// <summary>
        /// Holds the divider below one second at zero.
        /// </summary>
        [Description("Holds the divider below one second at zero")]
        Reset = 1 << 0,

        /// <summary>
        /// The clock stands still.
        /// </summary>
        [Description("The clock stands still")]
        Stop = 1 << 1,

        /// <summary>
        /// 1 = 24 hours, 0 = 12 hours.
        /// </summary>
        [Description("1 = 24 hours, 0 = 12 hours")]
        Hours24 = 1 << 2,

        /// <summary>
        /// Test; must be 0.
        /// </summary>
        [Description("Test; must be 0")]
        Test = 1 << 3,
    }
}
