//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   microSPARC-II User's Manual, Sun Microsystems, Rev 1.1, July 1994, section 5.7, Tables 19 to 38 and Figures 5.10 to 5.31
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Registers of the control space at 0x10000000.
    /// </summary>
    public enum MicroSparc2ControlRegister
    {
        /// <summary>
        /// I/O MMU on and off, and the size of the address range devices may use.
        /// </summary>
        [Description("I/O MMU on and off, and the size of the address range devices may use")]
        [ChipRegisterBits(typeof(MicroSparc2IoControlBits), Access = RegisterAccess.ReadWrite)]
        IoControl = 0x0000,

        /// <summary>
        /// Where in memory the page table for devices begins.
        /// </summary>
        [Description("Where in memory the page table for devices begins")]
        [ChipRegisterBits(typeof(MicroSparc2IoBaseBits), Access = RegisterAccess.ReadWrite)]
        IoBaseAddress = 0x0004,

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
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        FlushPage = 0x0018,

        /// <summary>
        /// What went wrong on the last failed SBus write; a read clears it.
        /// </summary>
        [Description("What went wrong on the last failed SBus write; a read clears it")]
        [ChipRegisterBits(typeof(MicroSparc2AsyncFaultStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        AsyncFaultStatus = 0x1000,

        /// <summary>
        /// Physical address of that failed write.
        /// </summary>
        [Description("Physical address of that failed write")]
        [ChipRegisterBits(typeof(MicroSparc2PhysicalAddressBits), Access = RegisterAccess.ReadOnly)]
        AsyncFaultAddress = 0x1004,

        /// <summary>
        /// How SBus slot 0 is served.
        /// </summary>
        [Description("How SBus slot 0 is served")]
        [ChipRegisterBits(typeof(MicroSparc2SlotConfigurationBits), Access = RegisterAccess.ReadWrite)]
        SlotConfiguration0 = 0x1010,

        /// <summary>
        /// How SBus slot 1 is served.
        /// </summary>
        [Description("How SBus slot 1 is served")]
        [ChipRegisterBits(typeof(MicroSparc2SlotConfigurationBits), Access = RegisterAccess.ReadWrite)]
        SlotConfiguration1 = 0x1014,

        /// <summary>
        /// How SBus slot 2 is served.
        /// </summary>
        [Description("How SBus slot 2 is served")]
        [ChipRegisterBits(typeof(MicroSparc2SlotConfigurationBits), Access = RegisterAccess.ReadWrite)]
        SlotConfiguration2 = 0x1018,

        /// <summary>
        /// How SBus slot 3 is served.
        /// </summary>
        [Description("How SBus slot 3 is served")]
        [ChipRegisterBits(typeof(MicroSparc2SlotConfigurationBits), Access = RegisterAccess.ReadWrite)]
        SlotConfiguration3 = 0x101C,

        /// <summary>
        /// How the two devices without a slot are served; only the 8-byte burst bit is used.
        /// </summary>
        [Description("How the two devices without a slot are served; only the 8-byte burst bit is used")]
        [ChipRegisterBits(typeof(MicroSparc2SlotConfigurationBits), Access = RegisterAccess.ReadWrite)]
        SlotConfiguration4 = 0x1020,

        /// <summary>
        /// The last memory request.
        /// </summary>
        [Description("The last memory request")]
        [ChipRegisterBits(typeof(MicroSparc2MemoryFaultStatusBits), Access = RegisterAccess.ReadOnly)]
        MemoryFaultStatus = 0x1050,

        /// <summary>
        /// Physical address of the last memory request.
        /// </summary>
        [Description("Physical address of the last memory request")]
        [ChipRegisterBits(typeof(MicroSparc2PhysicalAddressBits), Access = RegisterAccess.ReadOnly)]
        MemoryFaultAddress = 0x1054,

        /// <summary>
        /// Module number, and which SBus devices may ask for the bus.
        /// </summary>
        [Description("Module number, and which SBus devices may ask for the bus")]
        [ChipRegisterBits(typeof(MicroSparc2ModuleIdBits), Access = RegisterAccess.ReadWrite)]
        ModuleId = 0x2000,

        /// <summary>
        /// What starts counter A; not built, always 0.
        /// </summary>
        [Description("What starts counter A; not built, always 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TriggerA = 0x3000,

        /// <summary>
        /// What starts counter B; not built, always 0.
        /// </summary>
        [Description("What starts counter B; not built, always 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TriggerB = 0x3004,

        /// <summary>
        /// Assertion control; not built, always 0.
        /// </summary>
        [Description("Assertion control; not built, always 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AssertionControl = 0x3008,

        /// <summary>
        /// Breakpoint control; not built, always 0.
        /// </summary>
        [Description("Breakpoint control; not built, always 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        BreakpointControl = 0x300C,

        /// <summary>
        /// Performance counter A; it is only stored.
        /// </summary>
        [Description("Performance counter A; it is only stored")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CounterA = 0x3010,

        /// <summary>
        /// Performance counter B; it is only stored.
        /// </summary>
        [Description("Performance counter B; it is only stored")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CounterB = 0x3014,

        /// <summary>
        /// Mask number of the chip, and which address bits a breakpoint compares.
        /// </summary>
        [Description("Mask number of the chip, and which address bits a breakpoint compares")]
        [ChipRegisterBits(typeof(MicroSparc2VirtualAddressMaskBits), Access = RegisterAccess.ReadOnly)]
        VirtualAddressMask = 0x3018,

        /// <summary>
        /// Address a breakpoint compares with; it is only stored.
        /// </summary>
        [Description("Address a breakpoint compares with; it is only stored")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VirtualAddressCompare = 0x301C,

        /// <summary>
        /// Sets the local graphics queue level, 0 or 1.
        /// </summary>
        [Description("Sets the local graphics queue level, 0 or 1")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        GraphicsQueueLevelWrite = 0x4000,

        /// <summary>
        /// Local graphics queue level.
        /// </summary>
        [Description("Local graphics queue level")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        GraphicsQueueLevel = 0x6000,

        /// <summary>
        /// Graphics operations waiting; there is no local graphics bus, so always 0.
        /// </summary>
        [Description("Graphics operations waiting; there is no local graphics bus, so always 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        GraphicsQueueStatus = 0x7000,
    }

    /// <summary>
    /// Bits of the I/O MMU control register.
    /// </summary>
    [Flags]
    public enum MicroSparc2IoControlBits : uint
    {
        /// <summary>
        /// Device addresses are translated.
        /// </summary>
        [Description("Device addresses are translated")]
        Enable = 1u << 0,

        /// <summary>
        /// Size of the device address range.
        /// </summary>
        [Description("Size of the device address range")]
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
    public enum MicroSparc2IoBaseBits : uint
    {
        /// <summary>
        /// Physical address bits 30 to 14 of the page table.
        /// </summary>
        [Description("Physical address bits 30 to 14 of the page table")]
        TableAddress = 0x07FFFC00u,
    }

    /// <summary>
    /// Bits of the asynchronous fault status register.
    /// </summary>
    [Flags]
    public enum MicroSparc2AsyncFaultStatusBits : uint
    {
        /// <summary>
        /// The fault address register belongs to this fault.
        /// </summary>
        [Description("The fault address register belongs to this fault")]
        FaultAddressValid = 1u << 17,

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
        /// Size code of the transfer: 0 = 4 bytes, 1 = 1 byte, 2 = 2 bytes.
        /// </summary>
        [Description("Size code of the transfer: 0 = 4 bytes, 1 = 1 byte, 2 = 2 bytes")]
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
        /// An error happened.
        /// </summary>
        [Description("An error happened")]
        Error = 1u << 31,
    }

    /// <summary>
    /// Bits of the two fault address registers.
    /// </summary>
    [Flags]
    public enum MicroSparc2PhysicalAddressBits : uint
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
    public enum MicroSparc2SlotConfigurationBits : uint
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
        /// Physical address bit 30 used with bypass.
        /// </summary>
        [Description("Physical address bit 30 used with bypass")]
        AddressBit30 = 1u << 16,
    }

    /// <summary>
    /// Bits of the memory fault status register.
    /// </summary>
    [Flags]
    public enum MicroSparc2MemoryFaultStatusBits : uint
    {
        /// <summary>
        /// Kind of memory request.
        /// </summary>
        [Description("Kind of memory request")]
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
        /// The request came from the processor, not from a device.
        /// </summary>
        [Description("The request came from the processor, not from a device")]
        FromProcessor = 1u << 23,

        /// <summary>
        /// The processor was in supervisor mode.
        /// </summary>
        [Description("The processor was in supervisor mode")]
        Supervisor = 1u << 24,
    }

    /// <summary>
    /// Bits of the module register.
    /// </summary>
    [Flags]
    public enum MicroSparc2ModuleIdBits : uint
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
        BusRequestEnable = 0x003F0000u,
    }

    /// <summary>
    /// Bits of the virtual address mask register.
    /// </summary>
    [Flags]
    public enum MicroSparc2VirtualAddressMaskBits : uint
    {
        /// <summary>
        /// Address bits the breakpoint compares; not built, always 0.
        /// </summary>
        [Description("Address bits the breakpoint compares; not built, always 0")]
        CompareEnable = 0x00FFFFFFu,

        /// <summary>
        /// Mask number of the chip.
        /// </summary>
        [Description("Mask number of the chip")]
        MaskNumber = 0xFF000000u,
    }

    /// <summary>
    /// Registers of the memory management unit, by their number in address space 4 (address bits 12 to 8).
    /// </summary>
    public enum MicroSparc2MmuRegister
    {
        /// <summary>
        /// MMU, caches, parity and refresh.
        /// </summary>
        [Description("MMU, caches, parity and refresh")]
        [ChipRegisterBits(typeof(MicroSparc2ProcessorControlBits), Access = RegisterAccess.ReadWrite)]
        ProcessorControl = 0x00,

        /// <summary>
        /// Where in memory the context table begins.
        /// </summary>
        [Description("Where in memory the context table begins")]
        [ChipRegisterBits(typeof(MicroSparc2ContextTableBits), Access = RegisterAccess.ReadWrite)]
        ContextTablePointer = 0x01,

        /// <summary>
        /// Number of the address space in use.
        /// </summary>
        [Description("Number of the address space in use")]
        [ChipRegisterBits(typeof(MicroSparc2ContextBits), Access = RegisterAccess.ReadWrite)]
        Context = 0x02,

        /// <summary>
        /// Why the last access failed; a read clears it.
        /// </summary>
        [Description("Why the last access failed; a read clears it")]
        [ChipRegisterBits(typeof(MicroSparc2SyncFaultStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        SyncFaultStatus = 0x03,

        /// <summary>
        /// Virtual address of the last failed access; a read clears it.
        /// </summary>
        [Description("Virtual address of the last failed access; a read clears it")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        SyncFaultAddress = 0x04,

        /// <summary>
        /// Which translation entry is replaced next.
        /// </summary>
        [Description("Which translation entry is replaced next")]
        [ChipRegisterBits(typeof(MicroSparc2TlbReplacementBits), Access = RegisterAccess.ReadWrite)]
        TlbReplacement = 0x10,
    }

    /// <summary>
    /// Bits of the processor control register.
    /// </summary>
    [Flags]
    public enum MicroSparc2ProcessorControlBits : uint
    {
        /// <summary>
        /// Addresses are translated.
        /// </summary>
        [Description("Addresses are translated")]
        MmuEnable = 1u << 0,

        /// <summary>
        /// Failed supervisor accesses are recorded, not reported.
        /// </summary>
        [Description("Failed supervisor accesses are recorded, not reported")]
        NoFault = 1u << 1,

        /// <summary>
        /// A store that misses the data cache loads the line.
        /// </summary>
        [Description("A store that misses the data cache loads the line")]
        StoreAllocate = 1u << 7,

        /// <summary>
        /// Data cache on.
        /// </summary>
        [Description("Data cache on")]
        DataCacheEnable = 1u << 8,

        /// <summary>
        /// Instruction cache on.
        /// </summary>
        [Description("Instruction cache on")]
        InstructionCacheEnable = 1u << 9,

        /// <summary>
        /// How often memory is refreshed.
        /// </summary>
        [Description("How often memory is refreshed")]
        RefreshControl = 0x00003C00u,

        /// <summary>
        /// Instructions come from the boot PROM.
        /// </summary>
        [Description("Instructions come from the boot PROM")]
        BootMode = 1u << 14,

        /// <summary>
        /// Caches also work with the MMU off.
        /// </summary>
        [Description("Caches also work with the MMU off")]
        AlternateCacheable = 1u << 15,

        /// <summary>
        /// Page mode for local graphics memory.
        /// </summary>
        [Description("Page mode for local graphics memory")]
        GraphicsPageMode = 1u << 16,

        /// <summary>
        /// Parity kind: 1 = odd, 0 = even.
        /// </summary>
        [Description("Parity kind: 1 = odd, 0 = even")]
        ParityControl = 1u << 17,

        /// <summary>
        /// Memory parity is checked.
        /// </summary>
        [Description("Memory parity is checked")]
        ParityEnable = 1u << 18,

        /// <summary>
        /// Page mode for main memory, one bit for each page register.
        /// </summary>
        [Description("Page mode for main memory, one bit for each page register")]
        PageMode = 0x00180000u,

        /// <summary>
        /// Branches are folded into the instruction before them.
        /// </summary>
        [Description("Branches are folded into the instruction before them")]
        BranchFolding = 1u << 21,

        /// <summary>
        /// Watch point trap; not built.
        /// </summary>
        [Description("Watch point trap; not built")]
        WatchPoint = 1u << 22,

        /// <summary>
        /// A missing translation traps to software; not built.
        /// </summary>
        [Description("A missing translation traps to software; not built")]
        SoftwareTableWalk = 1u << 23,

        /// <summary>
        /// Version (read only).
        /// </summary>
        [Description("Version (read only)")]
        Version = 0x0F000000u,

        /// <summary>
        /// Implementation (read only).
        /// </summary>
        [Description("Implementation (read only)")]
        Implementation = 0xF0000000u,
    }

    /// <summary>
    /// Bits of the context table pointer register.
    /// </summary>
    [Flags]
    public enum MicroSparc2ContextTableBits : uint
    {
        /// <summary>
        /// Physical address bits of the context table.
        /// </summary>
        [Description("Physical address bits of the context table")]
        TableAddress = 0x00FFFFC0u,
    }

    /// <summary>
    /// Bits of the context register.
    /// </summary>
    [Flags]
    public enum MicroSparc2ContextBits : uint
    {
        /// <summary>
        /// Context number.
        /// </summary>
        [Description("Context number")]
        Number = 0x000000FFu,
    }

    /// <summary>
    /// Bits of the synchronous fault status register.
    /// </summary>
    [Flags]
    public enum MicroSparc2SyncFaultStatusBits : uint
    {
        /// <summary>
        /// An earlier fault of the same kind was lost.
        /// </summary>
        [Description("An earlier fault of the same kind was lost")]
        Overwritten = 1u << 0,

        /// <summary>
        /// The fault address register holds the address.
        /// </summary>
        [Description("The fault address register holds the address")]
        FaultAddressValid = 1u << 1,

        /// <summary>
        /// 1 = invalid address, 2 = protection, 3 = privilege, 4 = translation, 5 = bus, 6 = internal.
        /// </summary>
        [Description("1 = invalid address, 2 = protection, 3 = privilege, 4 = translation, 5 = bus, 6 = internal")]
        FaultType = 0x0000001Cu,

        /// <summary>
        /// Bit 2 = store, bit 1 = instruction space, bit 0 = supervisor.
        /// </summary>
        [Description("Bit 2 = store, bit 1 = instruction space, bit 0 = supervisor")]
        AccessType = 0x000000E0u,

        /// <summary>
        /// Page table level of the entry.
        /// </summary>
        [Description("Page table level of the entry")]
        Level = 0x00000300u,

        /// <summary>
        /// The device answered with an error.
        /// </summary>
        [Description("The device answered with an error")]
        BusError = 1u << 10,

        /// <summary>
        /// No device answered.
        /// </summary>
        [Description("No device answered")]
        Timeout = 1u << 11,

        /// <summary>
        /// Parity error in the even and the odd word.
        /// </summary>
        [Description("Parity error in the even and the odd word")]
        ParityError = 0x00006000u,

        /// <summary>
        /// Wrong address space, size, address or operation.
        /// </summary>
        [Description("Wrong address space, size, address or operation")]
        ControlSpaceError = 1u << 16,
    }

    /// <summary>
    /// Bits of the TLB replacement control register.
    /// </summary>
    [Flags]
    public enum MicroSparc2TlbReplacementBits : uint
    {
        /// <summary>
        /// Entry that is replaced next.
        /// </summary>
        [Description("Entry that is replaced next")]
        NextEntry = 0x0000003Fu,

        /// <summary>
        /// The entry number does not count.
        /// </summary>
        [Description("The entry number does not count")]
        CounterStopped = 1u << 6,

        /// <summary>
        /// Entries above this one are locked.
        /// </summary>
        [Description("Entries above this one are locked")]
        WrapPoint = 0x00001F80u,

        /// <summary>
        /// Device translations stay in entries 48 to 63.
        /// </summary>
        [Description("Device translations stay in entries 48 to 63")]
        IoEntriesLocked = 1u << 13,

        /// <summary>
        /// Keep entries 0 to 2 for table pointers of level 0, 1 and 2.
        /// </summary>
        [Description("Keep entries 0 to 2 for table pointers of level 0, 1 and 2")]
        PointerEntriesLocked = 0x0001C000u,

        /// <summary>
        /// Level 2 table pointers are found by virtual address.
        /// </summary>
        [Description("Level 2 table pointers are found by virtual address")]
        VirtualPointerTag = 1u << 20,

        /// <summary>
        /// Memory speed pins (read only).
        /// </summary>
        [Description("Memory speed pins (read only)")]
        MemorySpeed = 0x00600000u,

        /// <summary>
        /// SBus speed pins (read only).
        /// </summary>
        [Description("SBus speed pins (read only)")]
        SbusSpeed = 0x01800000u,
    }
}
