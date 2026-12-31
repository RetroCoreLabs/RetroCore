//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Apple II SCSI Card: Product Description, Tech Info Library article 2075: RAM of 8 banks of 1 KB, pseudo-DMA
//   gglabs.us, nodes 2071 and 2326: address list of the card, taken from a card of revision C
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// Registers of the Apple II SCSI Card itself.
    /// </summary>
    public enum AppleIIScsiCardRegister
    {
        /// <summary>
        /// Pseudo-DMA.
        /// </summary>
        [Description("Pseudo-DMA: takes or gives the byte of a transfer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        PseudoDma = 8,

        /// <summary>
        /// SCSI number of the card, one bit for each number.
        /// </summary>
        [Description("SCSI number of the card, one bit for each number")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ScsiNumber = 9,

        /// <summary>
        /// Bank select for $C800-$CFFF.
        /// </summary>
        [Description("Bank select for $C800-$CFFF")]
        [ChipRegisterBits(typeof(AppleIIScsiBankBits), Access = RegisterAccess.WriteOnly)]
        BankSelect = 10,

        /// <summary>
        /// A write resets the 5380.
        /// </summary>
        [Description("A write resets the 5380")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ResetChip = 11,

        /// <summary>
        /// A write before a pseudo-DMA transfer.
        /// </summary>
        [Description("A write before a pseudo-DMA transfer; does nothing here")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        PseudoDmaEnable = 13,

        /// <summary>
        /// Data request of the 5380.
        /// </summary>
        [Description("Data request of the 5380")]
        [ChipRegisterBits(typeof(AppleIIScsiDataRequestBits), Access = RegisterAccess.ReadOnly)]
        DataRequest = 14,
    }

    /// <summary>
    /// Bank select.
    /// </summary>
    [Flags]
    public enum AppleIIScsiBankBits : byte
    {
        /// <summary>
        /// ROM bank at $CC00-$CFFF, bits 0-3.
        /// </summary>
        [Description("ROM bank at $CC00-$CFFF, bits 0-3")]
        RomBank = 15 << 0,

        /// <summary>
        /// RAM bank at $C800-$CBFF, bits 4-6.
        /// </summary>
        [Description("RAM bank at $C800-$CBFF, bits 4-6")]
        RamBank = 7 << 4,
    }

    /// <summary>
    /// Data request register.
    /// </summary>
    [Flags]
    public enum AppleIIScsiDataRequestBits : byte
    {
        /// <summary>
        /// DRQ line of the 5380, bit 7.
        /// </summary>
        [Description("DRQ line of the 5380, bit 7")]
        DataRequest = 1 << 7,
    }
}
