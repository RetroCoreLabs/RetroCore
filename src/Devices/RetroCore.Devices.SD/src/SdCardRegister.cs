//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Devices.SD
{
    /// <summary>
    /// The register of the SD card that fits in 32 bits. The number is that of the command that reads it.
    /// </summary>
    /// <remarks>
    /// SD Physical Layer Simplified Specification, "OCR register". The CSD and CID registers have 16 bytes, more than a tool shows as
    /// one register; <see cref="SdCard.BuildCsd"/> and <see cref="SdCard.BuildCid"/> give them.
    /// </remarks>
    public enum SdCardRegister
    {
        /// <summary>
        /// Operating conditions (OCR), read with CMD58.
        /// </summary>
        [Description("Operating conditions (OCR), read with CMD58")]
        [ChipRegisterBits(typeof(SdOperatingConditionsBits), Access = RegisterAccess.ReadOnly)]
        OperatingConditions = 58,
    }

    /// <summary>
    /// Bits of the operating conditions register.
    /// </summary>
    /// <remarks>
    /// SD Physical Layer Simplified Specification, "OCR register".
    /// </remarks>
    [Flags]
    public enum SdOperatingConditionsBits : uint
    {
        /// <summary>
        /// Supply voltages that work, 2.7 V to 3.6 V, one bit for each 0.1 V.
        /// </summary>
        [Description("Supply voltages that work, 2.7 V to 3.6 V, one bit for each 0.1 V")]
        VoltageWindow = 0x00FF8000,

        /// <summary>
        /// High capacity card: commands take a block number. Counts when bit 31 is set.
        /// </summary>
        [Description("High capacity card: commands take a block number. Counts when bit 31 is set")]
        HighCapacity = 1u << 30,

        /// <summary>
        /// The card has finished its start.
        /// </summary>
        [Description("The card has finished its start")]
        PowerUpDone = 1u << 31,
    }
}
