//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Motorola.RTC.MC146818
{
    /// <summary>
    /// The two I/O ports of the MC146818 as the IBM PC/AT wires it, as offsets from the base
    /// port (0x70).
    /// </summary>
    /// <remarks>
    /// The chip itself has a multiplexed address/data bus; on the AT, port 0x70 latches the
    /// register index (bits 6-0) and the NMI mask (bit 7), and port 0x71 reads or writes the
    /// selected register (IBM PC AT Technical Reference, CMOS RAM section). Reading port 0x71
    /// while Register C is selected clears its interrupt flags.
    /// </remarks>
    public enum MC146818Port
    {
        /// <summary>
        /// Index port (0x70, write only): bits 6-0 select the register, bit 7 set masks NMI.
        /// </summary>
        [System.ComponentModel.Description("Index (write only) — bits 6-0 register index, bit 7 = 1 masks NMI")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Index = 0,

        /// <summary>
        /// Data port (0x71): the selected register. A read of Register C clears its flags.
        /// </summary>
        [System.ComponentModel.Description("Data — the selected register (a read of Register C clears its flags)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 1,
    }

    /// <summary>
    /// The MC146818 internal register indices (selected via the index port, then read
    /// or written via the data port). Registers 0x0E onward are battery-backed CMOS RAM;
    /// the IBM PC/AT BIOS stores its configuration there.
    /// </summary>
    /// <remarks>
    /// This chip uses INDIRECT register access (an index port plus a data port), so this enum
    /// is the chip's indirect register map (<c>[ChipIndirectRegisterMap]</c>); the chip
    /// browser reads it through <c>PeekIndirectRegister</c>, which neither moves the index nor
    /// clears Register C. The two ports are the flat map, <see cref="MC146818Port"/>. The AT
    /// CMOS-RAM assignments (0x10 floppy types,
    /// 0x15-0x18 / 0x30-0x31 memory size, 0x2E-0x2F checksum, 0x0F shutdown byte, 0x32
    /// century) are documented inline.
    /// </remarks>
    public enum MC146818Register
    {
        /// <summary>Seconds (00-59), BCD or binary per Register B bit 2.</summary>
        [System.ComponentModel.Description("Clock — seconds (00-59)")]
        Seconds = 0x00,

        /// <summary>Seconds alarm.</summary>
        [System.ComponentModel.Description("Alarm — seconds")]
        SecondsAlarm = 0x01,

        /// <summary>Minutes (00-59).</summary>
        [System.ComponentModel.Description("Clock — minutes (00-59)")]
        Minutes = 0x02,

        /// <summary>Minutes alarm.</summary>
        [System.ComponentModel.Description("Alarm — minutes")]
        MinutesAlarm = 0x03,

        /// <summary>Hours (00-23 or 01-12 per Register B bit 1).</summary>
        [System.ComponentModel.Description("Clock — hours (00-23 / 01-12)")]
        Hours = 0x04,

        /// <summary>Hours alarm.</summary>
        [System.ComponentModel.Description("Alarm — hours")]
        HoursAlarm = 0x05,

        /// <summary>Day of week (01-07).</summary>
        [System.ComponentModel.Description("Clock — day of week (01-07)")]
        DayOfWeek = 0x06,

        /// <summary>Day of month (01-31).</summary>
        [System.ComponentModel.Description("Clock — day of month (01-31)")]
        DayOfMonth = 0x07,

        /// <summary>Month (01-12).</summary>
        [System.ComponentModel.Description("Clock — month (01-12)")]
        Month = 0x08,

        /// <summary>Year (00-99).</summary>
        [System.ComponentModel.Description("Clock — year (00-99)")]
        Year = 0x09,

        /// <summary>Register A — UIP (bit 7, read-only), divider (bits 6-4), rate select (bits 3-0).</summary>
        [System.ComponentModel.Description("Register A — UIP / divider / periodic-rate select")]
        [ChipRegisterBits(typeof(MC146818RegisterA), Access = RegisterAccess.ReadWrite)]
        RegisterA = 0x0A,

        /// <summary>Register B — SET / PIE / AIE / UIE / SQWE / data-mode / 24-12 / DSE control bits.</summary>
        [System.ComponentModel.Description("Register B — control (SET, interrupt enables, data mode, 24/12h)")]
        [ChipRegisterBits(typeof(MC146818RegisterB), Access = RegisterAccess.ReadWrite)]
        RegisterB = 0x0B,

        /// <summary>Register C — interrupt flags IRQF/PF/AF/UF (read-only, cleared by reading).</summary>
        [System.ComponentModel.Description("Register C — interrupt request flags (read clears them)")]
        [ChipRegisterBits(typeof(MC146818RegisterC), Access = RegisterAccess.ReadHasSideEffects)]
        RegisterC = 0x0C,

        /// <summary>Register D — VRT (bit 7, valid RAM and time); reading returns VRT = 1.</summary>
        [System.ComponentModel.Description("Register D — VRT valid-RAM-and-time (read returns 1)")]
        [ChipRegisterBits(typeof(MC146818RegisterD), Access = RegisterAccess.ReadOnly)]
        RegisterD = 0x0D,

        /// <summary>Shutdown status byte — read by early POST after a CPU reset to resume protected→real handoff.</summary>
        [System.ComponentModel.Description("CMOS — shutdown status byte (protected→real resume code)")]
        ShutdownStatus = 0x0F,

        /// <summary>Floppy drive types (high nibble = drive 0, low nibble = drive 1).</summary>
        [System.ComponentModel.Description("CMOS — floppy drive types")]
        FloppyTypes = 0x10,

        /// <summary>Base memory size, low byte (KiB).</summary>
        [System.ComponentModel.Description("CMOS — base memory KiB, low byte")]
        BaseMemoryLow = 0x15,

        /// <summary>Base memory size, high byte (KiB).</summary>
        [System.ComponentModel.Description("CMOS — base memory KiB, high byte")]
        BaseMemoryHigh = 0x16,

        /// <summary>Extended memory size, low byte (KiB above 1 MB).</summary>
        [System.ComponentModel.Description("CMOS — extended memory KiB, low byte")]
        ExtMemoryLow = 0x17,

        /// <summary>Extended memory size, high byte (KiB above 1 MB).</summary>
        [System.ComponentModel.Description("CMOS — extended memory KiB, high byte")]
        ExtMemoryHigh = 0x18,

        /// <summary>Extended memory size copy, low byte (POST cross-check at 0x30).</summary>
        [System.ComponentModel.Description("CMOS — extended memory KiB copy, low byte")]
        ExtMemoryLow2 = 0x30,

        /// <summary>Extended memory size copy, high byte (POST cross-check at 0x31).</summary>
        [System.ComponentModel.Description("CMOS — extended memory KiB copy, high byte")]
        ExtMemoryHigh2 = 0x31,

        /// <summary>Century (BCD), set via the AT century-index convention (0x32).</summary>
        [System.ComponentModel.Description("CMOS — century (BCD)")]
        Century = 0x32,

        /// <summary>CMOS checksum, high byte (sum of 0x10-0x2D).</summary>
        [System.ComponentModel.Description("CMOS — configuration checksum, high byte")]
        ChecksumHigh = 0x2E,

        /// <summary>CMOS checksum, low byte (sum of 0x10-0x2D).</summary>
        [System.ComponentModel.Description("CMOS — configuration checksum, low byte")]
        ChecksumLow = 0x2F,
    }

    /// <summary>
    /// Register A bits (MC146818 data sheet, Register A).
    /// </summary>
    /// <remarks>
    /// Bits 3-0 (RS3-RS0) select the periodic interrupt rate, bits 6-4 (DV2-DV0) select the
    /// time-base divider (010 for the 32.768 kHz crystal the AT uses), and bit 7 (UIP) is a
    /// read-only flag set while an update cycle is coming or under way.
    /// </remarks>
    [Flags]
    public enum MC146818RegisterA : byte
    {
        /// <summary>
        /// Bits 3-0 (RS3-RS0): periodic interrupt rate select.
        /// </summary>
        [System.ComponentModel.Description("RS3-RS0 — periodic interrupt rate select (0 = off)")]
        RateSelect = 0x0F,

        /// <summary>
        /// Bits 6-4 (DV2-DV0): time-base divider select.
        /// </summary>
        [System.ComponentModel.Description("DV2-DV0 — time-base divider (010 = 32.768 kHz)")]
        Divider = 0x70,

        /// <summary>
        /// Bit 7 (UIP): update in progress (read only).
        /// </summary>
        [System.ComponentModel.Description("UIP — update in progress (read only)")]
        UpdateInProgress = 1 << 7,
    }

    /// <summary>
    /// Register D bits (MC146818 data sheet, Register D): only bit 7 is used.
    /// </summary>
    [Flags]
    public enum MC146818RegisterD : byte
    {
        /// <summary>
        /// Bit 7 (VRT): valid RAM and time; 0 means the battery ran down.
        /// </summary>
        [System.ComponentModel.Description("VRT — valid RAM and time (0 = battery ran down)")]
        ValidRamAndTime = 1 << 7,
    }

    /// <summary>
    /// Register B control bits (write).
    /// </summary>
    [Flags]
    public enum MC146818RegisterB : byte
    {
        /// <summary>Daylight savings enable.</summary>
        [System.ComponentModel.Description("Daylight savings enable")]
        DaylightSavings = 1 << 0,

        /// <summary>Hour format: 1 = 24-hour, 0 = 12-hour.</summary>
        [System.ComponentModel.Description("Hour format: 1 = 24-hour, 0 = 12-hour")]
        Hour24 = 1 << 1,

        /// <summary>Data mode: 1 = binary, 0 = BCD.</summary>
        [System.ComponentModel.Description("Data mode: 1 = binary, 0 = BCD")]
        BinaryMode = 1 << 2,

        /// <summary>Square-wave enable.</summary>
        [System.ComponentModel.Description("Square-wave output enable")]
        SquareWaveEnable = 1 << 3,

        /// <summary>Update-ended interrupt enable.</summary>
        [System.ComponentModel.Description("Update-ended interrupt enable")]
        UpdateIrqEnable = 1 << 4,

        /// <summary>Alarm interrupt enable.</summary>
        [System.ComponentModel.Description("Alarm interrupt enable")]
        AlarmIrqEnable = 1 << 5,

        /// <summary>Periodic interrupt enable.</summary>
        [System.ComponentModel.Description("Periodic interrupt enable")]
        PeriodicIrqEnable = 1 << 6,

        /// <summary>SET: 1 = halt updates so the clock can be written.</summary>
        [System.ComponentModel.Description("SET: 1 = halt clock updates for writing")]
        SetClock = 1 << 7,
    }

    /// <summary>
    /// Register C interrupt-flag bits (read-only; reading the register clears them).
    /// </summary>
    [Flags]
    public enum MC146818RegisterC : byte
    {
        /// <summary>Update-ended interrupt flag.</summary>
        [System.ComponentModel.Description("Update-ended interrupt flag")]
        UpdateFlag = 1 << 4,

        /// <summary>Alarm interrupt flag.</summary>
        [System.ComponentModel.Description("Alarm interrupt flag")]
        AlarmFlag = 1 << 5,

        /// <summary>Periodic interrupt flag.</summary>
        [System.ComponentModel.Description("Periodic interrupt flag")]
        PeriodicFlag = 1 << 6,

        /// <summary>Interrupt request flag (set when any enabled source fired).</summary>
        [System.ComponentModel.Description("IRQ request flag (any enabled source)")]
        IrqFlag = 1 << 7,
    }
}
