//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.WesternDigital.HardDrive.WD1010
{

    internal enum ExecutingCommand
    {
        Restore,
        Seek,
        ReadSector,
        WriteSector,
        ReadAddress,
        NoActiveCommand
    }

    /// <summary>
    /// WD1010 register file as seen by the CPU — eight task-file registers at consecutive offsets
    /// from the controller base port. Drives the Cli <c>chip.ports</c> / <c>chip.read</c> browser.
    /// </summary>
    public enum WD1010Register
    {
        /// <summary>Sector data buffer (offset 0).</summary>
        [System.ComponentModel.Description("Data: the sector buffer; a read or write moves on to the next byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0,

        /// <summary>Error register (read) / write-precompensation cylinder (write).</summary>
        [System.ComponentModel.Description("Error flags (read) / Write precompensation cylinder divided by 4 (write)")]
        [ChipRegisterBits(typeof(WD1010ErrorBits), Access = RegisterAccess.ReadWrite)]
        Error = 1,

        /// <summary>Sector count for the current transfer.</summary>
        [System.ComponentModel.Description("Sector count: sectors in a multiple sector transfer, 0 = 256")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SectorCount = 2,

        /// <summary>Target sector number.</summary>
        [System.ComponentModel.Description("Sector number: the sector to find")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SectorNumber = 3,

        /// <summary>Low 8 bits of the target cylinder/track.</summary>
        [System.ComponentModel.Description("Cylinder number, low 8 bits")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CylinderLow = 4,

        /// <summary>High cylinder/track bits.</summary>
        [System.ComponentModel.Description("Cylinder number, high bits; the chip uses bits 1-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CylinderHigh = 5,

        /// <summary>Sector-size / drive / head select register.</summary>
        [System.ComponentModel.Description("SDH: sector size, drive and head")]
        [ChipRegisterBits(typeof(WD1010SdhBits), Access = RegisterAccess.ReadWrite)]
        SizeDriveHead = 6,

        /// <summary>Status register (read) / command register (write).</summary>
        [System.ComponentModel.Description("Status (read) / Command (write)")]
        [ChipRegisterBits(typeof(WD1010StatusBits), Access = RegisterAccess.ReadWrite)]
        StatusCommand = 7,
    }

    /// <summary>
    /// Bit layout of the WD1010 Status register (the read side of the Status/Command port).
    /// </summary>
    [Flags]
    public enum WD1010StatusBits : byte
    {
        /// <summary>DRQ — a sector byte is ready to transfer.</summary>
        [System.ComponentModel.Description("DRQ: the sector buffer wants to be read or filled")]
        DataRequest = 0x08,

        /// <summary>SEEK COMPLETE — the requested head seek finished.</summary>
        [System.ComponentModel.Description("SC: the head movement is finished")]
        SeekComplete = 0x10,

        /// <summary>DRDY — drive ready.</summary>
        [System.ComponentModel.Description("RDY: the drive is ready")]
        DriveReady = 0x40,

        /// <summary>BSY — controller busy executing a command.</summary>
        [System.ComponentModel.Description("BSY: the chip is using the disk, and no other bit is valid")]
        Busy = 0x80,

        /// <summary>
        /// ERR.
        /// </summary>
        [System.ComponentModel.Description("ERR: the command failed; the error flags say why")]
        Error = 1 << 0,

        /// <summary>
        /// CIP.
        /// </summary>
        [System.ComponentModel.Description("CIP: a command is being carried out and no new one may be written")]
        CommandInProgress = 1 << 1,

        /// <summary>
        /// WF: the drive reports a write fault.
        /// </summary>
        [System.ComponentModel.Description("WF: the drive reports a write fault")]
        WriteFault = 0x20,
    }
}
