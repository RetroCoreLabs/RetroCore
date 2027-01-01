//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Mostek
{
    /// <summary>
    /// Logical register indices for the 8-byte clock window at the top of an
    /// MK48Txx Timekeeper's NVRAM. The byte offset from the chip's base
    /// address is <c>BaseOffset + (int)reg</c>; <c>BaseOffset</c> is
    /// variant-dependent (0x7F8 on the 2KB MK48T02, 0x1FF8 on the 8KB
    /// MK48T08) and is supplied by each part's <see cref="ChipRegisterMapAttribute.BaseOffset"/>.
    /// </summary>
    /// <remarks>
    /// All clock bytes are BCD-encoded except <see cref="DayOfWeek"/> (raw 1..7).
    /// Seconds..year are memory cells the chip's counter chain updates once a second while
    /// READ and WRITE of <see cref="Control"/> are clear; reading them changes nothing.
    /// </remarks>
    public enum Mostek48TxxClockRegister
    {
        /// <summary>Control — bit 7 WRITE, bit 6 READ (freeze for atomic read), bit 5 SIGN. Other bits are calibration (not emulated).</summary>
        [Description("Lets a program read or set the time")]
        [ChipRegisterBits(typeof(Mostek48TxxControlRegisterBits), Access = RegisterAccess.ReadWrite)]
        Control = 0,

        /// <summary>Seconds (BCD 0..59) plus bit 7 oscillator-stop. Updated once a second unless READ or WRITE halts the updates.</summary>
        [Description("Seconds, 00 to 59, and the bit that stops the clock")]
        [ChipRegisterBits(typeof(Mostek48TxxSecondsRegisterBits), Access = RegisterAccess.ReadWrite)]
        Seconds = 1,

        /// <summary>Minutes (BCD 0..59). Updated once a second like <see cref="Seconds"/>.</summary>
        [Description("Minutes, 00 to 59")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Minutes = 2,

        /// <summary>Hours (BCD 0..23). Updated once a second like <see cref="Seconds"/>.</summary>
        [Description("Hours, 00 to 23, and the bit that kicks the crystal into life")]
        [ChipRegisterBits(typeof(Mostek48TxxHoursBits), Access = RegisterAccess.ReadWrite)]
        Hours = 3,

        /// <summary>Day-of-week (raw 1..7, 1=Sunday). Updated once a second like <see cref="Seconds"/>.</summary>
        [Description("Day of the week, 1 to 7, and a test bit")]
        [ChipRegisterBits(typeof(Mostek48TxxDayBits), Access = RegisterAccess.ReadWrite)]
        DayOfWeek = 4,

        /// <summary>Day-of-month (BCD 1..31). Updated once a second like <see cref="Seconds"/>.</summary>
        [Description("Day of the month, 01 to 31")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Date = 5,

        /// <summary>Month (BCD 1..12). Updated once a second like <see cref="Seconds"/>.</summary>
        [Description("Month, 01 to 12")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Month = 6,

        /// <summary>Year (BCD 0..99, offset from 1968). Updated once a second like <see cref="Seconds"/>.</summary>
        [Description("Year, 00 to 99; Sun counts from 1968")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Year = 7,
    }

    /// <summary>Bit-decode for the <see cref="Mostek48TxxClockRegister.Control"/> register.</summary>
    [Flags]
    public enum Mostek48TxxControlBits : byte
    {
        /// <summary>No bits set.</summary>
        [Description("No control bits set")]
        None = 0,

        /// <summary>Bit 5 — sign of the clock calibration (bits 4-0). Not used in emulation.</summary>
        [Description("SIGN — sign of the clock calibration: 1 = positive, 0 = negative; not emulated")]
        Sign = 0x20,

        /// <summary>Bit 6 — set to freeze the clock snapshot so all 7 time bytes can be read atomically.</summary>
        [Description("READ — freezes clock snapshot for atomic multi-byte read")]
        ReadFreeze = 0x40,

        /// <summary>Bit 7 — set to enable writes to the clock registers.</summary>
        [Description("WRITE — enables writes to the seconds..year registers")]
        WriteEnable = 0x80,
    }

    /// <summary>Bit-decode for the <see cref="Mostek48TxxClockRegister.Seconds"/> register.</summary>
    [Flags]
    public enum Mostek48TxxSecondsBits : byte
    {
        /// <summary>No bits set; clock running normally.</summary>
        [Description("Clock running")]
        None = 0,

        /// <summary>Bit 7 — when set, the on-chip oscillator is stopped.</summary>
        [Description("OST — oscillator-stop (1 = clock halted)")]
        OscillatorStop = 0x80,
    }
}
