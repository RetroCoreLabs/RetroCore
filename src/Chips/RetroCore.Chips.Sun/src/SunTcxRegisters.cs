//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   SPARCstation 4 PROM, the register names and bit drawings its FCode driver holds (file offsets 0x16400 to 0x16F0F); no manual was found
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The four ports of the colour chip.
    /// </summary>
    public enum SunTcxDacPort
    {
        /// <summary>
        /// Number of the colour or register that is reached.
        /// </summary>
        [Description("Number of the colour or register that is reached")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Address = 0x0,

        /// <summary>
        /// Red, green and blue of a colour, in turn; every read moves on.
        /// </summary>
        [Description("Red, green and blue of a colour, in turn; every read moves on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Palette = 0x4,

        /// <summary>
        /// The register that the address port names, 4 to 7.
        /// </summary>
        [Description("The register that the address port names, 4 to 7")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Control = 0x8,

        /// <summary>
        /// Red, green and blue of an overlay colour, in turn; every read moves on.
        /// </summary>
        [Description("Red, green and blue of an overlay colour, in turn; every read moves on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Overlay = 0xC,
    }

    /// <summary>
    /// The lines to the clock chip.
    /// </summary>
    public enum SunTcxClockRegister
    {
        /// <summary>
        /// A write sets the lines; the setting goes in bit by bit.
        /// </summary>
        [Description("A write sets the lines; the setting goes in bit by bit")]
        [ChipRegisterBits(typeof(SunTcxClockBits), Access = RegisterAccess.ReadWrite)]
        Clock = 0,
    }

    /// <summary>
    /// Lines of the clock chip.
    /// </summary>
    [Flags]
    public enum SunTcxClockBits : byte
    {
        /// <summary>
        /// Picks the setting; a read gives the bits of an answer here.
        /// </summary>
        [Description("Picks the setting; a read gives the bits of an answer here")]
        Select0 = 1 << 0,

        /// <summary>
        /// Picks the setting.
        /// </summary>
        [Description("Picks the setting")]
        Select1 = 1 << 1,

        /// <summary>
        /// Picks the setting; data line during a message.
        /// </summary>
        [Description("Picks the setting; data line during a message")]
        Data = 1 << 2,

        /// <summary>
        /// Picks the setting; strobe line during a message.
        /// </summary>
        [Description("Picks the setting; strobe line during a message")]
        Strobe = 1 << 3,
    }

    /// <summary>
    /// Registers of the video chip.
    /// </summary>
    public enum SunTcxRegister
    {
        /// <summary>
        /// What the chip is, and its reset.
        /// </summary>
        [Description("What the chip is, and its reset")]
        [ChipRegisterBits(typeof(SunTcxConfigBits), Access = RegisterAccess.ReadWrite)]
        Config = 0x00,

        /// <summary>
        /// Memory size, delays and refresh.
        /// </summary>
        [Description("Memory size, delays and refresh")]
        [ChipRegisterBits(typeof(SunTcxStrappingBits), Access = RegisterAccess.ReadWrite)]
        Strapping = 0x40,

        /// <summary>
        /// Kind of monitor, and the lines to it.
        /// </summary>
        [Description("Kind of monitor, and the lines to it")]
        [ChipRegisterBits(typeof(SunTcxSenseBits), Access = RegisterAccess.ReadWrite)]
        SenseBus = 0x80,

        /// <summary>
        /// Picture, sync and interrupt.
        /// </summary>
        [Description("Picture, sync and interrupt")]
        [ChipRegisterBits(typeof(SunTcxMiscBits), Access = RegisterAccess.ReadWrite)]
        Misc = 0x98,

        /// <summary>
        /// Line that is drawn now.
        /// </summary>
        [Description("Line that is drawn now")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        LineCount = 0x9C,

        /// <summary>
        /// Start of the horizontal sync, in 4 pixels.
        /// </summary>
        [Description("Start of the horizontal sync, in 4 pixels")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HorizontalSyncStart = 0xA0,

        /// <summary>
        /// End of the horizontal sync, in 4 pixels.
        /// </summary>
        [Description("End of the horizontal sync, in 4 pixels")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HorizontalSyncEnd = 0xA4,

        /// <summary>
        /// Start of the visible part of a line, in 4 pixels.
        /// </summary>
        [Description("Start of the visible part of a line, in 4 pixels")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HorizontalDisplayStart = 0xA8,

        /// <summary>
        /// End of the horizontal sync during the vertical sync.
        /// </summary>
        [Description("End of the horizontal sync during the vertical sync")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SyncEndInVertical = 0xAC,

        /// <summary>
        /// End of the line, in 4 pixels; sets its length.
        /// </summary>
        [Description("End of the line, in 4 pixels; sets its length")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HorizontalDisplayEnd = 0xB0,

        /// <summary>
        /// First line of the vertical sync.
        /// </summary>
        [Description("First line of the vertical sync")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalSyncStart = 0xC0,

        /// <summary>
        /// Last line of the vertical sync.
        /// </summary>
        [Description("Last line of the vertical sync")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalSyncEnd = 0xC4,

        /// <summary>
        /// First visible line.
        /// </summary>
        [Description("First visible line")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalDisplayStart = 0xC8,

        /// <summary>
        /// Last line; sets the number of lines.
        /// </summary>
        [Description("Last line; sets the number of lines")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalDisplayEnd = 0xCC,
    }

    /// <summary>
    /// Bits of the configuration register.
    /// </summary>
    [Flags]
    public enum SunTcxConfigBits : uint
    {
        /// <summary>
        /// Resets the chip.
        /// </summary>
        [Description("Resets the chip")]
        Reset = 1u << 15,

        /// <summary>
        /// Version of the chip.
        /// </summary>
        [Description("Version of the chip")]
        Revision = 0x00F00000u,

        /// <summary>
        /// Kind of board.
        /// </summary>
        [Description("Kind of board")]
        BoardId = 0xF0000000u,
    }

    /// <summary>
    /// Bits of the strapping register, with the short names of the PROM where their meaning is not known.
    /// </summary>
    [Flags]
    public enum SunTcxStrappingBits : uint
    {
        /// <summary>
        /// Clocks between two memory refreshes.
        /// </summary>
        [Description("Clocks between two memory refreshes")]
        RefreshPeriod = 0x00000FFFu,

        /// <summary>
        /// ERFR in the PROM; meaning not known.
        /// </summary>
        [Description("ERFR in the PROM; meaning not known")]
        Erfr = 1u << 12,

        /// <summary>
        /// ESCK in the PROM; meaning not known.
        /// </summary>
        [Description("ESCK in the PROM; meaning not known")]
        Esck = 1u << 13,

        /// <summary>
        /// DELA in the PROM; meaning not known.
        /// </summary>
        [Description("DELA in the PROM; meaning not known")]
        Delay = 1u << 14,

        /// <summary>
        /// SIZE in the PROM; meaning not known.
        /// </summary>
        [Description("SIZE in the PROM; meaning not known")]
        MemorySize = 1u << 15,

        /// <summary>
        /// S-HS in the PROM; meaning not known.
        /// </summary>
        [Description("S-HS in the PROM; meaning not known")]
        SenseHs = 1u << 16,

        /// <summary>
        /// S-VS in the PROM; meaning not known.
        /// </summary>
        [Description("S-VS in the PROM; meaning not known")]
        SenseVs = 1u << 17,

        /// <summary>
        /// DRWS in the PROM; meaning not known.
        /// </summary>
        [Description("DRWS in the PROM; meaning not known")]
        Drws = 1u << 18,

        /// <summary>
        /// DWWS in the PROM; meaning not known.
        /// </summary>
        [Description("DWWS in the PROM; meaning not known")]
        Dwws = 1u << 19,

        /// <summary>
        /// Size of the video memory.
        /// </summary>
        [Description("Size of the video memory")]
        FrameBufferSize = 0x0C000000u,

        /// <summary>
        /// State at power on.
        /// </summary>
        [Description("State at power on")]
        PowerOnReset = 0x30000000u,

        /// <summary>
        /// E-RE in the PROM; meaning not known.
        /// </summary>
        [Description("E-RE in the PROM; meaning not known")]
        Eree = 1u << 31,
    }

    /// <summary>
    /// Bits of the sense bus register.
    /// </summary>
    [Flags]
    public enum SunTcxSenseBits : uint
    {
        /// <summary>
        /// Clock line to the monitor.
        /// </summary>
        [Description("Clock line to the monitor")]
        Clock = 1u << 24,

        /// <summary>
        /// Data line to the monitor.
        /// </summary>
        [Description("Data line to the monitor")]
        Transmit = 1u << 25,

        /// <summary>
        /// Data line from the monitor.
        /// </summary>
        [Description("Data line from the monitor")]
        Receive = 1u << 26,

        /// <summary>
        /// The lines to the monitor are off.
        /// </summary>
        [Description("The lines to the monitor are off")]
        Disable = 1u << 27,

        /// <summary>
        /// Kind of monitor; 3 here.
        /// </summary>
        [Description("Kind of monitor; 3 here")]
        MonitorId = 0x70000000u,
    }

    /// <summary>
    /// Bits of the miscellaneous register.
    /// </summary>
    [Flags]
    public enum SunTcxMiscBits : uint
    {
        /// <summary>
        /// The vertical blank interrupt came.
        /// </summary>
        [Description("The vertical blank interrupt came")]
        Interrupt = 1u << 4,

        /// <summary>
        /// The vertical blank interrupts.
        /// </summary>
        [Description("The vertical blank interrupts")]
        InterruptEnable = 1u << 5,

        /// <summary>
        /// The vertical blank is on.
        /// </summary>
        [Description("The vertical blank is on")]
        VerticalBlank = 1u << 6,

        /// <summary>
        /// The sync output is on.
        /// </summary>
        [Description("The sync output is on")]
        SyncEnable = 1u << 7,

        /// <summary>
        /// The vertical sync is on.
        /// </summary>
        [Description("The vertical sync is on")]
        VerticalSync = 1u << 8,

        /// <summary>
        /// The horizontal sync is on.
        /// </summary>
        [Description("The horizontal sync is on")]
        HorizontalSync = 1u << 9,

        /// <summary>
        /// The picture is shown.
        /// </summary>
        [Description("The picture is shown")]
        VideoEnable = 1u << 10,

        /// <summary>
        /// D-HS in the PROM: turns the horizontal sync off.
        /// </summary>
        [Description("D-HS in the PROM: turns the horizontal sync off")]
        HorizontalSyncOff = 1u << 24,

        /// <summary>
        /// D-VS in the PROM: turns the vertical sync off.
        /// </summary>
        [Description("D-VS in the PROM: turns the vertical sync off")]
        VerticalSyncOff = 1u << 25,

        /// <summary>
        /// HS-L in the PROM: level of the horizontal sync.
        /// </summary>
        [Description("HS-L in the PROM: level of the horizontal sync")]
        HorizontalSyncLevel = 1u << 26,

        /// <summary>
        /// VS-L in the PROM: level of the vertical sync.
        /// </summary>
        [Description("VS-L in the PROM: level of the vertical sync")]
        VerticalSyncLevel = 1u << 27,

        /// <summary>
        /// SEI in the PROM: interrupt of the monitor lines.
        /// </summary>
        [Description("SEI in the PROM: interrupt of the monitor lines")]
        SerialInterrupt = 1u << 28,

        /// <summary>
        /// EN-SEI in the PROM: allows that interrupt.
        /// </summary>
        [Description("EN-SEI in the PROM: allows that interrupt")]
        SerialInterruptEnable = 1u << 29,
    }
}
