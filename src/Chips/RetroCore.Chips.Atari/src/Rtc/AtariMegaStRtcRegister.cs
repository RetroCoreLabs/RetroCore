//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Atari.Rtc
{
    /// <summary>
    /// Register-offset map for the Mega ST RP5C15 RTC (offsets relative to the
    /// <c>$FFFC21</c> base). Each register is a 4-bit BCD digit on an ODD byte, so
    /// the offsets step by 2; the intervening even bytes are not the RTC.
    /// </summary>
    public enum AtariMegaStRtcRegister
    {
        /// <summary>Seconds, units digit ($FFFC21).</summary>
        [Description("Seconds units (BCD digit 0-9)")]
        SecondsUnits = 0x00,

        /// <summary>Seconds, tens digit ($FFFC23).</summary>
        [Description("Seconds tens (BCD digit 0-5)")]
        SecondsTens = 0x02,

        /// <summary>Minutes, units digit ($FFFC25). With BANK=1 the alarm's minutes, units digit.</summary>
        [Description("Minutes units (BCD); BANK=1 alarm minutes units")]
        MinutesUnits = 0x04,

        /// <summary>Minutes, tens digit ($FFFC27). With BANK=1 the alarm's minutes, tens digit (3 bits).</summary>
        [Description("Minutes tens (BCD); BANK=1 alarm minutes tens")]
        MinutesTens = 0x06,

        /// <summary>Hours, units digit ($FFFC29).</summary>
        [Description("Hours units (BCD, 24-hour)")]
        HoursUnits = 0x08,

        /// <summary>Hours, tens digit ($FFFC2B).</summary>
        [Description("Hours tens (BCD, 24-hour)")]
        HoursTens = 0x0A,

        /// <summary>Weekday ($FFFC2D), 0 = Sunday.</summary>
        [Description("Weekday (0=Sunday .. 6=Saturday)")]
        Weekday = 0x0C,

        /// <summary>Day of month, units digit ($FFFC2F).</summary>
        [Description("Day of month units (BCD)")]
        DayUnits = 0x0E,

        /// <summary>Day of month, tens digit ($FFFC31).</summary>
        [Description("Day of month tens (BCD)")]
        DayTens = 0x10,

        /// <summary>Month, units digit ($FFFC33), 1-12.</summary>
        [Description("Month units (BCD, 1-12)")]
        MonthUnits = 0x12,

        /// <summary>Month, tens digit ($FFFC35).</summary>
        [Description("Month tens (BCD)")]
        MonthTens = 0x14,

        /// <summary>Year, units digit ($FFFC37) — years since 1980 (GEMDOS epoch).</summary>
        [Description("Year units (BCD, years since 1980)")]
        YearUnits = 0x16,

        /// <summary>Year, tens digit ($FFFC39).</summary>
        [Description("Year tens (BCD, years since 1980)")]
        YearTens = 0x18,

        /// <summary>Mode register ($FFFC3B) — bit 0 selects the register bank; high nibble reads 1.</summary>
        [Description("Mode register — bit 0 = bank select (0=clock, 1=alarm/config)")]
        [ChipRegisterBits(typeof(AtariMegaStRtcModeBits), Access = RegisterAccess.ReadWrite)]
        Mode = 0x1A,

        /// <summary>Test register ($FFFC3D) — unused by TOS; reads open bus.</summary>
        [Description("Test register (unused by TOS)")]
        Test = 0x1C,

        /// <summary>Reset register ($FFFC3F) — for writing only: bit 0 resets the alarm registers, bit 1 the dividers.</summary>
        [Description("Reset register (write only): bit 0 = alarm, bit 1 = dividers")]
        Reset = 0x1E,
    }
}
