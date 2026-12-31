//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   SPARCstation 1 Programmer's Model, version 8.3, June 1989, section "Bus Error Registers" (pages 4 to 10)
//   960-1043-03 S4 Chip Set, S4-Cache chapter, error registers and system enable register
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Registers of the Sun-4c memory management unit.
    /// </summary>
    public enum Sun4cMmuRegister
    {
        /// <summary>
        /// Why the last access of the processor failed; a read clears it.
        /// </summary>
        [Description("Why the last access of the processor failed; a read clears it")]
        [ChipRegisterBits(typeof(Sun4cSyncErrorRegisterBits), Access = RegisterAccess.ReadHasSideEffects)]
        SyncError = 0x00,

        /// <summary>
        /// Virtual address of that access.
        /// </summary>
        [Description("Virtual address of that access")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        SyncErrorAddress = 0x04,

        /// <summary>
        /// Why a transfer beside the processor failed; a read clears it.
        /// </summary>
        [Description("Why a transfer beside the processor failed; a read clears it")]
        [ChipRegisterBits(typeof(Sun4cAsyncErrorRegisterBits), Access = RegisterAccess.ReadHasSideEffects)]
        AsyncError = 0x08,

        /// <summary>
        /// Virtual address of that transfer; a read lets the next error in.
        /// </summary>
        [Description("Virtual address of that transfer; a read lets the next error in")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        AsyncErrorAddress = 0x0C,

        /// <summary>
        /// First word of the failed write, only on the SPARCstation 2 and IPX; a read clears it.
        /// </summary>
        [Description("First word of the failed write, only on the SPARCstation 2 and IPX; a read clears it")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        AsyncData1 = 0x10,

        /// <summary>
        /// Second word of the failed write, only on the SPARCstation 2 and IPX; a read clears it.
        /// </summary>
        [Description("Second word of the failed write, only on the SPARCstation 2 and IPX; a read clears it")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        AsyncData2 = 0x14,

        /// <summary>
        /// Number of the address space in use.
        /// </summary>
        [Description("Number of the address space in use")]
        [ChipRegisterBits(typeof(Sun4cContextBits), Access = RegisterAccess.ReadWrite)]
        Context = 0x30,

        /// <summary>
        /// Boot mode, device access to memory, cache and reset.
        /// </summary>
        [Description("Boot mode, device access to memory, cache and reset")]
        [ChipRegisterBits(typeof(Sun4cSystemEnableBits), Access = RegisterAccess.ReadWrite)]
        SystemEnable = 0x40,
    }

    /// <summary>
    /// Bits of the synchronous error register.
    /// </summary>
    [Flags]
    public enum Sun4cSyncErrorRegisterBits : uint
    {
        /// <summary>
        /// The last restart came from an error stop of the processor.
        /// </summary>
        [Description("The last restart came from an error stop of the processor")]
        Watchdog = 1u << 0,

        /// <summary>
        /// An access of a wrong size was tried.
        /// </summary>
        [Description("An access of a wrong size was tried")]
        SizeError = 1u << 1,

        /// <summary>
        /// Memory parity error.
        /// </summary>
        [Description("Memory parity error")]
        MemoryError = 1u << 3,

        /// <summary>
        /// An SBus device answered with an error.
        /// </summary>
        [Description("An SBus device answered with an error")]
        SbusError = 1u << 4,

        /// <summary>
        /// Nothing answered at the address.
        /// </summary>
        [Description("Nothing answered at the address")]
        Timeout = 1u << 5,

        /// <summary>
        /// The page does not allow this access.
        /// </summary>
        [Description("The page does not allow this access")]
        ProtectionError = 1u << 6,

        /// <summary>
        /// The page table entry is not valid.
        /// </summary>
        [Description("The page table entry is not valid")]
        Invalid = 1u << 7,

        /// <summary>
        /// The access was a write.
        /// </summary>
        [Description("The access was a write")]
        Write = 1u << 15,
    }

    /// <summary>
    /// Bits of the asynchronous error register.
    /// </summary>
    [Flags]
    public enum Sun4cAsyncErrorRegisterBits : uint
    {
        /// <summary>
        /// Error during an access by a device.
        /// </summary>
        [Description("Error during an access by a device")]
        DvmaError = 1u << 4,

        /// <summary>
        /// Nothing answered at the address.
        /// </summary>
        [Description("Nothing answered at the address")]
        Timeout = 1u << 5,

        /// <summary>
        /// The page table entry was not valid.
        /// </summary>
        [Description("The page table entry was not valid")]
        WriteBackError = 1u << 7,

        /// <summary>
        /// Size of the failed write, only on the SPARCstation 2 and IPX.
        /// </summary>
        [Description("Size of the failed write, only on the SPARCstation 2 and IPX")]
        Size = 0x00000300u,
    }

    /// <summary>
    /// Bits of the context register.
    /// </summary>
    [Flags]
    public enum Sun4cContextBits : uint
    {
        /// <summary>
        /// Context number, 0 to 7 or 0 to 15.
        /// </summary>
        [Description("Context number, 0 to 7 or 0 to 15")]
        Number = 0x0000000Fu,
    }

    /// <summary>
    /// Bits of the system enable register.
    /// </summary>
    [Flags]
    public enum Sun4cSystemEnableBits : uint
    {
        /// <summary>
        /// Resets the machine.
        /// </summary>
        [Description("Resets the machine")]
        SoftwareReset = 1u << 2,

        /// <summary>
        /// Outer cache on.
        /// </summary>
        [Description("Outer cache on")]
        CacheEnable = 1u << 4,

        /// <summary>
        /// Devices may reach memory through the MMU.
        /// </summary>
        [Description("Devices may reach memory through the MMU")]
        SystemDvma = 1u << 5,

        /// <summary>
        /// 1 = normal, 0 = supervisor instructions come from the boot PROM.
        /// </summary>
        [Description("1 = normal, 0 = supervisor instructions come from the boot PROM")]
        NotBoot = 1u << 7,
    }
}
