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
    /// The 16 registers of the 6526.
    /// </summary>
    public enum Register : byte
    {
        /// <summary>
        /// Port A. Reads the level of the pins, writes the output latch.
        /// </summary>
        [Description("Port A. Reads the level of the pins, writes the output latch")]
        [ChipRegisterBits(typeof(CiaPortBits), Access = RegisterAccess.ReadWrite)]
        PRA = 0x00,

        /// <summary>
        /// Port B. As port A, but pins 6 and 7 show the timers when CRA or CRB asks for it.
        /// </summary>
        [Description("Port B. As port A, but pins 6 and 7 show the timers when CRA or CRB asks for it")]
        [ChipRegisterBits(typeof(CiaPortBits), Access = RegisterAccess.ReadWrite)]
        PRB = 0x01,

        /// <summary>
        /// Port A direction, one bit for each pin: 1 = output.
        /// </summary>
        [Description("Port A direction, one bit for each pin: 1 = output")]
        [ChipRegisterBits(typeof(CiaPortBits), Access = RegisterAccess.ReadWrite)]
        DDRA = 0x02,

        /// <summary>
        /// Port B direction, one bit for each pin: 1 = output.
        /// </summary>
        [Description("Port B direction, one bit for each pin: 1 = output")]
        [ChipRegisterBits(typeof(CiaPortBits), Access = RegisterAccess.ReadWrite)]
        DDRB = 0x03,

        /// <summary>
        /// Timer A, low byte. Read: the count now. Write: the start value.
        /// </summary>
        [Description("Timer A, low byte. Read: the count now. Write: the start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TALO = 0x04,

        /// <summary>
        /// Timer A, high byte. Read: the count now. Write: the start value.
        /// </summary>
        [Description("Timer A, high byte. Read: the count now. Write: the start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TAHI = 0x05,

        /// <summary>
        /// Timer B, low byte. Read: the count now. Write: the start value.
        /// </summary>
        [Description("Timer B, low byte. Read: the count now. Write: the start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TBLO = 0x06,

        /// <summary>
        /// Timer B, high byte. Read: the count now. Write: the start value.
        /// </summary>
        [Description("Timer B, high byte. Read: the count now. Write: the start value")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TBHI = 0x07,

        /// <summary>
        /// Time of day: tenths of a second. Reading it lets the time that was held go on.
        /// </summary>
        [Description("Time of day: tenths of a second. Reading it lets the time that was held go on")]
        [ChipRegisterBits(typeof(CiaTodTenthsBits), Access = RegisterAccess.ReadHasSideEffects)]
        TOD10TH = 0x08,

        /// <summary>
        /// Time of day: seconds.
        /// </summary>
        [Description("Time of day: seconds")]
        [ChipRegisterBits(typeof(CiaTodSixtyBits), Access = RegisterAccess.ReadWrite)]
        TODSEC = 0x09,

        /// <summary>
        /// Time of day: minutes.
        /// </summary>
        [Description("Time of day: minutes")]
        [ChipRegisterBits(typeof(CiaTodSixtyBits), Access = RegisterAccess.ReadWrite)]
        TODMIN = 0x0A,

        /// <summary>
        /// Time of day: hours. Reading it holds the time shown until the tenths are read.
        /// </summary>
        [Description("Time of day: hours. Reading it holds the time shown until the tenths are read")]
        [ChipRegisterBits(typeof(CiaTodHoursBits), Access = RegisterAccess.ReadHasSideEffects)]
        TODHR = 0x0B,

        /// <summary>
        /// Serial data: the byte to send, or the last one that came in.
        /// </summary>
        [Description("Serial data: the byte to send, or the last one that came in")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SDR = 0x0C,

        /// <summary>
        /// Interrupt flags. Reading clears them all. Writing sets or clears the mask (see the mask register).
        /// </summary>
        [Description("Interrupt flags. Reading clears them all. Writing sets or clears the mask (see the mask register)")]
        [ChipRegisterBits(typeof(CiaInterruptBits), Access = RegisterAccess.ReadHasSideEffects)]
        ICR = 0x0D,

        /// <summary>
        /// Control register A: timer A, serial port direction, mains frequency.
        /// </summary>
        [Description("Control register A: timer A, serial port direction, mains frequency")]
        [ChipRegisterBits(typeof(CiaControlABits), Access = RegisterAccess.ReadWrite)]
        CRA = 0x0E,

        /// <summary>
        /// Control register B: timer B, and whether writes to the time set the alarm.
        /// </summary>
        [Description("Control register B: timer B, and whether writes to the time set the alarm")]
        [ChipRegisterBits(typeof(CiaControlBBits), Access = RegisterAccess.ReadWrite)]
        CRB = 0x0F,
    }

    /// <summary>
    /// The four registers of the time of day, counted from register 8.
    /// </summary>
    public enum TimeOfDayRegister
    {
        /// <summary>
        /// Tenths of a second.
        /// </summary>
        Tenths = 0,

        /// <summary>
        /// Seconds.
        /// </summary>
        Seconds = 1,

        /// <summary>
        /// Minutes.
        /// </summary>
        Minutes = 2,

        /// <summary>
        /// Hours, with AM/PM in bit 7.
        /// </summary>
        Hours = 3,
    }

    /// <summary>
    /// Control register A.
    /// </summary>
    [Flags]
    public enum CraFlags : byte
    {
        /// <summary>
        /// Timer A runs.
        /// </summary>
        START = 1 << 0,

        /// <summary>
        /// Timer A shows on pin PB6.
        /// </summary>
        PBON = 1 << 1,

        /// <summary>
        /// PB6: 1 = changes at each underflow, 0 = a pulse of one clock.
        /// </summary>
        OUTMODE = 1 << 2,

        /// <summary>
        /// 1 = one-shot, 0 = continuous.
        /// </summary>
        RUNMODE = 1 << 3,

        /// <summary>
        /// Written 1: load the counter from the latch. Not stored, reads 0.
        /// </summary>
        LOAD = 1 << 4,

        /// <summary>
        /// Timer A counts: 1 = rising edges of CNT, 0 = clocks.
        /// </summary>
        INMODE = 1 << 5,

        /// <summary>
        /// Serial port: 1 = output, 0 = input.
        /// </summary>
        SPMODE = 1 << 6,

        /// <summary>
        /// TOD pin: 1 = 50 Hz, 0 = 60 Hz.
        /// </summary>
        TODIN = 1 << 7,
    }

    /// <summary>
    /// Control register B.
    /// </summary>
    [Flags]
    public enum CrbFlags : byte
    {
        /// <summary>
        /// Timer B runs.
        /// </summary>
        START = 1 << 0,

        /// <summary>
        /// Timer B shows on pin PB7.
        /// </summary>
        PBON = 1 << 1,

        /// <summary>
        /// PB7: 1 = changes at each underflow, 0 = a pulse of one clock.
        /// </summary>
        OUTMODE = 1 << 2,

        /// <summary>
        /// 1 = one-shot, 0 = continuous.
        /// </summary>
        RUNMODE = 1 << 3,

        /// <summary>
        /// Written 1: load the counter from the latch. Not stored, reads 0.
        /// </summary>
        LOAD = 1 << 4,

        /// <summary>
        /// With <see cref="INMODE1"/> 0: 1 = count rising edges of CNT, 0 = count clocks.
        /// With <see cref="INMODE1"/> 1: 1 = count only while CNT is high.
        /// </summary>
        INMODE0 = 1 << 5,

        /// <summary>
        /// 1 = count underflows of timer A.
        /// </summary>
        INMODE1 = 1 << 6,

        /// <summary>
        /// Writes to the time registers set: 1 = the alarm, 0 = the time.
        /// </summary>
        ALARM = 1 << 7,
    }

    /// <summary>
    /// The interrupt register, on reading the flags and on writing the mask.
    /// </summary>
    [Flags]
    public enum IcrFlags : byte
    {
        /// <summary>
        /// Nothing.
        /// </summary>
        NONE = 0,

        /// <summary>
        /// Underflow of timer A.
        /// </summary>
        TA = 1 << 0,

        /// <summary>
        /// Underflow of timer B.
        /// </summary>
        TB = 1 << 1,

        /// <summary>
        /// The time has reached the alarm.
        /// </summary>
        ALRM = 1 << 2,

        /// <summary>
        /// The serial port has sent or received a byte.
        /// </summary>
        SP = 1 << 3,

        /// <summary>
        /// Falling edge on the FLAG pin.
        /// </summary>
        FLG = 1 << 4,

        /// <summary>
        /// On reading: a source let through by the mask has come. On writing: 1 = set mask bits, 0 = clear them.
        /// </summary>
        IR = 1 << 7,

        /// <summary>
        /// All five sources.
        /// </summary>
        MASK_ALL = TA | TB | ALRM | SP | FLG,
    }
}
