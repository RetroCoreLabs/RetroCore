//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/msm58321.cpp
//   license:BSD-3-Clause, copyright-holders:Curt Coder, Sven Schnelle
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Rtc.MSM58321
{
    /// <summary>
    /// The registers of the MSM58321 clock: 16 of four bits, reached through an address latch.
    /// </summary>
    public enum MSM58321Register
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
        /// Hours, tens, and the 12 or 24 hour flags.
        /// </summary>
        [Description("Hours, tens, and the 12 or 24 hour flags")]
        [ChipRegisterBits(typeof(MSM58321HourBits))]
        H10 = 0x05,

        /// <summary>
        /// Day of the week, held as 1 to 7 (a program reads one less).
        /// </summary>
        [Description("Day of the week, held as 1 to 7 (a program reads one less)")]
        W = 0x06,

        /// <summary>
        /// Register 7: day, units.
        /// </summary>
        [Description("Register 7: day, units")]
        D1 = 0x07,

        /// <summary>
        /// Register 8: day, tens.
        /// </summary>
        [Description("Register 8: day, tens")]
        D10 = 0x08,

        /// <summary>
        /// Register 9: month, units.
        /// </summary>
        [Description("Register 9: month, units")]
        MO1 = 0x09,

        /// <summary>
        /// Register 10: month, tens.
        /// </summary>
        [Description("Register 10: month, tens")]
        MO10 = 0x0A,

        /// <summary>
        /// Year, units.
        /// </summary>
        [Description("Year, units")]
        Y1 = 0x0B,

        /// <summary>
        /// Year, tens.
        /// </summary>
        [Description("Year, tens")]
        Y10 = 0x0C,

        /// <summary>
        /// Resets the divider below one second; reads 0.
        /// </summary>
        [Description("Resets the divider below one second; reads 0")]
        RESET = 0x0D,

        /// <summary>
        /// Reference signal on the data pins.
        /// </summary>
        [Description("Reference signal on the data pins")]
        REF0 = 0x0E,

        /// <summary>
        /// Reference signal on the data pins.
        /// </summary>
        [Description("Reference signal on the data pins")]
        REF1 = 0x0F,
    }

    /// <summary>
    /// Fields of the tens of hours.
    /// </summary>
    [Flags]
    public enum MSM58321HourBits : byte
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

        /// <summary>
        /// 24 hour mode.
        /// </summary>
        [Description("24 hour mode")]
        Hours24 = 1 << 3,
    }
}
