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
        [System.ComponentModel.Description("Data — sector buffer; a live read advances the buffer pointer and a write fills it")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0,

        /// <summary>Error register (read) / write-precompensation cylinder (write).</summary>
        [System.ComponentModel.Description("Error (read) / Write-precompensation cylinder (write). Error modelling is not implemented — reads return 0")]
        Error = 1,

        /// <summary>Sector count for the current transfer.</summary>
        [System.ComponentModel.Description("Sector Count — number of sectors in the current transfer")]
        SectorCount = 2,

        /// <summary>Target sector number.</summary>
        [System.ComponentModel.Description("Sector Number — target sector for the next read/write")]
        SectorNumber = 3,

        /// <summary>Low 8 bits of the target cylinder/track.</summary>
        [System.ComponentModel.Description("Cylinder Low — low 8 bits of the target cylinder/track")]
        CylinderLow = 4,

        /// <summary>High cylinder/track bits.</summary>
        [System.ComponentModel.Description("Cylinder High — high cylinder/track bits")]
        CylinderHigh = 5,

        /// <summary>Sector-size / drive / head select register.</summary>
        [System.ComponentModel.Description("SDH — sector size (bits 5-6), drive select (bits 3-4), head select (bits 0-2), extended-ECC (bit 7)")]
        SizeDriveHead = 6,

        /// <summary>Status register (read) / command register (write).</summary>
        [System.ComponentModel.Description("Status (read) / Command (write). Commands: 0x10 Restore, 0x20 Read Sector, 0x30 Write Sector")]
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
        [System.ComponentModel.Description("DRQ — data request: a sector byte is ready to transfer")]
        DataRequest = 0x08,

        /// <summary>SEEK COMPLETE — the requested head seek finished.</summary>
        [System.ComponentModel.Description("SEEK COMPLETE — the requested head seek has finished")]
        SeekComplete = 0x10,

        /// <summary>DRDY — drive ready.</summary>
        [System.ComponentModel.Description("DRDY — drive ready")]
        DriveReady = 0x40,

        /// <summary>BSY — controller busy executing a command.</summary>
        [System.ComponentModel.Description("BSY — controller busy executing a command")]
        Busy = 0x80,
    }
}
