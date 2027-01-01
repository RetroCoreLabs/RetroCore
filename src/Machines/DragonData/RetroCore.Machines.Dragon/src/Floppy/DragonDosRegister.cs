//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Dragon.Floppy
{
    /// <summary>
    /// The registers of the DragonDOS cartridge, as offsets from $FF40.
    /// </summary>
    /// <remarks>
    /// From "Circuit diagram for Dragon disc controller", redrawn for the National Dragon User Group from the original
    /// of 20 June 1983: the WD2797 is at the first four addresses and a 74LS174 latch at $FF48.
    /// </remarks>
    public enum DragonDosRegister
    {
        /// <summary>
        /// Floppy chip: read the status, and its interrupt is cleared; write a command.
        /// </summary>
        [Description("Floppy chip: read the status, and its interrupt is cleared; write a command")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        StatusOrCommand = 0x00,

        /// <summary>
        /// Floppy chip: track.
        /// </summary>
        [Description("Floppy chip: track")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Track = 0x01,

        /// <summary>
        /// Floppy chip: sector.
        /// </summary>
        [Description("Floppy chip: sector")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Sector = 0x02,

        /// <summary>
        /// Floppy chip: data. Reading takes the byte.
        /// </summary>
        [Description("Floppy chip: data. Reading takes the byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0x03,

        /// <summary>
        /// Drive, motor, density. Write only; shows the value last written.
        /// </summary>
        [Description("Drive, motor, density. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(DragonDosControlBits))]
        Control = 0x08,
    }

    /// <summary>
    /// $FF48.
    /// </summary>
    [Flags]
    public enum DragonDosControlBits : byte
    {
        /// <summary>
        /// Drive, 0 to 3.
        /// </summary>
        [Description("Drive, 0 to 3")]
        Drive = 0x03,

        /// <summary>
        /// Motor on, and the selected drive answers. With 0 no drive is selected.
        /// </summary>
        [Description("Motor on, and the selected drive answers")]
        Motor = 1 << 2,

        /// <summary>
        /// Single density (0 = double).
        /// </summary>
        [Description("Single density (0 = double)")]
        SingleDensity = 1 << 3,

        /// <summary>
        /// Write precompensation.
        /// </summary>
        [Description("Write precompensation")]
        Precompensation = 1 << 4,

        /// <summary>
        /// The floppy chip may raise NMI.
        /// </summary>
        [Description("The floppy chip may raise NMI")]
        NmiEnable = 1 << 5,
    }
}
