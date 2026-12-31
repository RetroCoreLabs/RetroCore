//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Rtc.RP5C01A
{
    /// <summary>
    /// The registers of the RP5C01A clock, as page times 16 plus the address on the pins.
    /// </summary>
    /// <remarks>
    /// Ricoh RP5C01A data sheet EK-086-9804.
    /// </remarks>
    public enum RP5C01ARegister
    {
        /// <summary>
        /// Time: seconds, units.
        /// </summary>
        [Description("Time: seconds, units")]
        TimeSeconds1 = 0x00,

        /// <summary>
        /// Time: seconds, tens.
        /// </summary>
        [Description("Time: seconds, tens")]
        TimeSeconds10 = 0x01,

        /// <summary>
        /// Time: minutes, units.
        /// </summary>
        [Description("Time: minutes, units")]
        TimeMinutes1 = 0x02,

        /// <summary>
        /// Time: minutes, tens.
        /// </summary>
        [Description("Time: minutes, tens")]
        TimeMinutes10 = 0x03,

        /// <summary>
        /// Time: hours, units.
        /// </summary>
        [Description("Time: hours, units")]
        TimeHours1 = 0x04,

        /// <summary>
        /// Time: hours, tens; bit 1 is PM in 12 hour mode.
        /// </summary>
        [Description("Time: hours, tens; bit 1 is PM in 12 hour mode")]
        TimeHours10 = 0x05,

        /// <summary>
        /// Time: day of the week.
        /// </summary>
        [Description("Time: day of the week")]
        TimeWeekday = 0x06,

        /// <summary>
        /// Time: day, units.
        /// </summary>
        [Description("Time: day, units")]
        TimeDay1 = 0x07,

        /// <summary>
        /// Time: day, tens.
        /// </summary>
        [Description("Time: day, tens")]
        TimeDay10 = 0x08,

        /// <summary>
        /// Time: month, units.
        /// </summary>
        [Description("Time: month, units")]
        TimeMonth1 = 0x09,

        /// <summary>
        /// Time: month, tens.
        /// </summary>
        [Description("Time: month, tens")]
        TimeMonth10 = 0x0A,

        /// <summary>
        /// Time: year, units.
        /// </summary>
        [Description("Time: year, units")]
        TimeYear1 = 0x0B,

        /// <summary>
        /// Time: year, tens.
        /// </summary>
        [Description("Time: year, tens")]
        TimeYear10 = 0x0C,

        /// <summary>
        /// Mode: which page is used, clock and alarm on.
        /// </summary>
        [Description("Mode: which page is used, clock and alarm on")]
        [ChipRegisterBits(typeof(RP5C01AModeBits))]
        Mode = 0x0D,

        /// <summary>
        /// Test register; write only on the chip.
        /// </summary>
        [Description("Test register; write only on the chip")]
        Test = 0x0E,

        /// <summary>
        /// Resets; write only on the chip.
        /// </summary>
        [Description("Resets; write only on the chip")]
        [ChipRegisterBits(typeof(RP5C01AResetBits))]
        Reset = 0x0F,

        /// <summary>
        /// Alarm: minutes, units.
        /// </summary>
        [Description("Alarm: minutes, units")]
        AlarmMinutes1 = 0x12,

        /// <summary>
        /// Alarm: minutes, tens.
        /// </summary>
        [Description("Alarm: minutes, tens")]
        AlarmMinutes10 = 0x13,

        /// <summary>
        /// Alarm: hours, units.
        /// </summary>
        [Description("Alarm: hours, units")]
        AlarmHours1 = 0x14,

        /// <summary>
        /// Alarm: hours, tens; bit 1 is PM in 12 hour mode.
        /// </summary>
        [Description("Alarm: hours, tens; bit 1 is PM in 12 hour mode")]
        AlarmHours10 = 0x15,

        /// <summary>
        /// Alarm: day of the week.
        /// </summary>
        [Description("Alarm: day of the week")]
        AlarmWeekday = 0x16,

        /// <summary>
        /// Alarm: day, units.
        /// </summary>
        [Description("Alarm: day, units")]
        AlarmDay1 = 0x17,

        /// <summary>
        /// Alarm: day, tens.
        /// </summary>
        [Description("Alarm: day, tens")]
        AlarmDay10 = 0x18,

        /// <summary>
        /// 1 = 24 hours, 0 = 12 hours.
        /// </summary>
        [Description("1 = 24 hours, 0 = 12 hours")]
        Hours24 = 0x1A,

        /// <summary>
        /// Years since the last leap year, 0 to 3.
        /// </summary>
        [Description("Years since the last leap year, 0 to 3")]
        LeapYear = 0x1B,

        /// <summary>
        /// Memory kept by the battery, page 2, place 0.
        /// </summary>
        [Description("Memory kept by the battery, page 2, place 0")]
        Memory20 = 0x20,

        /// <summary>
        /// Memory kept by the battery, page 2, place 1.
        /// </summary>
        [Description("Memory kept by the battery, page 2, place 1")]
        Memory21 = 0x21,

        /// <summary>
        /// Memory kept by the battery, page 2, place 2.
        /// </summary>
        [Description("Memory kept by the battery, page 2, place 2")]
        Memory22 = 0x22,

        /// <summary>
        /// Memory kept by the battery, page 2, place 3.
        /// </summary>
        [Description("Memory kept by the battery, page 2, place 3")]
        Memory23 = 0x23,

        /// <summary>
        /// Memory kept by the battery, page 2, place 4.
        /// </summary>
        [Description("Memory kept by the battery, page 2, place 4")]
        Memory24 = 0x24,

        /// <summary>
        /// Memory kept by the battery, page 2, place 5.
        /// </summary>
        [Description("Memory kept by the battery, page 2, place 5")]
        Memory25 = 0x25,

        /// <summary>
        /// Memory kept by the battery, page 2, place 6.
        /// </summary>
        [Description("Memory kept by the battery, page 2, place 6")]
        Memory26 = 0x26,

        /// <summary>
        /// Memory kept by the battery, page 2, place 7.
        /// </summary>
        [Description("Memory kept by the battery, page 2, place 7")]
        Memory27 = 0x27,

        /// <summary>
        /// Memory kept by the battery, page 2, place 8.
        /// </summary>
        [Description("Memory kept by the battery, page 2, place 8")]
        Memory28 = 0x28,

        /// <summary>
        /// Memory kept by the battery, page 2, place 9.
        /// </summary>
        [Description("Memory kept by the battery, page 2, place 9")]
        Memory29 = 0x29,

        /// <summary>
        /// Memory kept by the battery, page 2, place 10.
        /// </summary>
        [Description("Memory kept by the battery, page 2, place 10")]
        Memory2A = 0x2A,

        /// <summary>
        /// Memory kept by the battery, page 2, place 11.
        /// </summary>
        [Description("Memory kept by the battery, page 2, place 11")]
        Memory2B = 0x2B,

        /// <summary>
        /// Memory kept by the battery, page 2, place 12.
        /// </summary>
        [Description("Memory kept by the battery, page 2, place 12")]
        Memory2C = 0x2C,

        /// <summary>
        /// Memory kept by the battery, page 3, place 0.
        /// </summary>
        [Description("Memory kept by the battery, page 3, place 0")]
        Memory30 = 0x30,

        /// <summary>
        /// Memory kept by the battery, page 3, place 1.
        /// </summary>
        [Description("Memory kept by the battery, page 3, place 1")]
        Memory31 = 0x31,

        /// <summary>
        /// Memory kept by the battery, page 3, place 2.
        /// </summary>
        [Description("Memory kept by the battery, page 3, place 2")]
        Memory32 = 0x32,

        /// <summary>
        /// Memory kept by the battery, page 3, place 3.
        /// </summary>
        [Description("Memory kept by the battery, page 3, place 3")]
        Memory33 = 0x33,

        /// <summary>
        /// Memory kept by the battery, page 3, place 4.
        /// </summary>
        [Description("Memory kept by the battery, page 3, place 4")]
        Memory34 = 0x34,

        /// <summary>
        /// Memory kept by the battery, page 3, place 5.
        /// </summary>
        [Description("Memory kept by the battery, page 3, place 5")]
        Memory35 = 0x35,

        /// <summary>
        /// Memory kept by the battery, page 3, place 6.
        /// </summary>
        [Description("Memory kept by the battery, page 3, place 6")]
        Memory36 = 0x36,

        /// <summary>
        /// Memory kept by the battery, page 3, place 7.
        /// </summary>
        [Description("Memory kept by the battery, page 3, place 7")]
        Memory37 = 0x37,

        /// <summary>
        /// Memory kept by the battery, page 3, place 8.
        /// </summary>
        [Description("Memory kept by the battery, page 3, place 8")]
        Memory38 = 0x38,

        /// <summary>
        /// Memory kept by the battery, page 3, place 9.
        /// </summary>
        [Description("Memory kept by the battery, page 3, place 9")]
        Memory39 = 0x39,

        /// <summary>
        /// Memory kept by the battery, page 3, place 10.
        /// </summary>
        [Description("Memory kept by the battery, page 3, place 10")]
        Memory3A = 0x3A,

        /// <summary>
        /// Memory kept by the battery, page 3, place 11.
        /// </summary>
        [Description("Memory kept by the battery, page 3, place 11")]
        Memory3B = 0x3B,

        /// <summary>
        /// Memory kept by the battery, page 3, place 12.
        /// </summary>
        [Description("Memory kept by the battery, page 3, place 12")]
        Memory3C = 0x3C,
    }

    /// <summary>
    /// Fields of the mode register.
    /// </summary>
    [Flags]
    public enum RP5C01AModeBits : byte
    {
        /// <summary>
        /// Page: 0 time, 1 alarm, 2 and 3 memory.
        /// </summary>
        [Description("Page: 0 time, 1 alarm, 2 and 3 memory")]
        Page = 0x03,

        /// <summary>
        /// The alarm works.
        /// </summary>
        [Description("The alarm works")]
        AlarmOn = 1 << 2,

        /// <summary>
        /// The clock runs.
        /// </summary>
        [Description("The clock runs")]
        ClockOn = 1 << 3,
    }

    /// <summary>
    /// Bits of the reset register.
    /// </summary>
    [Flags]
    public enum RP5C01AResetBits : byte
    {
        /// <summary>
        /// Clears the alarm registers.
        /// </summary>
        [Description("Clears the alarm registers")]
        AlarmReset = 1 << 0,

        /// <summary>
        /// Clears the divider below one second.
        /// </summary>
        [Description("Clears the divider below one second")]
        DividerReset = 1 << 1,
    }
}
