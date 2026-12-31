//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   CpmZ80Machine.cs and CpmDiskController.cs. The machine follows a home-built Z80 board; no document for its disk controller was found
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.CpmZ80
{
    /// <summary>
    /// Ports of the disk controller, counted from port 0x08.
    /// </summary>
    public enum CpmDiskRegister
    {
        /// <summary>
        /// Next byte of the sector; a read moves on to the one after it.
        /// </summary>
        [Description("Next byte of the sector; a read moves on to the one after it")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0,

        /// <summary>
        /// Number of sectors.
        /// </summary>
        [Description("Number of sectors")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SectorCount = 2,

        /// <summary>
        /// Sector number.
        /// </summary>
        [Description("Sector number")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Sector = 3,

        /// <summary>
        /// Track number.
        /// </summary>
        [Description("Track number")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Track = 4,

        /// <summary>
        /// Drive number.
        /// </summary>
        [Description("Drive number")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Drive = 5,

        /// <summary>
        /// Way of counting sectors.
        /// </summary>
        [Description("Way of counting sectors")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        LbaMode = 6,

        /// <summary>
        /// Write: 0x10 = go to track 0, 0x20 = read, 0x30 = write. Read: status; clears the interrupt.
        /// </summary>
        [Description("Write: 0x10 = go to track 0, 0x20 = read, 0x30 = write. Read: status; clears the interrupt")]
        [ChipRegisterBits(typeof(CpmDiskStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        CommandStatus = 7,
    }

    /// <summary>
    /// Bits of the disk status.
    /// </summary>
    [Flags]
    public enum CpmDiskStatusBits : byte
    {
        /// <summary>
        /// A data byte is wanted or waiting.
        /// </summary>
        [Description("A data byte is wanted or waiting")]
        DataRequest = 1 << 3,

        /// <summary>
        /// The drive is ready.
        /// </summary>
        [Description("The drive is ready")]
        Ready = 1 << 6,

        /// <summary>
        /// A command is running.
        /// </summary>
        [Description("A command is running")]
        Busy = 1 << 7,
    }

    /// <summary>
    /// Ports of the console, counted from port 0x02.
    /// </summary>
    public enum CpmConsoleRegister
    {
        /// <summary>
        /// Read: takes the waiting character. Write: sends one.
        /// </summary>
        [Description("Read: takes the waiting character. Write: sends one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0,

        /// <summary>
        /// Whether characters can be sent and are waiting.
        /// </summary>
        [Description("Whether characters can be sent and are waiting")]
        [ChipRegisterBits(typeof(CpmConsoleStatusBits), Access = RegisterAccess.ReadOnly)]
        Status = 1,
    }

    /// <summary>
    /// Bits of the console status.
    /// </summary>
    [Flags]
    public enum CpmConsoleStatusBits : byte
    {
        /// <summary>
        /// A character can be sent; always 1 here.
        /// </summary>
        [Description("A character can be sent; always 1 here")]
        TransmitReady = 1 << 0,

        /// <summary>
        /// A character is waiting.
        /// </summary>
        [Description("A character is waiting")]
        ReceiveReady = 1 << 1,
    }
}
