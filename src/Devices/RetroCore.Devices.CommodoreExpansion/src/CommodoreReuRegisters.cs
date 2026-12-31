//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Richard Hable, Programming the Commodore RAM Expansion Units, Commodore Hacking issue 8, section 2, as cited in CommodoreReu.cs; not read again for this list
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Devices.CommodoreExpansion
{
    /// <summary>
    /// The registers of the RAM Expansion Unit, by their offset from DF00h.
    /// </summary>
    public enum CommodoreReuRegister
    {
        /// <summary>
        /// Status.
        /// </summary>
        [Description("Status; the read clears bits 7-5 and the interrupt")]
        [ChipRegisterBits(typeof(CommodoreReuStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        Status = 0x00,

        /// <summary>
        /// Command.
        /// </summary>
        [Description("Command")]
        [ChipRegisterBits(typeof(CommodoreReuCommandBits), Access = RegisterAccess.ReadWrite)]
        Command = 0x01,

        /// <summary>
        /// Address in the computer's memory.
        /// </summary>
        [Description("Address in the computer's memory (DF02h low, DF03h high)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        ComputerAddress = 0x02,

        /// <summary>
        /// Address in the unit's memory, inside the bank.
        /// </summary>
        [Description("Address in the unit's memory, inside the bank (DF04h low, DF05h high)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        UnitAddress = 0x04,

        /// <summary>
        /// Bank of 64 KB in the unit's memory.
        /// </summary>
        [Description("Bank of 64 KB in the unit's memory")]
        [ChipRegisterBits(typeof(CommodoreReuBankBits), Access = RegisterAccess.ReadWrite)]
        Bank = 0x06,

        /// <summary>
        /// Bytes to move, 0 = 64 KB.
        /// </summary>
        [Description("Bytes to move, 0 = 64 KB (DF07h low, DF08h high)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Length = 0x07,

        /// <summary>
        /// Interrupt mask.
        /// </summary>
        [Description("Interrupt mask")]
        [ChipRegisterBits(typeof(CommodoreReuInterruptMaskBits), Access = RegisterAccess.ReadWrite)]
        InterruptMask = 0x09,

        /// <summary>
        /// Address control.
        /// </summary>
        [Description("Address control: which address stays put")]
        [ChipRegisterBits(typeof(CommodoreReuAddressControlBits), Access = RegisterAccess.ReadWrite)]
        AddressControl = 0x0A,
    }

    /// <summary>
    /// The status register.
    /// </summary>
    [Flags]
    public enum CommodoreReuStatusBits : byte
    {
        /// <summary>
        /// Size of the RAM chips.
        /// </summary>
        [Description("Size of the RAM chips: 1 = 1764 and 1750, 0 = 1700")]
        Size = 1 << 4,

        /// <summary>
        /// A compare found a difference.
        /// </summary>
        [Description("A compare found a difference")]
        VerifyFault = 1 << 5,

        /// <summary>
        /// The transfer reached its end.
        /// </summary>
        [Description("The transfer reached its end")]
        EndOfBlock = 1 << 6,

        /// <summary>
        /// An interrupt is waiting.
        /// </summary>
        [Description("An interrupt is waiting")]
        InterruptPending = 1 << 7,
    }

    /// <summary>
    /// The command register.
    /// </summary>
    [Flags]
    public enum CommodoreReuCommandBits : byte
    {
        /// <summary>
        /// Kind.
        /// </summary>
        [Description("Kind: 0 = computer to unit, 1 = unit to computer, 2 = swap, 3 = compare")]
        Type = 3 << 0,

        /// <summary>
        /// 1 = start at once, 0 = wait for a write to FF00h.
        /// </summary>
        [Description("1 = start at once, 0 = wait for a write to FF00h")]
        StartAtOnce = 1 << 4,

        /// <summary>
        /// 1 = the addresses and length go back to what was written when the transfer is over.
        /// </summary>
        [Description("1 = the addresses and length go back to what was written when the transfer is over")]
        Autoload = 1 << 5,

        /// <summary>
        /// 1 = do the transfer.
        /// </summary>
        [Description("1 = do the transfer")]
        Execute = 1 << 7,
    }

    /// <summary>
    /// The bank register.
    /// </summary>
    [Flags]
    public enum CommodoreReuBankBits : byte
    {
        /// <summary>
        /// The bank.
        /// </summary>
        [Description("The bank; bits 7-3 are not there and read 1")]
        Bank = 7 << 0,
    }

    /// <summary>
    /// The interrupt mask; bits 4-0 read 1.
    /// </summary>
    [Flags]
    public enum CommodoreReuInterruptMaskBits : byte
    {
        /// <summary>
        /// Interrupt when a compare finds a difference.
        /// </summary>
        [Description("Interrupt when a compare finds a difference")]
        VerifyFault = 1 << 5,

        /// <summary>
        /// Interrupt at the end of a transfer.
        /// </summary>
        [Description("Interrupt at the end of a transfer")]
        EndOfBlock = 1 << 6,

        /// <summary>
        /// Interrupts on.
        /// </summary>
        [Description("Interrupts on")]
        InterruptEnable = 1 << 7,
    }

    /// <summary>
    /// The address control register; bits 5-0 read 1.
    /// </summary>
    [Flags]
    public enum CommodoreReuAddressControlBits : byte
    {
        /// <summary>
        /// The unit's address stays put.
        /// </summary>
        [Description("The unit's address stays put")]
        FixUnitAddress = 1 << 6,

        /// <summary>
        /// The computer's address stays put.
        /// </summary>
        [Description("The computer's address stays put")]
        FixComputerAddress = 1 << 7,
    }
}
