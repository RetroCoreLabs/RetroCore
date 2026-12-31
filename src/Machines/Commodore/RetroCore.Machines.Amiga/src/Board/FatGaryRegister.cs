//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Amiga.Board
{
    /// <summary>
    /// The registers of Fat Gary and Ramsey in the Amiga 4000, as offsets from $DE0000.
    /// </summary>
    /// <remarks>
    /// The pages on Fat Gary and Ramsey named in FatGaryRegisters.
    /// </remarks>
    public enum FatGaryRegister
    {
        /// <summary>
        /// TIMEOUT, bit 7.
        /// </summary>
        [Description("TIMEOUT, bit 7")]
        [ChipRegisterBits(typeof(FatGaryTimeoutBits), Access = RegisterAccess.ReadWrite)]
        Timeout = 0x00,

        /// <summary>
        /// TOENB*, bit 7: whether an access to an empty address ends in a bus error.
        /// </summary>
        [Description("TOENB*, bit 7: whether an access to an empty address ends in a bus error")]
        [ChipRegisterBits(typeof(FatGaryTimeoutEnableBits), Access = RegisterAccess.ReadWrite)]
        TimeoutEnable = 0x01,

        /// <summary>
        /// Set at power-on; a program clears it.
        /// </summary>
        [Description("Set at power-on; a program clears it")]
        [ChipRegisterBits(typeof(FatGaryColdStartBits), Access = RegisterAccess.ReadWrite)]
        ColdStart = 0x02,

        /// <summary>
        /// Ramsey: control bits of the memory, kept as written.
        /// </summary>
        [Description("Ramsey: control bits of the memory, kept as written")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        RamseyControl = 0x03,

        /// <summary>
        /// Ramsey: version of the chip.
        /// </summary>
        [Description("Ramsey: version of the chip")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        RamseyVersion = 0x43,
    }

    /// <summary>
    /// The bit of <see cref="FatGaryRegister.Timeout"/>. The other seven read 1.
    /// </summary>
    [Flags]
    public enum FatGaryTimeoutBits : byte
    {
        /// <summary>
        /// Kept as written; it does nothing here.
        /// </summary>
        [Description("Kept as written; it does nothing here")]
        TIMEOUT = 1 << 7,
    }

    /// <summary>
    /// The bit of <see cref="FatGaryRegister.TimeoutEnable"/>. The other seven read 1.
    /// </summary>
    [Flags]
    public enum FatGaryTimeoutEnableBits : byte
    {
        /// <summary>
        /// An access to an empty address ends in a bus error.
        /// </summary>
        [Description("An access to an empty address ends in a bus error")]
        TOENB = 1 << 7,
    }

    /// <summary>
    /// The bit of <see cref="FatGaryRegister.ColdStart"/>. The other seven read 1.
    /// </summary>
    [Flags]
    public enum FatGaryColdStartBits : byte
    {
        /// <summary>
        /// The power has been switched on.
        /// </summary>
        [Description("The power has been switched on")]
        COLDSTART = 1 << 7,
    }
}
