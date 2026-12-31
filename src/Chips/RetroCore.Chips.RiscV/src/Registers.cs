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
        [Description("Priority of source 1; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority1 = 0x000004,

        /// <summary>
        /// Pending bits of sources 0 to 31.
        /// </summary>
        [Description("Sources 0 to 31 that wait, one bit each")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Pending0 = 0x001000,

        /// <summary>
        /// Pending bits of sources 32 to 63.
        /// </summary>
        [Description("Sources 32 to 53 that wait, one bit each")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Pending1 = 0x001004,

        /// <summary>
        /// Enable bits of sources 0 to 31 for context 0.
        /// </summary>
        [Description("Context 0 (machine mode): sources 0 to 31 it listens to")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Enable0Word0 = 0x002000,

        /// <summary>
        /// Enable bits of sources 32 to 63 for context 0.
        /// </summary>
        [Description("Context 0 (machine mode): sources 32 to 53 it listens to")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Enable0Word1 = 0x002004,

        /// <summary>
        /// Enable bits of sources 0 to 31 for context 1.
        /// </summary>
        [Description("Context 1 (supervisor mode): sources 0 to 31 it listens to")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Enable1Word0 = 0x002080,

        /// <summary>
        /// Enable bits of sources 32 to 63 for context 1.
        /// </summary>
        [Description("Context 1 (supervisor mode): sources 32 to 53 it listens to")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Enable1Word1 = 0x002084,

        /// <summary>
        /// Priority threshold of context 0.
        /// </summary>
        [Description("Context 0: only priorities above this interrupt")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Threshold0 = 0x200000,

        /// <summary>
        /// Claim and complete of context 0.
        /// </summary>
        [Description("Context 0: a read takes the best source, a write says it is done")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Claim0 = 0x200004,

        /// <summary>
        /// Priority threshold of context 1.
        /// </summary>
        [Description("Context 1: only priorities above this interrupt")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Threshold1 = 0x201000,

        /// <summary>
        /// Claim and complete of context 1.
        /// </summary>
        [Description("Context 1: a read takes the best source, a write says it is done")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Claim1 = 0x201004,

        /// <summary>
        /// Priority of source 2; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 2; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority2 = 0x000008,

        /// <summary>
        /// Priority of source 3; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 3; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority3 = 0x00000C,

        /// <summary>
        /// Priority of source 4; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 4; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority4 = 0x000010,

        /// <summary>
        /// Priority of source 5; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 5; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority5 = 0x000014,

        /// <summary>
        /// Priority of source 6; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 6; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority6 = 0x000018,

        /// <summary>
        /// Priority of source 7; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 7; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority7 = 0x00001C,

        /// <summary>
        /// Priority of source 8; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 8; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority8 = 0x000020,

        /// <summary>
        /// Priority of source 9; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 9; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority9 = 0x000024,

        /// <summary>
        /// Priority of source 10; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 10; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority10 = 0x000028,

        /// <summary>
        /// Priority of source 11; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 11; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority11 = 0x00002C,

        /// <summary>
        /// Priority of source 12; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 12; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority12 = 0x000030,

        /// <summary>
        /// Priority of source 13; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 13; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority13 = 0x000034,

        /// <summary>
        /// Priority of source 14; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 14; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority14 = 0x000038,

        /// <summary>
        /// Priority of source 15; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 15; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority15 = 0x00003C,

        /// <summary>
        /// Priority of source 16; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 16; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority16 = 0x000040,

        /// <summary>
        /// Priority of source 17; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 17; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority17 = 0x000044,

        /// <summary>
        /// Priority of source 18; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 18; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority18 = 0x000048,

        /// <summary>
        /// Priority of source 19; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 19; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority19 = 0x00004C,

        /// <summary>
        /// Priority of source 20; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 20; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority20 = 0x000050,

        /// <summary>
        /// Priority of source 21; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 21; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority21 = 0x000054,

        /// <summary>
        /// Priority of source 22; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 22; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority22 = 0x000058,

        /// <summary>
        /// Priority of source 23; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 23; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority23 = 0x00005C,

        /// <summary>
        /// Priority of source 24; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 24; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority24 = 0x000060,

        /// <summary>
        /// Priority of source 25; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 25; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority25 = 0x000064,

        /// <summary>
        /// Priority of source 26; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 26; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority26 = 0x000068,

        /// <summary>
        /// Priority of source 27; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 27; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority27 = 0x00006C,

        /// <summary>
        /// Priority of source 28; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 28; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority28 = 0x000070,

        /// <summary>
        /// Priority of source 29; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 29; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority29 = 0x000074,

        /// <summary>
        /// Priority of source 30; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 30; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority30 = 0x000078,

        /// <summary>
        /// Priority of source 31; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 31; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority31 = 0x00007C,

        /// <summary>
        /// Priority of source 32; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 32; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority32 = 0x000080,

        /// <summary>
        /// Priority of source 33; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 33; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority33 = 0x000084,

        /// <summary>
        /// Priority of source 34; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 34; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority34 = 0x000088,

        /// <summary>
        /// Priority of source 35; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 35; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority35 = 0x00008C,

        /// <summary>
        /// Priority of source 36; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 36; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority36 = 0x000090,

        /// <summary>
        /// Priority of source 37; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 37; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority37 = 0x000094,

        /// <summary>
        /// Priority of source 38; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 38; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority38 = 0x000098,

        /// <summary>
        /// Priority of source 39; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 39; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority39 = 0x00009C,

        /// <summary>
        /// Priority of source 40; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 40; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority40 = 0x0000A0,

        /// <summary>
        /// Priority of source 41; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 41; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority41 = 0x0000A4,

        /// <summary>
        /// Priority of source 42; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 42; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority42 = 0x0000A8,

        /// <summary>
        /// Priority of source 43; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 43; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority43 = 0x0000AC,

        /// <summary>
        /// Priority of source 44; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 44; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority44 = 0x0000B0,

        /// <summary>
        /// Priority of source 45; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 45; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority45 = 0x0000B4,

        /// <summary>
        /// Priority of source 46; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 46; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority46 = 0x0000B8,

        /// <summary>
        /// Priority of source 47; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 47; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority47 = 0x0000BC,

        /// <summary>
        /// Priority of source 48; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 48; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority48 = 0x0000C0,

        /// <summary>
        /// Priority of source 49; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 49; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority49 = 0x0000C4,

        /// <summary>
        /// Priority of source 50; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 50; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority50 = 0x0000C8,

        /// <summary>
        /// Priority of source 51; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 51; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority51 = 0x0000CC,

        /// <summary>
        /// Priority of source 52; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 52; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority52 = 0x0000D0,

        /// <summary>
        /// Priority of source 53; 0 = never interrupts.
        /// </summary>
        [Description("Priority of source 53; 0 = never interrupts")]
        [ChipRegisterBits(typeof(PlicPriorityBits), Access = RegisterAccess.ReadWrite)]
        Priority53 = 0x0000D4,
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
