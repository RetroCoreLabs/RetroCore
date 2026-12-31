//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Atari.DMA
{
    /// <summary>
    /// What the DMA chip holds but does not give back on a read.
    /// </summary>
    public enum AtariSTDmaWrittenRegister
    {
        /// <summary>
        /// Mode, from $FF8606. Write only; shows the value last written.
        /// </summary>
        [Description("Mode, from $FF8606. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(AtariSTDmaModeBits))]
        Mode = 0x00,

        /// <summary>
        /// Sectors of 512 bytes still to move.
        /// </summary>
        [Description("Sectors of 512 bytes still to move")]
        SectorCount = 0x01,
    }

    /// <summary>
    /// $FF8606, read.
    /// </summary>
    [Flags]
    public enum AtariSTDmaStatusBits : ushort
    {
        /// <summary>
        /// 1 = no DMA error.
        /// </summary>
        [Description("1 = no DMA error")]
        NoError = 1 << 0,

        /// <summary>
        /// 1 = sectors are still to be moved.
        /// </summary>
        [Description("1 = sectors are still to be moved")]
        SectorCountNotZero = 1 << 1,

        /// <summary>
        /// State of the data request line.
        /// </summary>
        [Description("State of the data request line")]
        DataRequest = 1 << 2,
    }

    /// <summary>
    /// $FF8606, written.
    /// </summary>
    [Flags]
    public enum AtariSTDmaModeBits : ushort
    {
        /// <summary>
        /// Address line A0 of the controller.
        /// </summary>
        [Description("Address line A0 of the controller")]
        A0 = 1 << 1,

        /// <summary>
        /// Address line A1 of the controller.
        /// </summary>
        [Description("Address line A1 of the controller")]
        A1 = 1 << 2,

        /// <summary>
        /// 1 = hard disk controller, 0 = floppy controller.
        /// </summary>
        [Description("1 = hard disk controller, 0 = floppy controller")]
        HardDisk = 1 << 3,

        /// <summary>
        /// $FF8604 is the sector count (0 = the controller).
        /// </summary>
        [Description("$FF8604 is the sector count (0 = the controller)")]
        SectorCountRegister = 1 << 4,

        /// <summary>
        /// DMA off.
        /// </summary>
        [Description("DMA off")]
        DmaOff = 1 << 6,

        /// <summary>
        /// DMA for: 1 = floppy, 0 = hard disk.
        /// </summary>
        [Description("DMA for: 1 = floppy, 0 = hard disk")]
        FloppyDma = 1 << 7,

        /// <summary>
        /// 1 = memory to disk, 0 = disk to memory.
        /// </summary>
        [Description("1 = memory to disk, 0 = disk to memory")]
        Write = 1 << 8,
    }
}
