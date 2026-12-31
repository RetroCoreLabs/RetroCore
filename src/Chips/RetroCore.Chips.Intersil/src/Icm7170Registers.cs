//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Intersil, Component Data Catalog 1987, ICM7170 Real-Time Clock: Table 2 and 3 Command Register p.14-8, Table 4 Address Codes and Functions and Table 5 Interrupt and Status Registers p.14-9, Latched Data and Test Mode p.14-11
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Intersil
{
    /// <summary>
    /// The hours counter.
    /// </summary>
    [Flags]
    public enum Icm7170HoursBits : byte
    {
        /// <summary>
        /// The hour.
        /// </summary>
        [Description("The hour")]
        Hours = 31 << 0,

        /// <summary>
        /// PM in 12-hour mode, 0 = AM.
        /// </summary>
        [Description("PM in 12-hour mode, 0 = AM")]
        Pm = 1 << 7,
    }

    /// <summary>
    /// An alarm register other than the hours.
    /// </summary>
    [Flags]
    public enum Icm7170AlarmBits : byte
    {
        /// <summary>
        /// The value to compare with.
        /// </summary>
        [Description("The value to compare with")]
        Value = 127 << 0,

        /// <summary>
        /// M: 1 = this register is left out of the comparison.
        /// </summary>
        [Description("M: 1 = this register is left out of the comparison")]
        Ignore = 1 << 7,
    }

    /// <summary>
    /// The alarm hours register.
    /// </summary>
    [Flags]
    public enum Icm7170AlarmHoursBits : byte
    {
        /// <summary>
        /// The hour to compare with.
        /// </summary>
        [Description("The hour to compare with")]
        Hours = 31 << 0,

        /// <summary>
        /// M: 1 = the hours are left out of the comparison.
        /// </summary>
        [Description("M: 1 = the hours are left out of the comparison")]
        Ignore = 1 << 6,

        /// <summary>
        /// PM in 12-hour mode, 0 = AM.
        /// </summary>
        [Description("PM in 12-hour mode, 0 = AM")]
        Pm = 1 << 7,
    }

    /// <summary>
    /// The command register.
    /// </summary>
    [Flags]
    public enum Icm7170CommandBits : byte
    {
        /// <summary>
        /// Crystal.
        /// </summary>
        [Description("Crystal: 0 = 32.768 kHz, 1 = 1.048576 MHz, 2 = 2.097152 MHz, 3 = 4.194304 MHz")]
        Frequency = 3 << 0,

        /// <summary>
        /// 1 = 24-hour mode, 0 = 12-hour mode.
        /// </summary>
        [Description("1 = 24-hour mode, 0 = 12-hour mode")]
        Hours24 = 1 << 2,

        /// <summary>
        /// 1 = the clock runs, 0 = it stands still.
        /// </summary>
        [Description("1 = the clock runs, 0 = it stands still")]
        Run = 1 << 3,

        /// <summary>
        /// 1 = the interrupt output is on.
        /// </summary>
        [Description("1 = the interrupt output is on")]
        InterruptEnable = 1 << 4,

        /// <summary>
        /// 1 = test mode, the 100 Hz counter runs from the crystal.
        /// </summary>
        [Description("1 = test mode, the 100 Hz counter runs from the crystal")]
        Test = 1 << 5,
    }
}
