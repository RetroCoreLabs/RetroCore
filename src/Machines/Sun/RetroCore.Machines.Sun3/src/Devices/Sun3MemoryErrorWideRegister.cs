//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Sun-3 Architecture Manual, Revision 2.0 Preliminary, May 1985, section 5.5
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Sun3.Devices
{
    /// <summary>
    /// The memory error registers.
    /// </summary>
    public enum Sun3MemoryErrorWideRegister
    {
        /// <summary>
        /// Parity check on and off, and which byte was wrong.
        /// </summary>
        [Description("Parity check on and off, and which byte was wrong")]
        [ChipRegisterBits(typeof(Sun3MemoryErrorBits), Access = RegisterAccess.ReadWrite)]
        Csr = 0,

        /// <summary>
        /// Where the error was; a write to it clears the error.
        /// </summary>
        [Description("Where the error was; a write to it clears the error")]
        [ChipRegisterBits(typeof(Sun3MemoryErrorAddressBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(4)]
        FaultAddress = 4,
    }

    /// <summary>
    /// Fields of the memory error address register.
    /// </summary>
    [Flags]
    public enum Sun3MemoryErrorAddressBits : uint
    {
        /// <summary>
        /// Virtual address of the access.
        /// </summary>
        [Description("Virtual address of the access")]
        VirtualAddress = 0x0FFFFFFFu,

        /// <summary>
        /// Number of the address space.
        /// </summary>
        [Description("Number of the address space")]
        Context = 0x70000000u,

        /// <summary>
        /// 1 = a device made the access, 0 = the processor.
        /// </summary>
        [Description("1 = a device made the access, 0 = the processor")]
        DvmaCycle = 1u << 31,
    }
}
