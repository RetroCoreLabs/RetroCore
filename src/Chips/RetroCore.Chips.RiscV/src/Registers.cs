//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The register maps the chip browser (chip.ports, chip.read, chip.dump) shows for the chips in
// this package. Each value is the byte offset from the chip's base address. The chip browser
// reads one byte per register, the lowest byte of a 32-bit or 64-bit register.
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.RiscV
{
    /// <summary>
    /// CLINT registers of hart 0; hart n's msip is 4 x n further on and its mtimecmp 8 x n.
    /// </summary>
    public enum ClintRegister : uint
    {
        /// <summary>
        /// Machine software interrupt pending of hart 0.
        /// </summary>
        [Description("msip, hart 0 (32-bit): bit 0 drives the hart's MSIP line; hart n at 4 x n")]
        [ChipRegisterBits(typeof(ClintMsipBits), Access = RegisterAccess.ReadWrite)]
        Msip0 = Clint.MsipBase,

        /// <summary>
        /// Low word of hart 0's timer compare value.
        /// </summary>
        [Description("mtimecmp, hart 0, low word: MTIP is high while mtime is at or past mtimecmp; hart n at 8 x n")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Mtimecmp0Low = Clint.MtimecmpBase,

        /// <summary>
        /// High word of hart 0's timer compare value.
        /// </summary>
        [Description("mtimecmp, hart 0, high word")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Mtimecmp0High = Clint.MtimecmpBase + 4,

        /// <summary>
        /// Low word of the machine timer.
        /// </summary>
        [Description("mtime, low word: the timebase tick count; a write moves the count")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        MtimeLow = Clint.MtimeOffset,

        /// <summary>
        /// High word of the machine timer.
        /// </summary>
        [Description("mtime, high word")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        MtimeHigh = Clint.MtimeOffset + 4,
    }

    /// <summary>
    /// The bit of a CLINT msip register.
    /// </summary>
    [Flags]
    public enum ClintMsipBits : byte
    {
        /// <summary>
        /// The hart's machine software interrupt.
        /// </summary>
        [Description("MSIP: 1 = machine software interrupt pending for the hart")]
        Msip = 1 << 0,
    }

    /// <summary>
    /// PLIC registers of source 1, the first two pending and enable words, and contexts 0 and 1.
    /// </summary>
    /// <remarks>
    /// Source n's priority is at 4 x n; pending and enable words hold 32 sources each; context c's
    /// enables are at 0x2000 + 0x80 x c and its threshold and claim at 0x200000 + 0x1000 x c. On
    /// QEMU's virt board context 0 is hart 0 in M-mode and context 1 hart 0 in S-mode.
    /// </remarks>
    public enum PlicRegister : uint
    {
        /// <summary>
        /// Priority of source 0, which does not exist.
        /// </summary>
        [Description("Priority, source 0: does not exist, reads 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Priority0 = 0x000000,

        /// <summary>
        /// Priority of source 1.
        /// </summary>
        [Description("Priority, source 1 (bits 2:0, 0 = never interrupts); source n at 4 x n")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Priority1 = 0x000004,

        /// <summary>
        /// Pending bits of sources 0 to 31.
        /// </summary>
        [Description("Pending, sources 0 to 31 (bit n = source n)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Pending0 = 0x001000,

        /// <summary>
        /// Pending bits of sources 32 to 63.
        /// </summary>
        [Description("Pending, sources 32 to 63")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Pending1 = 0x001004,

        /// <summary>
        /// Enable bits of sources 0 to 31 for context 0.
        /// </summary>
        [Description("Enable, context 0, sources 0 to 31")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Enable0Word0 = 0x002000,

        /// <summary>
        /// Enable bits of sources 32 to 63 for context 0.
        /// </summary>
        [Description("Enable, context 0, sources 32 to 63")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Enable0Word1 = 0x002004,

        /// <summary>
        /// Enable bits of sources 0 to 31 for context 1.
        /// </summary>
        [Description("Enable, context 1, sources 0 to 31")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Enable1Word0 = 0x002080,

        /// <summary>
        /// Enable bits of sources 32 to 63 for context 1.
        /// </summary>
        [Description("Enable, context 1, sources 32 to 63")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Enable1Word1 = 0x002084,

        /// <summary>
        /// Priority threshold of context 0.
        /// </summary>
        [Description("Threshold, context 0: only priorities above it interrupt")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Threshold0 = 0x200000,

        /// <summary>
        /// Claim and complete of context 0.
        /// </summary>
        [Description("Claim/complete, context 0: a read claims the best pending source, a write of its ID completes it")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Claim0 = 0x200004,

        /// <summary>
        /// Priority threshold of context 1.
        /// </summary>
        [Description("Threshold, context 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Threshold1 = 0x201000,

        /// <summary>
        /// Claim and complete of context 1.
        /// </summary>
        [Description("Claim/complete, context 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Claim1 = 0x201004,
    }

    /// <summary>
    /// Goldfish RTC registers, in the layout of Linux's timer-goldfish.h.
    /// </summary>
    public enum GoldfishRtcRegister : uint
    {
        /// <summary>
        /// Low word of the time.
        /// </summary>
        [Description("TIME_LOW: nanoseconds since 1970, low word; reading it latches TIME_HIGH; writing it sets the time")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        TimeLow = GoldfishRtc.TimeLow,

        /// <summary>
        /// High word of the time.
        /// </summary>
        [Description("TIME_HIGH: high word, as latched by the last TIME_LOW read; write it before TIME_LOW")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TimeHigh = GoldfishRtc.TimeHigh,

        /// <summary>
        /// Low word of the alarm.
        /// </summary>
        [Description("ALARM_LOW: alarm time, low word; writing it arms the alarm")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AlarmLow = GoldfishRtc.AlarmLow,

        /// <summary>
        /// High word of the alarm.
        /// </summary>
        [Description("ALARM_HIGH: alarm time, high word; write it before ALARM_LOW")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AlarmHigh = GoldfishRtc.AlarmHigh,

        /// <summary>
        /// Interrupt enable.
        /// </summary>
        [Description("IRQ_ENABLED: bit 0 lets a firing alarm raise the interrupt")]
        [ChipRegisterBits(typeof(GoldfishRtcEnableBits), Access = RegisterAccess.ReadWrite)]
        IrqEnabled = GoldfishRtc.IrqEnabled,

        /// <summary>
        /// Disarms the alarm.
        /// </summary>
        [Description("CLEAR_ALARM: any write disarms the alarm")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ClearAlarm = GoldfishRtc.ClearAlarm,

        /// <summary>
        /// Whether the alarm is armed.
        /// </summary>
        [Description("ALARM_STATUS: bit 0 = alarm armed")]
        [ChipRegisterBits(typeof(GoldfishRtcAlarmBits), Access = RegisterAccess.ReadOnly)]
        AlarmStatus = GoldfishRtc.AlarmStatus,

        /// <summary>
        /// Lowers the interrupt line.
        /// </summary>
        [Description("CLEAR_INTERRUPT: any write lowers the interrupt line")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ClearInterrupt = GoldfishRtc.ClearInterrupt,
    }

    /// <summary>
    /// The bit of the Goldfish RTC's IRQ_ENABLED register.
    /// </summary>
    [Flags]
    public enum GoldfishRtcEnableBits : byte
    {
        /// <summary>
        /// The alarm may raise the interrupt.
        /// </summary>
        [Description("1 = a firing alarm raises the interrupt line")]
        Enabled = 1 << 0,
    }

    /// <summary>
    /// The bit of the Goldfish RTC's ALARM_STATUS register.
    /// </summary>
    [Flags]
    public enum GoldfishRtcAlarmBits : byte
    {
        /// <summary>
        /// The alarm is armed.
        /// </summary>
        [Description("1 = the alarm is armed and has not fired")]
        Armed = 1 << 0,
    }

    /// <summary>
    /// The SiFive test device's one register.
    /// </summary>
    public enum SiFiveTestRegister : uint
    {
        /// <summary>
        /// The finisher command.
        /// </summary>
        [Description("Command (32-bit): 0x5555 power off, 0x7777 reset, 0x3333 fail with the exit code in bits 31:16; reads 0")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Command = 0,
    }
}
