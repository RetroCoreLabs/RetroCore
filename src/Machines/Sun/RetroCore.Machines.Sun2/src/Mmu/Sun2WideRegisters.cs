//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Sun-2 Architecture Manual, December 1983, sections 4.2 to 4.5
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Sun2.Mmu
{
    /// <summary>
    /// The bus error register.
    /// </summary>
    public enum Sun2BusErrWideRegister
    {
        /// <summary>
        /// Cause of the last bus error; here a read clears it.
        /// </summary>
        [Description("Cause of the last bus error; here a read clears it")]
        [ChipRegisterBits(typeof(Sun2BusErrWideBits), Access = RegisterAccess.ReadHasSideEffects)]
        BusError = 0,
    }

    /// <summary>
    /// Bits of the bus error register.
    /// </summary>
    [Flags]
    public enum Sun2BusErrWideBits : ushort
    {
        /// <summary>
        /// Memory parity error in the low byte.
        /// </summary>
        [Description("Memory parity error in the low byte")]
        ParityErrorLow = 1 << 0,

        /// <summary>
        /// Memory parity error in the high byte.
        /// </summary>
        [Description("Memory parity error in the high byte")]
        ParityErrorHigh = 1 << 1,

        /// <summary>
        /// Nothing answered at the address.
        /// </summary>
        [Description("Nothing answered at the address")]
        Timeout = 1 << 2,

        /// <summary>
        /// The page does not allow this access.
        /// </summary>
        [Description("The page does not allow this access")]
        ProtectionError = 1 << 3,

        /// <summary>
        /// 1 = the page was valid, 0 = it was not.
        /// </summary>
        [Description("1 = the page was valid, 0 = it was not")]
        PageValid = 1 << 7,
    }

    /// <summary>
    /// The system enable register.
    /// </summary>
    public enum Sun2SystemEnableWideRegister
    {
        /// <summary>
        /// Boot mode, interrupts, parity and device access to memory.
        /// </summary>
        [Description("Boot mode, interrupts, parity and device access to memory")]
        [ChipRegisterBits(typeof(Sun2SystemEnableWideBits), Access = RegisterAccess.ReadWrite)]
        SystemEnable = 0,
    }

    /// <summary>
    /// Bits of the system enable register.
    /// </summary>
    [Flags]
    public enum Sun2SystemEnableWideBits : ushort
    {
        /// <summary>
        /// Memory writes get right parity; 0 is for tests.
        /// </summary>
        [Description("Memory writes get right parity; 0 is for tests")]
        ParityGenerate = 1 << 0,

        /// <summary>
        /// Interrupt by the program, level 1.
        /// </summary>
        [Description("Interrupt by the program, level 1")]
        SoftInt1 = 1 << 1,

        /// <summary>
        /// Interrupt by the program, level 2.
        /// </summary>
        [Description("Interrupt by the program, level 2")]
        SoftInt2 = 1 << 2,

        /// <summary>
        /// Interrupt by the program, level 3.
        /// </summary>
        [Description("Interrupt by the program, level 3")]
        SoftInt3 = 1 << 3,

        /// <summary>
        /// A parity error stops the access.
        /// </summary>
        [Description("A parity error stops the access")]
        ParityErrorEnable = 1 << 4,

        /// <summary>
        /// Devices may reach memory through the MMU.
        /// </summary>
        [Description("Devices may reach memory through the MMU")]
        DvmaEnable = 1 << 5,

        /// <summary>
        /// Interrupts reach the processor.
        /// </summary>
        [Description("Interrupts reach the processor")]
        EnableInterrupts = 1 << 6,

        /// <summary>
        /// 1 = normal, 0 = instructions come from the boot PROM.
        /// </summary>
        [Description("1 = normal, 0 = instructions come from the boot PROM")]
        NotBoot = 1 << 7,
    }

    /// <summary>
    /// The diagnostic lights.
    /// </summary>
    public enum Sun2DiagWideRegister
    {
        /// <summary>
        /// Eight lights on the board; the real register can only be written.
        /// </summary>
        [Description("Eight lights on the board; the real register can only be written")]
        [ChipRegisterBits(typeof(Sun2DiagLightBits), Access = RegisterAccess.ReadWrite)]
        Lights = 0,
    }

    /// <summary>
    /// Bits of the diagnostic register.
    /// </summary>
    [Flags]
    public enum Sun2DiagLightBits : ushort
    {
        /// <summary>
        /// One light each: 0 = lit.
        /// </summary>
        [Description("One light each: 0 = lit")]
        Lights = 0x00FF,
    }
}
