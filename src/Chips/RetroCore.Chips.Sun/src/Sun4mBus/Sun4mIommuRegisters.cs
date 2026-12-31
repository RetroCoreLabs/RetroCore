//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   801-3137-10 SPARCclassic Engine OEM Technical Manual, Part Two, microSPARC Reference Guide (TMS390S10),
//   section 4.0.6, Table 4.18 and Figures 4.16 to 4.24 (pages 46 to 54)
//   950-1373-01 Sun-4M System Architecture, Rev 50, July 1991, section 5.1.2 (arbiter enable register; the microSPARC guide does not list it)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// Registers of the I/O memory management unit.
    /// </summary>
    public enum Sun4mIommuRegister
    {
        /// <summary>
        /// On and off, and the size of the address range devices may use.
        /// </summary>
        [Description("On and off, and the size of the address range devices may use")]
        [ChipRegisterBits(typeof(Sun4mIommuControlBits), Access = RegisterAccess.ReadWrite)]
        Control = 0x0000,

        /// <summary>
        /// Where in memory the page table for devices begins.
        /// </summary>
        [Description("Where in memory the page table for devices begins")]
        [ChipRegisterBits(typeof(Sun4mIommuBaseBits), Access = RegisterAccess.ReadWrite)]
        BaseAddress = 0x0004,

        /// <summary>
        /// A write throws away all remembered device translations.
        /// </summary>
        [Description("A write throws away all remembered device translations")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        FlushAll = 0x0014,

        /// <summary>
        /// A write throws away the translation of one device page.
        /// </summary>
        [Description("A write throws away the translation of one device page")]
        [ChipRegisterBits(typeof(Sun4mIommuFlushPageBits), Access = RegisterAccess.WriteOnly)]
        FlushPage = 0x0018,
    }

    /// <summary>
    /// Registers of the second page: faults and the SBus slots. Only the microSPARC has them in the same window.
    /// </summary>
    public enum Sun4mIommuFaultRegister
    {
        /// <summary>
        /// What went wrong on the last failed SBus write; a read clears it.
        /// </summary>
        [Description("What went wrong on the last failed SBus write; a read clears it")]
        [ChipRegisterBits(typeof(Sun4mAsyncFaultStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        AsyncFaultStatus = 0x1000,

        /// <summary>
        /// Physical address of that failed write.
        /// </summary>
        [Description("Physical address of that failed write")]
        [ChipRegisterBits(typeof(Sun4mFaultAddressBits), Access = RegisterAccess.ReadWrite)]
        AsyncFaultAddress = 0x1004,

        /// <summary>
        /// SBus arbiter enable; it is only stored.
        /// </summary>
        [Description("SBus arbiter enable; it is only stored")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ArbiterEnable = 0x1008,

        /// <summary>
        /// How SBus slot 0 is served.
        /// </summary>
        [Description("How SBus slot 0 is served")]
        [ChipRegisterBits(typeof(Sun4mSlotConfigurationBits), Access = RegisterAccess.ReadWrite)]
        SlotConfiguration0 = 0x1010,

        /// <summary>
        /// How SBus slot 1 is served.
        /// </summary>
        [Description("How SBus slot 1 is served")]
        [ChipRegisterBits(typeof(Sun4mSlotConfigurationBits), Access = RegisterAccess.ReadWrite)]
        SlotConfiguration1 = 0x1014,

        /// <summary>
        /// How SBus slot 2 is served.
        /// </summary>
        [Description("How SBus slot 2 is served")]
        [ChipRegisterBits(typeof(Sun4mSlotConfigurationBits), Access = RegisterAccess.ReadWrite)]
        SlotConfiguration2 = 0x1018,

        /// <summary>
        /// How SBus slot 3 is served.
        /// </summary>
        [Description("How SBus slot 3 is served")]
        [ChipRegisterBits(typeof(Sun4mSlotConfigurationBits), Access = RegisterAccess.ReadWrite)]
        SlotConfiguration3 = 0x101C,

        /// <summary>
        /// The last memory request, or the one that gave a parity error.
        /// </summary>
        [Description("The last memory request, or the one that gave a parity error")]
        [ChipRegisterBits(typeof(Sun4mMemoryFaultStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        MemoryFaultStatus = 0x1020,

        /// <summary>
        /// Physical address of that memory request.
        /// </summary>
        [Description("Physical address of that memory request")]
        [ChipRegisterBits(typeof(Sun4mFaultAddressBits), Access = RegisterAccess.ReadHasSideEffects)]
        MemoryFaultAddress = 0x1024,
    }

    /// <summary>
    /// The module register, in its own page.
    /// </summary>
    public enum Sun4mIommuModuleRegister
    {
        /// <summary>
        /// Module number, and which SBus devices may ask for the bus.
        /// </summary>
        [Description("Module number, and which SBus devices may ask for the bus")]
        [ChipRegisterBits(typeof(Sun4mModuleIdBits), Access = RegisterAccess.ReadWrite)]
        ModuleId = 0x2000,
    }

    /// <summary>
    /// Bits of the I/O MMU control register.
    /// </summary>
    [Flags]
    public enum Sun4mIommuControlBits : uint
    {
        /// <summary>
        /// Device addresses are translated.
        /// </summary>
        [Description("Device addresses are translated")]
        Enable = 1u << 0,

        /// <summary>
        /// Size of the device address range: 16 MB doubled this many times.
        /// </summary>
        [Description("Size of the device address range: 16 MB doubled this many times")]
        Range = 0x0000001Cu,

        /// <summary>
        /// Version of the unit (read only).
        /// </summary>
        [Description("Version of the unit (read only)")]
        Version = 0x0F000000u,

        /// <summary>
        /// Implementation of the unit (read only).
        /// </summary>
        [Description("Implementation of the unit (read only)")]
        Implementation = 0xF0000000u,
    }

    /// <summary>
    /// Bits of the I/O MMU base address register.
    /// </summary>
    [Flags]
    public enum Sun4mIommuBaseBits : uint
    {
        /// <summary>
        /// Physical address bits 30 to 14 of the page table.
        /// </summary>
        [Description("Physical address bits 30 to 14 of the page table")]
        TableAddress = 0x07FFFC00u,
    }

    /// <summary>
    /// Bits of the page flush register.
    /// </summary>
    [Flags]
    public enum Sun4mIommuFlushPageBits : uint
    {
        /// <summary>
        /// Device address of the page.
        /// </summary>
        [Description("Device address of the page")]
        PageAddress = 0x7FFFF000u,
    }

    /// <summary>
    /// Bits of the asynchronous fault status register.
    /// </summary>
    [Flags]
    public enum Sun4mAsyncFaultStatusBits : uint
    {
        /// <summary>
        /// The fault address register belongs to this fault.
        /// </summary>
        [Description("The fault address register belongs to this fault")]
        FaultAddressValid = 1u << 17,

        /// <summary>
        /// More faults came after this one.
        /// </summary>
        [Description("More faults came after this one")]
        MultipleErrors = 1u << 19,

        /// <summary>
        /// Always 1000.
        /// </summary>
        [Description("Always 1000")]
        Forced = 0x00F00000u,

        /// <summary>
        /// The processor was in supervisor mode.
        /// </summary>
        [Description("The processor was in supervisor mode")]
        Supervisor = 1u << 24,

        /// <summary>
        /// Size code of the transfer.
        /// </summary>
        [Description("Size code of the transfer")]
        Size = 0x0E000000u,

        /// <summary>
        /// The device answered with an error.
        /// </summary>
        [Description("The device answered with an error")]
        BusError = 1u << 28,

        /// <summary>
        /// No device answered.
        /// </summary>
        [Description("No device answered")]
        Timeout = 1u << 29,

        /// <summary>
        /// The error was reported after the transfer.
        /// </summary>
        [Description("The error was reported after the transfer")]
        LateError = 1u << 30,

        /// <summary>
        /// One of the three errors above happened.
        /// </summary>
        [Description("One of the three errors above happened")]
        Error = 1u << 31,
    }

    /// <summary>
    /// Bits of the two fault address registers.
    /// </summary>
    [Flags]
    public enum Sun4mFaultAddressBits : uint
    {
        /// <summary>
        /// Physical address.
        /// </summary>
        [Description("Physical address")]
        Address = 0x7FFFFFFFu,
    }

    /// <summary>
    /// Bits of an SBus slot configuration register.
    /// </summary>
    [Flags]
    public enum Sun4mSlotConfigurationBits : uint
    {
        /// <summary>
        /// Device addresses go to memory without translation.
        /// </summary>
        [Description("Device addresses go to memory without translation")]
        Bypass = 1u << 0,

        /// <summary>
        /// The device can take bursts of 8 bytes.
        /// </summary>
        [Description("The device can take bursts of 8 bytes")]
        Burst8 = 1u << 1,

        /// <summary>
        /// The device can take bursts of 16 bytes.
        /// </summary>
        [Description("The device can take bursts of 16 bytes")]
        Burst16 = 1u << 2,

        /// <summary>
        /// Physical address bit 30 used with bypass.
        /// </summary>
        [Description("Physical address bit 30 used with bypass")]
        AddressBit30 = 1u << 16,
    }

    /// <summary>
    /// Bits of the memory fault status register.
    /// </summary>
    [Flags]
    public enum Sun4mMemoryFaultStatusBits : uint
    {
        /// <summary>
        /// Kind of request: 1, 2 and 4 = read of 8, 16 and 32 bytes; 9 to C = write of 1, 2, 4 and 8 bytes.
        /// </summary>
        [Description("Kind of request: 1, 2 and 4 = read of 8, 16 and 32 bytes; 9 to C = write of 1, 2, 4 and 8 bytes")]
        RequestType = 0x000000F0u,

        /// <summary>
        /// The page may be kept in the cache.
        /// </summary>
        [Description("The page may be kept in the cache")]
        Cacheable = 1u << 11,

        /// <summary>
        /// The processor was in boot mode.
        /// </summary>
        [Description("The processor was in boot mode")]
        BootMode = 1u << 12,

        /// <summary>
        /// Parity error in the even and the odd word.
        /// </summary>
        [Description("Parity error in the even and the odd word")]
        ParityError = 0x00006000u,

        /// <summary>
        /// More errors came after this one.
        /// </summary>
        [Description("More errors came after this one")]
        MultipleErrors = 1u << 19,

        /// <summary>
        /// The request came from the processor, not from a device.
        /// </summary>
        [Description("The request came from the processor, not from a device")]
        FromProcessor = 1u << 23,

        /// <summary>
        /// The processor was in supervisor mode.
        /// </summary>
        [Description("The processor was in supervisor mode")]
        Supervisor = 1u << 24,

        /// <summary>
        /// A parity error is recorded.
        /// </summary>
        [Description("A parity error is recorded")]
        Error = 1u << 31,
    }

    /// <summary>
    /// Bits of the module register.
    /// </summary>
    [Flags]
    public enum Sun4mModuleIdBits : uint
    {
        /// <summary>
        /// Module number, always 8.
        /// </summary>
        [Description("Module number, always 8")]
        ModuleNumber = 0x0000000Fu,

        /// <summary>
        /// SBus devices that may ask for the bus, one bit each.
        /// </summary>
        [Description("SBus devices that may ask for the bus, one bit each")]
        BusRequestEnable = 0x001F0000u,
    }
}
