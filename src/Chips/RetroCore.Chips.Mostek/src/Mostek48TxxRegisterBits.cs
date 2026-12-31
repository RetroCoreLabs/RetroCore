//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Thomson Memory Data Book 1987, MK48T02, figure 5 (register map) and "Stopping and starting the oscillator"
//   STMicroelectronics M48T02/M48T12 data sheet, table 5 (register map)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Mostek
{
    /// <summary>
    /// Bits of the control byte.
    /// </summary>
    [Flags]
    public enum Mostek48TxxControlRegisterBits : byte
    {
        /// <summary>
        /// How much the clock is corrected; our clock does not use it.
        /// </summary>
        [Description("How much the clock is corrected; our clock does not use it")]
        Calibration = 0x1F,

        /// <summary>
        /// Correction makes the clock: 1 = faster, 0 = slower.
        /// </summary>
        [Description("Correction makes the clock: 1 = faster, 0 = slower")]
        Sign = 1 << 5,

        /// <summary>
        /// The bytes stand still so the time can be read.
        /// </summary>
        [Description("The bytes stand still so the time can be read")]
        ReadFreeze = 1 << 6,

        /// <summary>
        /// The bytes stand still so the time can be set.
        /// </summary>
        [Description("The bytes stand still so the time can be set")]
        WriteEnable = 1 << 7,
    }

    /// <summary>
    /// Bits of the seconds byte.
    /// </summary>
    [Flags]
    public enum Mostek48TxxSecondsRegisterBits : byte
    {
        /// <summary>
        /// Seconds in BCD.
        /// </summary>
        [Description("Seconds in BCD")]
        Seconds = 0x7F,

        /// <summary>
        /// The clock is stopped.
        /// </summary>
        [Description("The clock is stopped")]
        OscillatorStop = 1 << 7,
    }

    /// <summary>
    /// Bits of the hours byte.
    /// </summary>
    [Flags]
    public enum Mostek48TxxHoursBits : byte
    {
        /// <summary>
        /// Hours in BCD.
        /// </summary>
        [Description("Hours in BCD")]
        Hours = 0x3F,

        /// <summary>
        /// Starts the crystal after a stop.
        /// </summary>
        [Description("Starts the crystal after a stop")]
        KickStart = 1 << 7,
    }

    /// <summary>
    /// Bits of the day byte.
    /// </summary>
    [Flags]
    public enum Mostek48TxxDayBits : byte
    {
        /// <summary>
        /// Day of the week, 1 to 7.
        /// </summary>
        [Description("Day of the week, 1 to 7")]
        Day = 0x07,

        /// <summary>
        /// Puts a 512 Hz test signal on data line 0.
        /// </summary>
        [Description("Puts a 512 Hz test signal on data line 0")]
        FrequencyTest = 1 << 6,
    }
}
