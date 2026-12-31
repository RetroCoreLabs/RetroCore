//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   National Semiconductor MM58167B data sheet TL/F/11070, table III (addresses) and figure 1 (interrupt registers)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.NationalSemi
{
    /// <summary>
    /// Registers of the clock; numbers are BCD.
    /// </summary>
    public enum Mm58167Register
    {
        /// <summary>
        /// Clock: thousandths of a second, in bits 7 to 4.
        /// </summary>
        [Description("Clock: thousandths of a second, in bits 7 to 4")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Milliseconds = 0x00,

        /// <summary>
        /// Clock: tenths and hundredths of a second.
        /// </summary>
        [Description("Clock: tenths and hundredths of a second")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Hundredths = 0x01,

        /// <summary>
        /// Clock: seconds, 00 to 59.
        /// </summary>
        [Description("Clock: seconds, 00 to 59")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Seconds = 0x02,

        /// <summary>
        /// Clock: minutes, 00 to 59.
        /// </summary>
        [Description("Clock: minutes, 00 to 59")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Minutes = 0x03,

        /// <summary>
        /// Clock: hours, 00 to 23.
        /// </summary>
        [Description("Clock: hours, 00 to 23")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Hours = 0x04,

        /// <summary>
        /// Clock: day of the week, 1 to 7.
        /// </summary>
        [Description("Clock: day of the week, 1 to 7")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        DayOfWeek = 0x05,

        /// <summary>
        /// Clock: day of the month, 01 to 31.
        /// </summary>
        [Description("Clock: day of the month, 01 to 31")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        DayOfMonth = 0x06,

        /// <summary>
        /// Clock: month, 01 to 12.
        /// </summary>
        [Description("Clock: month, 01 to 12")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Month = 0x07,

        /// <summary>
        /// Memory: alarm for thousandths of a second.
        /// </summary>
        [Description("Memory: alarm for thousandths of a second")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AlarmMilliseconds = 0x08,

        /// <summary>
        /// Memory: alarm for tenths and hundredths.
        /// </summary>
        [Description("Memory: alarm for tenths and hundredths")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AlarmHundredths = 0x09,

        /// <summary>
        /// Memory: alarm for seconds.
        /// </summary>
        [Description("Memory: alarm for seconds")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AlarmSeconds = 0x0A,

        /// <summary>
        /// Memory: alarm for minutes.
        /// </summary>
        [Description("Memory: alarm for minutes")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AlarmMinutes = 0x0B,

        /// <summary>
        /// Memory: alarm for hours.
        /// </summary>
        [Description("Memory: alarm for hours")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AlarmHours = 0x0C,

        /// <summary>
        /// Memory: alarm for the day of the week.
        /// </summary>
        [Description("Memory: alarm for the day of the week")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AlarmDayOfWeek = 0x0D,

        /// <summary>
        /// Memory: alarm for the day of the month.
        /// </summary>
        [Description("Memory: alarm for the day of the month")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AlarmDayOfMonth = 0x0E,

        /// <summary>
        /// Memory: alarm for the month.
        /// </summary>
        [Description("Memory: alarm for the month")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AlarmMonth = 0x0F,

        /// <summary>
        /// What caused the interrupt; a read clears it.
        /// </summary>
        [Description("What caused the interrupt; a read clears it")]
        [ChipRegisterBits(typeof(Mm58167InterruptBits), Access = RegisterAccess.ReadHasSideEffects)]
        InterruptStatus = 0x10,

        /// <summary>
        /// What may cause an interrupt.
        /// </summary>
        [Description("What may cause an interrupt")]
        [ChipRegisterBits(typeof(Mm58167InterruptBits), Access = RegisterAccess.WriteOnly)]
        InterruptControl = 0x11,

        /// <summary>
        /// Write FF to set the clock to zero.
        /// </summary>
        [Description("Write FF to set the clock to zero")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        CounterReset = 0x12,

        /// <summary>
        /// Write FF to clear the memory.
        /// </summary>
        [Description("Write FF to clear the memory")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        RamReset = 0x13,

        /// <summary>
        /// Says if the clock moved during a read; a read clears it.
        /// </summary>
        [Description("Says if the clock moved during a read; a read clears it")]
        [ChipRegisterBits(typeof(Mm58167RolloverBits), Access = RegisterAccess.ReadHasSideEffects)]
        Rollover = 0x14,

        /// <summary>
        /// Any write sets the seconds and below to zero.
        /// </summary>
        [Description("Any write sets the seconds and below to zero")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Go = 0x15,

        /// <summary>
        /// Alarm that also works on battery.
        /// </summary>
        [Description("Alarm that also works on battery")]
        [ChipRegisterBits(typeof(Mm58167StandbyBits), Access = RegisterAccess.WriteOnly)]
        StandbyInterrupt = 0x16,
    }

    /// <summary>
    /// Bits of the interrupt registers.
    /// </summary>
    [Flags]
    public enum Mm58167InterruptBits : byte
    {
        /// <summary>
        /// The clock is equal to the alarm.
        /// </summary>
        [Description("The clock is equal to the alarm")]
        Alarm = 1 << 0,

        /// <summary>
        /// Ten times a second.
        /// </summary>
        [Description("Ten times a second")]
        TenthSecond = 1 << 1,

        /// <summary>
        /// Once a second.
        /// </summary>
        [Description("Once a second")]
        Second = 1 << 2,

        /// <summary>
        /// Once a minute.
        /// </summary>
        [Description("Once a minute")]
        Minute = 1 << 3,

        /// <summary>
        /// Once an hour.
        /// </summary>
        [Description("Once an hour")]
        Hour = 1 << 4,

        /// <summary>
        /// Once a day.
        /// </summary>
        [Description("Once a day")]
        Day = 1 << 5,

        /// <summary>
        /// Once a week.
        /// </summary>
        [Description("Once a week")]
        Week = 1 << 6,

        /// <summary>
        /// Once a month.
        /// </summary>
        [Description("Once a month")]
        Month = 1 << 7,
    }

    /// <summary>
    /// Bits of the rollover register.
    /// </summary>
    [Flags]
    public enum Mm58167RolloverBits : byte
    {
        /// <summary>
        /// The clock moved during a read, so read it again.
        /// </summary>
        [Description("The clock moved during a read, so read it again")]
        Moved = 1 << 0,
    }

    /// <summary>
    /// Bits of the standby interrupt register.
    /// </summary>
    [Flags]
    public enum Mm58167StandbyBits : byte
    {
        /// <summary>
        /// The alarm pulls the standby line.
        /// </summary>
        [Description("The alarm pulls the standby line")]
        Enable = 1 << 0,
    }
}
