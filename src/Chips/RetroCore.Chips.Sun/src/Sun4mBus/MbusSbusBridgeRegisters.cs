//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   950-1373-01 Sun-4M System Architecture, Rev 50, July 1991, sections 5.1.2, 5.2, 5.4.3, 5.8, 5.9 and 7.2.4 to 7.2.6
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// Registers of the bridge between the processor bus and the SBus.
    /// </summary>
    public enum MbusSbusBridgeRegister
    {
        /// <summary>
        /// I/O MMU on and off, and the size of the address range devices may use.
        /// </summary>
        [Description("I/O MMU on and off, and the size of the address range devices may use")]
        [ChipRegisterBits(typeof(MbusSbusIommuControlBits), Access = RegisterAccess.ReadWrite)]
        IommuControl = 0x0000,

        /// <summary>
        /// Where in memory the page table for devices begins.
        /// </summary>
        [Description("Where in memory the page table for devices begins")]
        [ChipRegisterBits(typeof(MbusSbusIommuBaseBits), Access = RegisterAccess.ReadWrite)]
        IommuBaseAddress = 0x0004,

        /// <summary>
        /// A write throws away all remembered device translations.
        /// </summary>
        [Description("A write throws away all remembered device translations")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        FlushAll = 0x0014,

        /// <summary>
        /// A write throws away the translation of the device page with this address.
        /// </summary>
        [Description("A write throws away the translation of the device page with this address")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        FlushPage = 0x0018,

        /// <summary>
        /// Remembered translation 0: device page.
        /// </summary>
        [Description("Remembered translation 0: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag0 = 0x0100,

        /// <summary>
        /// Remembered translation 1: device page.
        /// </summary>
        [Description("Remembered translation 1: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag1 = 0x0104,

        /// <summary>
        /// Remembered translation 2: device page.
        /// </summary>
        [Description("Remembered translation 2: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag2 = 0x0108,

        /// <summary>
        /// Remembered translation 3: device page.
        /// </summary>
        [Description("Remembered translation 3: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag3 = 0x010C,

        /// <summary>
        /// Remembered translation 4: device page.
        /// </summary>
        [Description("Remembered translation 4: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag4 = 0x0110,

        /// <summary>
        /// Remembered translation 5: device page.
        /// </summary>
        [Description("Remembered translation 5: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag5 = 0x0114,

        /// <summary>
        /// Remembered translation 6: device page.
        /// </summary>
        [Description("Remembered translation 6: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag6 = 0x0118,

        /// <summary>
        /// Remembered translation 7: device page.
        /// </summary>
        [Description("Remembered translation 7: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag7 = 0x011C,

        /// <summary>
        /// Remembered translation 8: device page.
        /// </summary>
        [Description("Remembered translation 8: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag8 = 0x0120,

        /// <summary>
        /// Remembered translation 9: device page.
        /// </summary>
        [Description("Remembered translation 9: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag9 = 0x0124,

        /// <summary>
        /// Remembered translation 10: device page.
        /// </summary>
        [Description("Remembered translation 10: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag10 = 0x0128,

        /// <summary>
        /// Remembered translation 11: device page.
        /// </summary>
        [Description("Remembered translation 11: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag11 = 0x012C,

        /// <summary>
        /// Remembered translation 12: device page.
        /// </summary>
        [Description("Remembered translation 12: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag12 = 0x0130,

        /// <summary>
        /// Remembered translation 13: device page.
        /// </summary>
        [Description("Remembered translation 13: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag13 = 0x0134,

        /// <summary>
        /// Remembered translation 14: device page.
        /// </summary>
        [Description("Remembered translation 14: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag14 = 0x0138,

        /// <summary>
        /// Remembered translation 15: device page.
        /// </summary>
        [Description("Remembered translation 15: device page")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.ReadWrite)]
        TlbTag15 = 0x013C,

        /// <summary>
        /// Test: device address to look up in all 16 translations.
        /// </summary>
        [Description("Test: device address to look up in all 16 translations")]
        [ChipRegisterBits(typeof(MbusSbusTlbTagBits), Access = RegisterAccess.WriteOnly)]
        TlbCompareAddress = 0x0140,

        /// <summary>
        /// Test: which of the 16 translations match that address.
        /// </summary>
        [Description("Test: which of the 16 translations match that address")]
        [ChipRegisterBits(typeof(MbusSbusTlbCompareBits), Access = RegisterAccess.ReadOnly)]
        TlbCompareResult = 0x0150,

        /// <summary>
        /// Remembered translation 0: memory page and rights.
        /// </summary>
        [Description("Remembered translation 0: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData0 = 0x0200,

        /// <summary>
        /// Remembered translation 1: memory page and rights.
        /// </summary>
        [Description("Remembered translation 1: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData1 = 0x0204,

        /// <summary>
        /// Remembered translation 2: memory page and rights.
        /// </summary>
        [Description("Remembered translation 2: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData2 = 0x0208,

        /// <summary>
        /// Remembered translation 3: memory page and rights.
        /// </summary>
        [Description("Remembered translation 3: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData3 = 0x020C,

        /// <summary>
        /// Remembered translation 4: memory page and rights.
        /// </summary>
        [Description("Remembered translation 4: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData4 = 0x0210,

        /// <summary>
        /// Remembered translation 5: memory page and rights.
        /// </summary>
        [Description("Remembered translation 5: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData5 = 0x0214,

        /// <summary>
        /// Remembered translation 6: memory page and rights.
        /// </summary>
        [Description("Remembered translation 6: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData6 = 0x0218,

        /// <summary>
        /// Remembered translation 7: memory page and rights.
        /// </summary>
        [Description("Remembered translation 7: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData7 = 0x021C,

        /// <summary>
        /// Remembered translation 8: memory page and rights.
        /// </summary>
        [Description("Remembered translation 8: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData8 = 0x0220,

        /// <summary>
        /// Remembered translation 9: memory page and rights.
        /// </summary>
        [Description("Remembered translation 9: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData9 = 0x0224,

        /// <summary>
        /// Remembered translation 10: memory page and rights.
        /// </summary>
        [Description("Remembered translation 10: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData10 = 0x0228,

        /// <summary>
        /// Remembered translation 11: memory page and rights.
        /// </summary>
        [Description("Remembered translation 11: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData11 = 0x022C,

        /// <summary>
        /// Remembered translation 12: memory page and rights.
        /// </summary>
        [Description("Remembered translation 12: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData12 = 0x0230,

        /// <summary>
        /// Remembered translation 13: memory page and rights.
        /// </summary>
        [Description("Remembered translation 13: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData13 = 0x0234,

        /// <summary>
        /// Remembered translation 14: memory page and rights.
        /// </summary>
        [Description("Remembered translation 14: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData14 = 0x0238,

        /// <summary>
        /// Remembered translation 15: memory page and rights.
        /// </summary>
        [Description("Remembered translation 15: memory page and rights")]
        [ChipRegisterBits(typeof(MbusSbusTlbDataBits), Access = RegisterAccess.ReadWrite)]
        TlbData15 = 0x023C,

        /// <summary>
        /// What went wrong on the last failed write to the SBus; any write clears it.
        /// </summary>
        [Description("What went wrong on the last failed write to the SBus; any write clears it")]
        [ChipRegisterBits(typeof(MbusSbusFaultStatusBits), Access = RegisterAccess.ReadWrite)]
        AsyncFaultStatus = 0x1000,

        /// <summary>
        /// Physical address bits 31 to 0 of that failed write.
        /// </summary>
        [Description("Physical address bits 31 to 0 of that failed write")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AsyncFaultAddress = 0x1004,

        /// <summary>
        /// Which processors and devices may ask for the bus.
        /// </summary>
        [Description("Which processors and devices may ask for the bus")]
        [ChipRegisterBits(typeof(MbusSbusArbiterBits), Access = RegisterAccess.ReadWrite)]
        ArbiterEnable = 0x1008,

        /// <summary>
        /// How SBus slot 0 is served.
        /// </summary>
        [Description("How SBus slot 0 is served")]
        [ChipRegisterBits(typeof(MbusSbusSlotConfigurationBits), Access = RegisterAccess.ReadWrite)]
        SlotConfiguration0 = 0x1010,

        /// <summary>
        /// How SBus slot 1 is served.
        /// </summary>
        [Description("How SBus slot 1 is served")]
        [ChipRegisterBits(typeof(MbusSbusSlotConfigurationBits), Access = RegisterAccess.ReadWrite)]
        SlotConfiguration1 = 0x1014,

        /// <summary>
        /// How SBus slot 2 is served.
        /// </summary>
        [Description("How SBus slot 2 is served")]
        [ChipRegisterBits(typeof(MbusSbusSlotConfigurationBits), Access = RegisterAccess.ReadWrite)]
        SlotConfiguration2 = 0x1018,

        /// <summary>
        /// How SBus slot 3 is served.
        /// </summary>
        [Description("How SBus slot 3 is served")]
        [ChipRegisterBits(typeof(MbusSbusSlotConfigurationBits), Access = RegisterAccess.ReadWrite)]
        SlotConfiguration3 = 0x101C,

        /// <summary>
        /// Number of the processor that reads it.
        /// </summary>
        [Description("Number of the processor that reads it")]
        [ChipRegisterBits(typeof(MbusSbusModuleIdBits), Access = RegisterAccess.ReadOnly)]
        ModuleId = 0x2000,
    }

    /// <summary>
    /// Bits of the I/O MMU control register.
    /// </summary>
    [Flags]
    public enum MbusSbusIommuControlBits : uint
    {
        /// <summary>
        /// Device addresses are translated.
        /// </summary>
        [Description("Device addresses are translated")]
        Enable = 1u << 0,

        /// <summary>
        /// Test programs can reach the 16 translations.
        /// </summary>
        [Description("Test programs can reach the 16 translations")]
        DiagnosticEnable = 1u << 1,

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
    public enum MbusSbusIommuBaseBits : uint
    {
        /// <summary>
        /// Physical address bits 35 to 14 of the page table.
        /// </summary>
        [Description("Physical address bits 35 to 14 of the page table")]
        TableAddress = 0xFFFFFC00u,
    }

    /// <summary>
    /// Bits of a translation tag.
    /// </summary>
    [Flags]
    public enum MbusSbusTlbTagBits : uint
    {
        /// <summary>
        /// Device address bits 30 to 12.
        /// </summary>
        [Description("Device address bits 30 to 12")]
        DevicePage = 0x7FFFF000u,
    }

    /// <summary>
    /// Bits of the compare result register.
    /// </summary>
    [Flags]
    public enum MbusSbusTlbCompareBits : uint
    {
        /// <summary>
        /// One bit for each translation; the lowest bit is translation 0.
        /// </summary>
        [Description("One bit for each translation; the lowest bit is translation 0")]
        Matches = 0x0000FFFFu,
    }

    /// <summary>
    /// Bits of a translation.
    /// </summary>
    [Flags]
    public enum MbusSbusTlbDataBits : uint
    {
        /// <summary>
        /// The translation is in use.
        /// </summary>
        [Description("The translation is in use")]
        Valid = 1u << 1,

        /// <summary>
        /// The device may write to the page.
        /// </summary>
        [Description("The device may write to the page")]
        Writable = 1u << 2,

        /// <summary>
        /// Transfers are kept in step with the processor caches.
        /// </summary>
        [Description("Transfers are kept in step with the processor caches")]
        Cacheable = 1u << 7,

        /// <summary>
        /// Physical address bits 35 to 12.
        /// </summary>
        [Description("Physical address bits 35 to 12")]
        MemoryPage = 0xFFFFFF00u,
    }

    /// <summary>
    /// Bits of the asynchronous fault status register.
    /// </summary>
    [Flags]
    public enum MbusSbusFaultStatusBits : uint
    {
        /// <summary>
        /// Physical address bits 35 to 32 of the fault.
        /// </summary>
        [Description("Physical address bits 35 to 32 of the fault")]
        AddressHigh = 0x0000000Fu,

        /// <summary>
        /// The size below is a 64-bit transfer size.
        /// </summary>
        [Description("The size below is a 64-bit transfer size")]
        WideMode = 1u << 8,

        /// <summary>
        /// Size code of the transfer on the SBus.
        /// </summary>
        [Description("Size code of the transfer on the SBus")]
        SbusSize = 0x00000E00u,

        /// <summary>
        /// Address bits 4 to 0 on the SBus.
        /// </summary>
        [Description("Address bits 4 to 0 on the SBus")]
        SbusAddress = 0x0001F000u,

        /// <summary>
        /// The fault address register belongs to this fault.
        /// </summary>
        [Description("The fault address register belongs to this fault")]
        FaultAddressValid = 1u << 17,

        /// <summary>
        /// The failed access was a read.
        /// </summary>
        [Description("The failed access was a read")]
        Read = 1u << 18,

        /// <summary>
        /// More faults came after this one.
        /// </summary>
        [Description("More faults came after this one")]
        MultipleErrors = 1u << 19,

        /// <summary>
        /// Bus number of the processor that made the access.
        /// </summary>
        [Description("Bus number of the processor that made the access")]
        ModuleNumber = 0x00F00000u,

        /// <summary>
        /// The processor was in supervisor mode.
        /// </summary>
        [Description("The processor was in supervisor mode")]
        Supervisor = 1u << 24,

        /// <summary>
        /// Size code of the transfer as asked for.
        /// </summary>
        [Description("Size code of the transfer as asked for")]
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
    /// Bits of the arbiter enable register.
    /// </summary>
    [Flags]
    public enum MbusSbusArbiterBits : uint
    {
        /// <summary>
        /// Bus masters 8 to 11 may ask for the processor bus; the lowest bit is master 8.
        /// </summary>
        [Description("Bus masters 8 to 11 may ask for the processor bus; the lowest bit is master 8")]
        Processors = 0x0000000Fu,

        /// <summary>
        /// SBus slots 0 to 3 may ask for the bus; the lowest bit is slot 0.
        /// </summary>
        [Description("SBus slots 0 to 3 may ask for the bus; the lowest bit is slot 0")]
        Slots = 0x000F0000u,

        /// <summary>
        /// The built-in SBus devices may ask for the bus.
        /// </summary>
        [Description("The built-in SBus devices may ask for the bus")]
        OnBoardDevices = 1u << 20,

        /// <summary>
        /// Device writes to memory do not wait for the memory.
        /// </summary>
        [Description("Device writes to memory do not wait for the memory")]
        BufferedWrites = 1u << 31,
    }

    /// <summary>
    /// Bits of an SBus slot configuration register.
    /// </summary>
    [Flags]
    public enum MbusSbusSlotConfigurationBits : uint
    {
        /// <summary>
        /// Device addresses may go to memory without translation.
        /// </summary>
        [Description("Device addresses may go to memory without translation")]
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
        /// The device can take bursts of 32 bytes.
        /// </summary>
        [Description("The device can take bursts of 32 bytes")]
        Burst32 = 1u << 3,

        /// <summary>
        /// Transfers without translation are kept in step with the caches.
        /// </summary>
        [Description("Transfers without translation are kept in step with the caches")]
        Cacheable = 1u << 15,

        /// <summary>
        /// Physical address bits 31 and 30 used with bypass.
        /// </summary>
        [Description("Physical address bits 31 and 30 used with bypass")]
        SegmentAddress = 0x00030000u,
    }

    /// <summary>
    /// Bits of the module register.
    /// </summary>
    [Flags]
    public enum MbusSbusModuleIdBits : uint
    {
        /// <summary>
        /// Bus number of the processor, 8 to 11.
        /// </summary>
        [Description("Bus number of the processor, 8 to 11")]
        ModuleNumber = 0x0000000Fu,
    }
}
