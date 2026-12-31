//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   801-3137-10 SPARCclassic Engine OEM Technical Manual, Part Two, microSPARC Reference Guide (TMS390S10), section 4.0.5 (pages 38 to 46)
//   800-4510-02 SuperSPARC (Viking) User Documentation, sections 4.11.11 and 4.14.4 (pages 95 to 105 and 124 to 129)
//   The SPARC Architecture Manual, Version 8, appendix H, "Reference MMU Architecture", as cited in Srmmu.cs
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Registers of the microSPARC MMU, by their number in address space 4 (address bits 12 to 8).
    /// </summary>
    public enum MicroSparcMmuRegister
    {
        /// <summary>
        /// MMU, caches, parity and refresh.
        /// </summary>
        [Description("MMU, caches, parity and refresh")]
        [ChipRegisterBits(typeof(MicroSparcProcessorControlBits), Access = RegisterAccess.ReadWrite)]
        ProcessorControl = 0x00,

        /// <summary>
        /// Where in memory the context table begins.
        /// </summary>
        [Description("Where in memory the context table begins")]
        [ChipRegisterBits(typeof(MicroSparcContextTableBits), Access = RegisterAccess.ReadWrite)]
        ContextTablePointer = 0x01,

        /// <summary>
        /// Number of the address space in use.
        /// </summary>
        [Description("Number of the address space in use")]
        [ChipRegisterBits(typeof(MicroSparcContextBits), Access = RegisterAccess.ReadWrite)]
        Context = 0x02,

        /// <summary>
        /// Why the last access failed; a read clears it.
        /// </summary>
        [Description("Why the last access failed; a read clears it")]
        [ChipRegisterBits(typeof(SparcFaultStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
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
        [ChipRegisterBits(typeof(MicroSparcTlbReplacementBits), Access = RegisterAccess.ReadWrite)]
        TlbReplacement = 0x10,
    }

    /// <summary>
    /// Bits of the processor control register.
    /// </summary>
    [Flags]
    public enum MicroSparcProcessorControlBits : uint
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
        RefreshControl = 0x00000C00u,

        /// <summary>
        /// Memory parity is checked.
        /// </summary>
        [Description("Memory parity is checked")]
        ParityEnable = 1u << 12,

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
        /// The one-entry translation store for instructions is off.
        /// </summary>
        [Description("The one-entry translation store for instructions is off")]
        InstructionRegisterDisable = 1u << 16,

        /// <summary>
        /// Parity kind: 1 = odd, 0 = even.
        /// </summary>
        [Description("Parity kind: 1 = odd, 0 = even")]
        ParityControl = 1u << 17,

        /// <summary>
        /// Inner memory data are shown on the memory data pins.
        /// </summary>
        [Description("Inner memory data are shown on the memory data pins")]
        MemoryDataView = 1u << 20,

        /// <summary>
        /// Data addresses are shown on the SBus pins.
        /// </summary>
        [Description("Data addresses are shown on the SBus pins")]
        DataView = 1u << 21,

        /// <summary>
        /// Addresses are shown on the SBus pins.
        /// </summary>
        [Description("Addresses are shown on the SBus pins")]
        AddressView = 1u << 22,

        /// <summary>
        /// A missing translation traps to software.
        /// </summary>
        [Description("A missing translation traps to software")]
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
    public enum MicroSparcContextTableBits : uint
    {
        /// <summary>
        /// Physical address bits 26 to 8 of the context table.
        /// </summary>
        [Description("Physical address bits 26 to 8 of the context table")]
        TableAddress = 0x007FFFF0u,
    }

    /// <summary>
    /// Bits of the context register.
    /// </summary>
    [Flags]
    public enum MicroSparcContextBits : uint
    {
        /// <summary>
        /// Context number.
        /// </summary>
        [Description("Context number")]
        Number = 0x0000003Fu,
    }

    /// <summary>
    /// Bits of the synchronous fault status register.
    /// </summary>
    [Flags]
    public enum SparcFaultStatusBits : uint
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
    public enum MicroSparcTlbReplacementBits : uint
    {
        /// <summary>
        /// Entry that is replaced next.
        /// </summary>
        [Description("Entry that is replaced next")]
        NextEntry = 0x0000001Fu,

        /// <summary>
        /// The entry number does not count.
        /// </summary>
        [Description("The entry number does not count")]
        CounterStopped = 1u << 5,
    }

    /// <summary>
    /// Registers of the SuperSPARC MMU: 0x00 to 0x1F in address space 4 (address bits 12 to 8), 0x20 and up as given.
    /// </summary>
    public enum SuperSparcMmuRegister
    {
        /// <summary>
        /// MMU, caches and store buffer on and off.
        /// </summary>
        [Description("MMU, caches and store buffer on and off")]
        [ChipRegisterBits(typeof(SuperSparcControlBits), Access = RegisterAccess.ReadWrite)]
        Control = 0x00,

        /// <summary>
        /// Where in memory the context table begins.
        /// </summary>
        [Description("Where in memory the context table begins")]
        [ChipRegisterBits(typeof(SuperSparcContextTableBits), Access = RegisterAccess.ReadWrite)]
        ContextTablePointer = 0x01,

        /// <summary>
        /// Number of the address space in use.
        /// </summary>
        [Description("Number of the address space in use")]
        [ChipRegisterBits(typeof(SuperSparcContextBits), Access = RegisterAccess.ReadWrite)]
        Context = 0x02,

        /// <summary>
        /// Why the last access failed; a read clears it.
        /// </summary>
        [Description("Why the last access failed; a read clears it")]
        [ChipRegisterBits(typeof(SuperSparcFaultStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        FaultStatus = 0x03,

        /// <summary>
        /// Virtual address of the last failed access.
        /// </summary>
        [Description("Virtual address of the last failed access")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        FaultAddress = 0x04,

        /// <summary>
        /// Fault status for emulation; always 0 here.
        /// </summary>
        [Description("Fault status for emulation; always 0 here")]
        [ChipRegisterBits(typeof(SuperSparcFaultStatusBits), Access = RegisterAccess.ReadOnly)]
        ShadowFaultStatus = 0x15,

        /// <summary>
        /// Breakpoint address, bits 35 to 32 (address space 0x38, address 0x000).
        /// </summary>
        [Description("Breakpoint address, bits 35 to 32 (address space 0x38, address 0x000)")]
        [ChipRegisterBits(typeof(SuperSparcAddressHighBits), Access = RegisterAccess.ReadWrite)]
        BreakpointValueHigh = 0x20,

        /// <summary>
        /// Breakpoint address, bits 31 to 0 (address 0x004).
        /// </summary>
        [Description("Breakpoint address, bits 31 to 0 (address 0x004)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        BreakpointValueLow = 0x21,

        /// <summary>
        /// Address bits 35 to 32 the breakpoint ignores (address 0x100).
        /// </summary>
        [Description("Address bits 35 to 32 the breakpoint ignores (address 0x100)")]
        [ChipRegisterBits(typeof(SuperSparcAddressHighBits), Access = RegisterAccess.ReadWrite)]
        BreakpointMaskHigh = 0x22,

        /// <summary>
        /// Address bits 31 to 0 the breakpoint ignores (address 0x104).
        /// </summary>
        [Description("Address bits 31 to 0 the breakpoint ignores (address 0x104)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        BreakpointMaskLow = 0x23,

        /// <summary>
        /// What the breakpoint matches; switching one on is not built (address 0x204).
        /// </summary>
        [Description("What the breakpoint matches; switching one on is not built (address 0x204)")]
        [ChipRegisterBits(typeof(SuperSparcBreakpointControlBits), Access = RegisterAccess.ReadWrite)]
        BreakpointControl = 0x25,

        /// <summary>
        /// Which breakpoint matched; a read clears it (address 0x304).
        /// </summary>
        [Description("Which breakpoint matched; a read clears it (address 0x304)")]
        [ChipRegisterBits(typeof(SuperSparcBreakpointStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        BreakpointStatus = 0x27,

        /// <summary>
        /// What happens at a breakpoint (address space 0x4C).
        /// </summary>
        [Description("What happens at a breakpoint (address space 0x4C)")]
        [ChipRegisterBits(typeof(SuperSparcActionBits), Access = RegisterAccess.ReadWrite)]
        Action = 0x28,
    }

    /// <summary>
    /// Bits of the module control register.
    /// </summary>
    [Flags]
    public enum SuperSparcControlBits : uint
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
        /// Stores may pass each other.
        /// </summary>
        [Description("Stores may pass each other")]
        PartialStoreOrder = 1u << 7,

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
        /// Store buffer on.
        /// </summary>
        [Description("Store buffer on")]
        StoreBufferEnable = 1u << 10,

        /// <summary>
        /// 1 = the chip is directly on the MBus, 0 = it has a cache controller (read only).
        /// </summary>
        [Description("1 = the chip is directly on the MBus, 0 = it has a cache controller (read only)")]
        MbusMode = 1u << 11,

        /// <summary>
        /// Parity is checked.
        /// </summary>
        [Description("Parity is checked")]
        ParityEnable = 1u << 12,

        /// <summary>
        /// Instructions come from the boot PROM; 1 after a reset.
        /// </summary>
        [Description("Instructions come from the boot PROM; 1 after a reset")]
        BootMode = 1u << 13,

        /// <summary>
        /// The caches follow writes of others on the bus.
        /// </summary>
        [Description("The caches follow writes of others on the bus")]
        SnoopEnable = 1u << 14,

        /// <summary>
        /// Caches also work with the MMU off.
        /// </summary>
        [Description("Caches also work with the MMU off")]
        AlternateCacheable = 1u << 15,

        /// <summary>
        /// Page tables may be kept in the outer cache.
        /// </summary>
        [Description("Page tables may be kept in the outer cache")]
        TableWalkCacheable = 1u << 16,

        /// <summary>
        /// Data are fetched ahead.
        /// </summary>
        [Description("Data are fetched ahead")]
        DataPrefetch = 1u << 18,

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
    public enum SuperSparcContextTableBits : uint
    {
        /// <summary>
        /// Physical address bits 35 to 12 of the context table.
        /// </summary>
        [Description("Physical address bits 35 to 12 of the context table")]
        TableAddress = 0xFFFFFF00u,
    }

    /// <summary>
    /// Bits of the context register.
    /// </summary>
    [Flags]
    public enum SuperSparcContextBits : uint
    {
        /// <summary>
        /// Context number.
        /// </summary>
        [Description("Context number")]
        Number = 0x0000FFFFu,
    }

    /// <summary>
    /// Bits of the fault status register.
    /// </summary>
    [Flags]
    public enum SuperSparcFaultStatusBits : uint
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
        /// The device answered with a bus error.
        /// </summary>
        [Description("The device answered with a bus error")]
        BusError = 1u << 10,

        /// <summary>
        /// No device answered.
        /// </summary>
        [Description("No device answered")]
        Timeout = 1u << 11,

        /// <summary>
        /// The data had an error that could not be corrected.
        /// </summary>
        [Description("The data had an error that could not be corrected")]
        Uncorrectable = 1u << 12,

        /// <summary>
        /// Undefined error.
        /// </summary>
        [Description("Undefined error")]
        Undefined = 1u << 13,

        /// <summary>
        /// Parity error.
        /// </summary>
        [Description("Parity error")]
        Parity = 1u << 14,

        /// <summary>
        /// A buffered store failed.
        /// </summary>
        [Description("A buffered store failed")]
        StoreBufferError = 1u << 15,

        /// <summary>
        /// Wrong address space, size, address or operation.
        /// </summary>
        [Description("Wrong address space, size, address or operation")]
        ControlSpaceError = 1u << 16,

        /// <summary>
        /// The processor stopped in its error state before the last reset.
        /// </summary>
        [Description("The processor stopped in its error state before the last reset")]
        ErrorMode = 1u << 17,
    }

    /// <summary>
    /// Bits of the high half of a 36-bit address.
    /// </summary>
    [Flags]
    public enum SuperSparcAddressHighBits : uint
    {
        /// <summary>
        /// Address bits 35 to 32.
        /// </summary>
        [Description("Address bits 35 to 32")]
        Address35To32 = 0x0000000Fu,
    }

    /// <summary>
    /// Bits of the breakpoint control register.
    /// </summary>
    [Flags]
    public enum SuperSparcBreakpointControlBits : uint
    {
        /// <summary>
        /// Stop at a data write.
        /// </summary>
        [Description("Stop at a data write")]
        DataWriteEnable = 1u << 0,

        /// <summary>
        /// Stop at a data read.
        /// </summary>
        [Description("Stop at a data read")]
        DataReadEnable = 1u << 1,

        /// <summary>
        /// A data match gives a fault, not an interrupt.
        /// </summary>
        [Description("A data match gives a fault, not an interrupt")]
        DataFault = 1u << 2,

        /// <summary>
        /// Stop at an instruction.
        /// </summary>
        [Description("Stop at an instruction")]
        CodeEnable = 1u << 3,

        /// <summary>
        /// A code match gives a fault, not an interrupt.
        /// </summary>
        [Description("A code match gives a fault, not an interrupt")]
        CodeFault = 1u << 4,

        /// <summary>
        /// 1 = compare the physical address, 0 = the virtual one.
        /// </summary>
        [Description("1 = compare the physical address, 0 = the virtual one")]
        PhysicalAddress = 1u << 5,

        /// <summary>
        /// 1 = the address is one of code, 0 = one of data.
        /// </summary>
        [Description("1 = the address is one of code, 0 = one of data")]
        CodeSpace = 1u << 6,
    }

    /// <summary>
    /// Bits of the breakpoint status register.
    /// </summary>
    [Flags]
    public enum SuperSparcBreakpointStatusBits : uint
    {
        /// <summary>
        /// A data breakpoint gave a fault.
        /// </summary>
        [Description("A data breakpoint gave a fault")]
        DataFault = 1u << 0,

        /// <summary>
        /// A data breakpoint gave an interrupt.
        /// </summary>
        [Description("A data breakpoint gave an interrupt")]
        DataInterrupt = 1u << 1,

        /// <summary>
        /// A code breakpoint gave a fault.
        /// </summary>
        [Description("A code breakpoint gave a fault")]
        CodeFault = 1u << 2,

        /// <summary>
        /// A code breakpoint gave an interrupt.
        /// </summary>
        [Description("A code breakpoint gave an interrupt")]
        CodeInterrupt = 1u << 3,
    }

    /// <summary>
    /// Bits of the breakpoint action register.
    /// </summary>
    [Flags]
    public enum SuperSparcActionBits : uint
    {
        /// <summary>
        /// Interrupt when the cycle count reaches 0.
        /// </summary>
        [Description("Interrupt when the cycle count reaches 0")]
        InterruptOnZeroCycles = 1u << 0,

        /// <summary>
        /// Interrupt at a data breakpoint.
        /// </summary>
        [Description("Interrupt at a data breakpoint")]
        InterruptOnData = 1u << 1,

        /// <summary>
        /// Interrupt when the instruction count reaches 0.
        /// </summary>
        [Description("Interrupt when the instruction count reaches 0")]
        InterruptOnZeroInstructions = 1u << 2,

        /// <summary>
        /// Interrupt at a code breakpoint.
        /// </summary>
        [Description("Interrupt at a code breakpoint")]
        InterruptOnCode = 1u << 3,

        /// <summary>
        /// Drive the ESB pin when the cycle count reaches 0.
        /// </summary>
        [Description("Drive the ESB pin when the cycle count reaches 0")]
        PinOnZeroCycles = 1u << 4,

        /// <summary>
        /// Drive the ESB pin at a data breakpoint.
        /// </summary>
        [Description("Drive the ESB pin at a data breakpoint")]
        PinOnData = 1u << 5,

        /// <summary>
        /// Drive the ESB pin when the instruction count reaches 0.
        /// </summary>
        [Description("Drive the ESB pin when the instruction count reaches 0")]
        PinOnZeroInstructions = 1u << 6,

        /// <summary>
        /// Drive the ESB pin at a code breakpoint.
        /// </summary>
        [Description("Drive the ESB pin at a code breakpoint")]
        PinOnCode = 1u << 7,

        /// <summary>
        /// Level of these interrupts.
        /// </summary>
        [Description("Level of these interrupts")]
        InterruptLevel = 0x00000F00u,

        /// <summary>
        /// More than one instruction may start in a clock.
        /// </summary>
        [Description("More than one instruction may start in a clock")]
        MultipleInstructions = 1u << 12,
    }

    /// <summary>
    /// Registers of the SPARC reference MMU, by their number in address space 4 (address bits 11 to 8).
    /// </summary>
    public enum SrmmuRegister
    {
        /// <summary>
        /// MMU on and off.
        /// </summary>
        [Description("MMU on and off")]
        [ChipRegisterBits(typeof(SrmmuControlBits), Access = RegisterAccess.ReadWrite)]
        Control = 0x0,

        /// <summary>
        /// Where in memory the context table begins.
        /// </summary>
        [Description("Where in memory the context table begins")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ContextTablePointer = 0x1,

        /// <summary>
        /// Number of the address space in use.
        /// </summary>
        [Description("Number of the address space in use")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Context = 0x2,

        /// <summary>
        /// Why the last access failed; a read clears it.
        /// </summary>
        [Description("Why the last access failed; a read clears it")]
        [ChipRegisterBits(typeof(SrmmuFaultStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        FaultStatus = 0x3,

        /// <summary>
        /// Virtual address of the last failed access.
        /// </summary>
        [Description("Virtual address of the last failed access")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        FaultAddress = 0x4,
    }

    /// <summary>
    /// Bits of the control register that this MMU uses.
    /// </summary>
    [Flags]
    public enum SrmmuControlBits : uint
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
    }

    /// <summary>
    /// Bits of the fault status register.
    /// </summary>
    [Flags]
    public enum SrmmuFaultStatusBits : uint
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
        /// A buffered store failed.
        /// </summary>
        [Description("A buffered store failed")]
        StoreBufferError = 1u << 15,
    }
}
