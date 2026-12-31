//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NEC uPD765 Single/Double Density Floppy Disk Controller data sheet, December 1978: main status register, status registers 0 to 3, SPECIFY command
//   IBM Personal Computer AT Technical Reference 1502494, March 1984, ports 3F0 to 3F7 diskette controller
//   Intel 82077 data sheet 290166, section 2.1: the same port layout in one chip
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Nec.Floppy.UPD765
{
    /// <summary>
    /// Bits of the data rate register.
    /// </summary>
    [Flags]
    public enum FdcDataRateBits : byte
    {
        /// <summary>
        /// Data rate.
        /// </summary>
        [Description("Data rate: 0 = 500, 1 = 300, 2 = 250 kbit/s, 3 = 1 Mbit/s")]
        DataRate = 0x03,
    }

    /// <summary>
    /// Registers inside the uPD765 that are read through commands, for the register list of the tools.
    /// </summary>
    public enum Upd765InternalRegister
    {
        /// <summary>
        /// ST0, how the last command ended, drive and head.
        /// </summary>
        [Description("ST0, how the last command ended, drive and head")]
        [ChipRegisterBits(typeof(StatusRegister0), Access = RegisterAccess.ReadOnly)]
        Status0 = 0x00,

        /// <summary>
        /// ST1, errors of the last read or write.
        /// </summary>
        [Description("ST1, errors of the last read or write")]
        [ChipRegisterBits(typeof(StatusRegister1), Access = RegisterAccess.ReadOnly)]
        Status1 = 0x01,

        /// <summary>
        /// ST2, errors of the last read or write, cylinder and data marks.
        /// </summary>
        [Description("ST2, errors of the last read or write, cylinder and data marks")]
        [ChipRegisterBits(typeof(StatusRegister2), Access = RegisterAccess.ReadOnly)]
        Status2 = 0x02,

        /// <summary>
        /// ST3, drive lines, from the last SENSE DRIVE STATUS.
        /// </summary>
        [Description("ST3, drive lines, from the last SENSE DRIVE STATUS")]
        [ChipRegisterBits(typeof(StatusRegister3), Access = RegisterAccess.ReadOnly)]
        Status3 = 0x03,

        /// <summary>
        /// Command byte of the command in progress or last done.
        /// </summary>
        [Description("Command byte of the command in progress or last done")]
        Command = 0x04,

        /// <summary>
        /// Phase of the command.
        /// </summary>
        [Description("Phase of the command: 0 = idle, 1 = command, 2 = execution, 3 = result")]
        Phase = 0x05,

        /// <summary>
        /// Drive number of the last command.
        /// </summary>
        [Description("Drive number of the last command")]
        SelectedDrive = 0x06,

        /// <summary>
        /// Data rate last written.
        /// </summary>
        [Description("Data rate last written")]
        [ChipRegisterBits(typeof(FdcDataRateBits))]
        DataRate = 0x07,

        /// <summary>
        /// Step rate time, from SPECIFY.
        /// </summary>
        [Description("Step rate time, from SPECIFY")]
        StepRate = 0x08,

        /// <summary>
        /// Head unload time, from SPECIFY.
        /// </summary>
        [Description("Head unload time, from SPECIFY")]
        HeadUnload = 0x09,

        /// <summary>
        /// Head load time, from SPECIFY.
        /// </summary>
        [Description("Head load time, from SPECIFY")]
        HeadLoad = 0x0A,

        /// <summary>
        /// Transfers without DMA, from SPECIFY.
        /// </summary>
        [Description("Transfers without DMA, from SPECIFY: 1 = on")]
        NonDma = 0x0B,

        /// <summary>
        /// Present cylinder number of drive 0, as the controller counts it.
        /// </summary>
        [Description("Present cylinder number of drive 0, as the controller counts it")]
        PresentCylinder0 = 0x10,

        /// <summary>
        /// Present cylinder number of drive 1.
        /// </summary>
        [Description("Present cylinder number of drive 1")]
        PresentCylinder1 = 0x11,

        /// <summary>
        /// Present cylinder number of drive 2.
        /// </summary>
        [Description("Present cylinder number of drive 2")]
        PresentCylinder2 = 0x12,

        /// <summary>
        /// Present cylinder number of drive 3.
        /// </summary>
        [Description("Present cylinder number of drive 3")]
        PresentCylinder3 = 0x13,

        /// <summary>
        /// Cylinder where the head of drive 0 really stands.
        /// </summary>
        [Description("Cylinder where the head of drive 0 really stands")]
        HeadPosition0 = 0x18,

        /// <summary>
        /// Cylinder where the head of drive 1 really stands.
        /// </summary>
        [Description("Cylinder where the head of drive 1 really stands")]
        HeadPosition1 = 0x19,

        /// <summary>
        /// Cylinder where the head of drive 2 really stands.
        /// </summary>
        [Description("Cylinder where the head of drive 2 really stands")]
        HeadPosition2 = 0x1A,

        /// <summary>
        /// Cylinder where the head of drive 3 really stands.
        /// </summary>
        [Description("Cylinder where the head of drive 3 really stands")]
        HeadPosition3 = 0x1B,
    }
}
