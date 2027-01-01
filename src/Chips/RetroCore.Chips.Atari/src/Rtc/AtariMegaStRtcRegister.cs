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
    /// The sixteen addresses of the RP5C15 as the Mega ST sees them: bytes from $FFFC21, one every two addresses.
    /// </summary>
    /// <remarks>
    /// The names are those of bank 0, which holds the time (Ricoh data sheet, page 6). In bank 1 the first thirteen
    /// addresses hold the alarm, the 12/24 hour choice, the leap year counter, the clock output choice and the
    /// adjust bit. Bit 0 of <see cref="Mode"/> chooses the bank.
    /// </remarks>
    public enum AtariMegaStRtcRegister
    {
        /// <summary>
        /// Seconds, 0 to 9. Bank 1: clock output choice.
        /// </summary>
        [Description("Seconds, units digit; bank 1: clock output select")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SecondsUnits = 0,

        /// <summary>
        /// Tens of seconds, 0 to 5. Bank 1: adjust.
        /// </summary>
        [Description("Seconds, tens digit; bank 1: ADJ, bit 0 rounds to the minute")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SecondsTens = 2,

        /// <summary>
        /// Minutes, 0 to 9. Bank 1: alarm.
        /// </summary>
        [Description("Minutes, units digit; bank 1: alarm")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        MinutesUnits = 4,

        /// <summary>
        /// Tens of minutes, 0 to 5. Bank 1: alarm.
        /// </summary>
        [Description("Minutes, tens digit; bank 1: alarm")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        MinutesTens = 6,

        /// <summary>
        /// Hours, 0 to 9. Bank 1: alarm.
        /// </summary>
        [Description("Hours, units digit; bank 1: alarm")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HoursUnits = 8,

        /// <summary>
        /// Tens of hours, 0 to 2. Bank 1: alarm.
        /// </summary>
        [Description("Hours, tens digit (12-hour clock: bit 1 = p.m.); bank 1: alarm")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HoursTens = 10,

        /// <summary>
        /// Day of the week, 0 to 6. Bank 1: alarm.
        /// </summary>
        [Description("Day of the week, 0 to 6; bank 1: alarm")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Weekday = 12,

        /// <summary>
        /// Day, 0 to 9. Bank 1: alarm.
        /// </summary>
        [Description("Day, units digit; bank 1: alarm")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DayUnits = 14,

        /// <summary>
        /// Tens of days, 0 to 3. Bank 1: alarm.
        /// </summary>
        [Description("Day, tens digit; bank 1: alarm")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DayTens = 16,

        /// <summary>
        /// Months, 0 to 9. Bank 1: not used.
        /// </summary>
        [Description("Month, units digit; bank 1: not used")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        MonthUnits = 18,

        /// <summary>
        /// Tens of months, 0 or 1. Bank 1: 12/24 hour choice.
        /// </summary>
        [Description("Month, tens digit; bank 1: 12/24 hour select, bit 0 = 24 hours")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        MonthTens = 20,

        /// <summary>
        /// Years, 0 to 9. Bank 1: leap year counter.
        /// </summary>
        [Description("Year since 1980, units digit; bank 1: leap year counter, 0 = leap year")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        YearUnits = 22,

        /// <summary>
        /// Tens of years, 0 to 9. Bank 1: not used.
        /// </summary>
        [Description("Year since 1980, tens digit; bank 1: not used")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        YearTens = 24,

        /// <summary>
        /// The mode register, in both banks.
        /// </summary>
        [Description("Mode: timer enable, alarm enable, bank")]
        [ChipRegisterBits(typeof(AtariMegaStRtcModeBits), Access = RegisterAccess.ReadWrite)]
        Mode = 26,

        /// <summary>
        /// The test register of the maker, in both banks.
        /// </summary>
        [Description("Test register of the maker, in both banks")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Test = 28,

        /// <summary>
        /// The reset register, in both banks.
        /// </summary>
        [Description("Reset of the alarm and of the seconds divider; 1 Hz and 16 Hz output off")]
        [ChipRegisterBits(typeof(AtariMegaStRtcResetBits), Access = RegisterAccess.WriteOnly)]
        Reset = 30,
    }
}
