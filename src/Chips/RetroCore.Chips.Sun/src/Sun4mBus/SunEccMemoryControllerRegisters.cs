//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   950-1373-01 Sun-4M System Architecture, Rev 50, July 1991, section 5.5 and appendix A.II.4 (SPARCstation 10)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// Registers of the memory controller.
    /// </summary>
    public enum SunEccMemoryRegister
    {
        /// <summary>
        /// Error checking, its interrupt, and refresh.
        /// </summary>
        [Description("Error checking, its interrupt, and refresh")]
        [ChipRegisterBits(typeof(SunEccEnableBits), Access = RegisterAccess.ReadWrite)]
        Enable = 0x00,

        /// <summary>
        /// Memory timing and refresh interval.
        /// </summary>
        [Description("Memory timing and refresh interval")]
        [ChipRegisterBits(typeof(SunEccDelayBits), Access = RegisterAccess.ReadWrite)]
        Delay = 0x04,

        /// <summary>
        /// What memory error happened; any write clears it.
        /// </summary>
        [Description("What memory error happened; any write clears it")]
        [ChipRegisterBits(typeof(SunEccFaultStatusBits), Access = RegisterAccess.ReadWrite)]
        FaultStatus = 0x08,

        /// <summary>
        /// Kind of video memory module in each of four slots.
        /// </summary>
        [Description("Kind of video memory module in each of four slots")]
        [ChipRegisterBits(typeof(SunEccVideoConfigurationBits), Access = RegisterAccess.ReadWrite)]
        VideoConfiguration = 0x0C,

        /// <summary>
        /// Who made the failed access, and the top of its address.
        /// </summary>
        [Description("Who made the failed access, and the top of its address")]
        [ChipRegisterBits(typeof(SunEccFaultAddressBits), Access = RegisterAccess.ReadOnly)]
        FaultAddress0 = 0x10,

        /// <summary>
        /// Physical address bits 31 to 0 of the failed access.
        /// </summary>
        [Description("Physical address bits 31 to 0 of the failed access")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        FaultAddress1 = 0x14,

        /// <summary>
        /// Test: check bits written in place of the right ones.
        /// </summary>
        [Description("Test: check bits written in place of the right ones")]
        [ChipRegisterBits(typeof(SunEccDiagnosticBits), Access = RegisterAccess.ReadWrite)]
        Diagnostic = 0x18,
    }

    /// <summary>
    /// Bits of the memory enable register.
    /// </summary>
    [Flags]
    public enum SunEccEnableBits : uint
    {
        /// <summary>
        /// Memory errors are checked and corrected.
        /// </summary>
        [Description("Memory errors are checked and corrected")]
        CheckEnable = 1u << 0,

        /// <summary>
        /// A corrected error gives an interrupt.
        /// </summary>
        [Description("A corrected error gives an interrupt")]
        CorrectedInterrupt = 1u << 1,

        /// <summary>
        /// Memory modules that are refreshed, one bit for each socket.
        /// </summary>
        [Description("Memory modules that are refreshed, one bit for each socket")]
        RefreshRows = 0x000003FCu,

        /// <summary>
        /// The controller does not answer cache invalidate cycles.
        /// </summary>
        [Description("The controller does not answer cache invalidate cycles")]
        NoInvalidateAnswer = 1u << 11,

        /// <summary>
        /// Version of the controller (read only).
        /// </summary>
        [Description("Version of the controller (read only)")]
        Version = 0x0F000000u,

        /// <summary>
        /// Implementation of the controller (read only).
        /// </summary>
        [Description("Implementation of the controller (read only)")]
        Implementation = 0xF0000000u,
    }

    /// <summary>
    /// Bits of the memory delay register.
    /// </summary>
    [Flags]
    public enum SunEccDelayBits : uint
    {
        /// <summary>
        /// Clocks between two refresh cycles.
        /// </summary>
        [Description("Clocks between two refresh cycles")]
        RefreshInterval = 0x000003FFu,

        /// <summary>
        /// Delay before the first data is ready.
        /// </summary>
        [Description("Delay before the first data is ready")]
        FirstReadyDelay = 0x00001C00u,

        /// <summary>
        /// Delay before a cache invalidate cycle is answered.
        /// </summary>
        [Description("Delay before a cache invalidate cycle is answered")]
        InvalidateDelay = 0x0000E000u,

        /// <summary>
        /// Bus wait for masters 0 to 7 after graphics.
        /// </summary>
        [Description("Bus wait for masters 0 to 7 after graphics")]
        LowMasterDelay = 0x001F0000u,

        /// <summary>
        /// Bus wait for masters 8 to 15 after graphics.
        /// </summary>
        [Description("Bus wait for masters 8 to 15 after graphics")]
        HighMasterDelay = 0x03E00000u,

        /// <summary>
        /// Bus wait for graphics.
        /// </summary>
        [Description("Bus wait for graphics")]
        GraphicsDelay = 0x7C000000u,

        /// <summary>
        /// Test bit of the refresh counter; this controller does not store it.
        /// </summary>
        [Description("Test bit of the refresh counter; this controller does not store it")]
        RefreshLoadControl = 1u << 31,
    }

    /// <summary>
    /// Bits of the fault status register.
    /// </summary>
    [Flags]
    public enum SunEccFaultStatusBits : uint
    {
        /// <summary>
        /// A one-bit error was corrected.
        /// </summary>
        [Description("A one-bit error was corrected")]
        Corrected = 1u << 0,

        /// <summary>
        /// A write to expansion memory got no answer.
        /// </summary>
        [Description("A write to expansion memory got no answer")]
        Timeout = 1u << 2,

        /// <summary>
        /// An error that cannot be corrected.
        /// </summary>
        [Description("An error that cannot be corrected")]
        Uncorrectable = 1u << 3,

        /// <summary>
        /// Which 8 bytes of the block had the corrected error.
        /// </summary>
        [Description("Which 8 bytes of the block had the corrected error")]
        DoubleWord = 0x000000F0u,

        /// <summary>
        /// Code that tells which bit was wrong.
        /// </summary>
        [Description("Code that tells which bit was wrong")]
        Syndrome = 0x0000FF00u,

        /// <summary>
        /// More errors came after this one.
        /// </summary>
        [Description("More errors came after this one")]
        MultipleErrors = 1u << 16,
    }

    /// <summary>
    /// Bits of the video configuration register; 0 = ordinary memory or empty.
    /// </summary>
    [Flags]
    public enum SunEccVideoConfigurationBits : uint
    {
        /// <summary>
        /// Video memory in slot 4.
        /// </summary>
        [Description("Video memory in slot 4")]
        Slot4 = 0x00000003u,

        /// <summary>
        /// Video memory in slot 5.
        /// </summary>
        [Description("Video memory in slot 5")]
        Slot5 = 0x0000000Cu,

        /// <summary>
        /// Video memory in slot 6.
        /// </summary>
        [Description("Video memory in slot 6")]
        Slot6 = 0x00000030u,

        /// <summary>
        /// Video memory in slot 7.
        /// </summary>
        [Description("Video memory in slot 7")]
        Slot7 = 0x000000C0u,
    }

    /// <summary>
    /// Bits of fault address register 0.
    /// </summary>
    [Flags]
    public enum SunEccFaultAddressBits : uint
    {
        /// <summary>
        /// Physical address bits 35 to 32.
        /// </summary>
        [Description("Physical address bits 35 to 32")]
        AddressHigh = 0x0000000Fu,

        /// <summary>
        /// Kind of bus cycle.
        /// </summary>
        [Description("Kind of bus cycle")]
        Type = 0x000000F0u,

        /// <summary>
        /// Size code of the cycle.
        /// </summary>
        [Description("Size code of the cycle")]
        Size = 0x00000700u,

        /// <summary>
        /// The page may be kept in a cache.
        /// </summary>
        [Description("The page may be kept in a cache")]
        Cacheable = 1u << 11,

        /// <summary>
        /// The error came in an uninterruptible cycle.
        /// </summary>
        [Description("The error came in an uninterruptible cycle")]
        Locked = 1u << 12,

        /// <summary>
        /// The processor was in boot mode.
        /// </summary>
        [Description("The processor was in boot mode")]
        BootMode = 1u << 13,

        /// <summary>
        /// Virtual address bits 19 to 12.
        /// </summary>
        [Description("Virtual address bits 19 to 12")]
        VirtualAddress = 0x003FC000u,

        /// <summary>
        /// The processor was in supervisor mode.
        /// </summary>
        [Description("The processor was in supervisor mode")]
        Supervisor = 1u << 27,

        /// <summary>
        /// Bus number of the master, 0 = device.
        /// </summary>
        [Description("Bus number of the master, 0 = device")]
        ModuleNumber = 0xF0000000u,
    }

    /// <summary>
    /// Bits of the diagnostic register.
    /// </summary>
    [Flags]
    public enum SunEccDiagnosticBits : uint
    {
        /// <summary>
        /// Check bits to use.
        /// </summary>
        [Description("Check bits to use")]
        CheckBits = 0x000000FFu,

        /// <summary>
        /// Use the check bits above.
        /// </summary>
        [Description("Use the check bits above")]
        Force = 1u << 10,
    }
}
