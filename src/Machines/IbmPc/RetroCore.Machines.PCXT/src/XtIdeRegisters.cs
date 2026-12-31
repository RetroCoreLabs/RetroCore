//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ANSI NCITS 317-1998 (ATA/ATAPI-4), task file registers, as cited in RetroCore.Buses.ATA; no document of the 8-bit card itself was found, its high byte latch at offset 8 is from XtIdeAdapter.cs
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Buses.ATA;

namespace RetroCore.Machines.PCXT
{
    /// <summary>
    /// The ports of the 8-bit IDE card, by their offset from the base port.
    /// </summary>
    public enum XtIdeRegister
    {
        /// <summary>
        /// Data, low byte.
        /// </summary>
        [Description("Data, low byte; the read takes the next word from the drive and parks its high byte, a write parks the low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        DataLow = 0,

        /// <summary>
        /// Error.
        /// </summary>
        [Description("Error (read) / Features (write)")]
        [ChipRegisterBits(typeof(AtaError), Access = RegisterAccess.ReadWrite)]
        ErrorFeatures = 1,

        /// <summary>
        /// Sector count for the next command, 0 = 256.
        /// </summary>
        [Description("Sector count for the next command, 0 = 256")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SectorCount = 2,

        /// <summary>
        /// Sector number, or LBA bits 7-0.
        /// </summary>
        [Description("Sector number, or LBA bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SectorNumber = 3,

        /// <summary>
        /// Cylinder low, or LBA bits 15-8.
        /// </summary>
        [Description("Cylinder low, or LBA bits 15-8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CylinderLow = 4,

        /// <summary>
        /// Cylinder high, or LBA bits 23-16.
        /// </summary>
        [Description("Cylinder high, or LBA bits 23-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CylinderHigh = 5,

        /// <summary>
        /// Device and head, or LBA bits 27-24.
        /// </summary>
        [Description("Device and head, or LBA bits 27-24")]
        [ChipRegisterBits(typeof(AtaDeviceHeadBits), Access = RegisterAccess.ReadWrite)]
        DeviceHead = 6,

        /// <summary>
        /// Status.
        /// </summary>
        [Description("Status (read, clears the interrupt) / Command (write)")]
        [ChipRegisterBits(typeof(AtaStatus), Access = RegisterAccess.ReadHasSideEffects)]
        StatusCommand = 7,

        /// <summary>
        /// Data, high byte.
        /// </summary>
        [Description("Data, high byte: the parked half of the last read; a write sends the whole word to the drive")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DataHigh = 8,
    }
}
