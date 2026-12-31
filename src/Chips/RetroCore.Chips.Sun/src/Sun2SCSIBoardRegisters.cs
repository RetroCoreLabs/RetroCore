//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Sun-2 Multibus SCSI Programming, July 1983, pages 3 to 7
//   Sun-2 SCSI Interface Architectural Specification
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.SCSI
{
    /// <summary>
    /// Registers of the Sun-2 SCSI board.
    /// </summary>
    public enum Sun2SCSIBoardWideRegister
    {
        /// <summary>
        /// Data byte of the SCSI bus, in the high half; a read acknowledges it.
        /// </summary>
        [Description("Data byte of the SCSI bus, in the high half; a read acknowledges it")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0x0,

        /// <summary>
        /// Write: command or message byte. Read: status byte, high half; a read acknowledges it.
        /// </summary>
        [Description("Write: command or message byte. Read: status byte, high half; a read acknowledges it")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        CommandStatus = 0x2,

        /// <summary>
        /// Enables, bus lines and errors; a read ends a pending interrupt.
        /// </summary>
        [Description("Enables, bus lines and errors; a read ends a pending interrupt")]
        [ChipRegisterBits(typeof(Sun2SCSIInterfaceControlBits), Access = RegisterAccess.ReadHasSideEffects)]
        InterfaceControl = 0x4,

        /// <summary>
        /// Memory address of the transfer; on the real board only writing works.
        /// </summary>
        [Description("Memory address of the transfer; on the real board only writing works")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(4)]
        DmaAddress = 0x8,

        /// <summary>
        /// Bytes of the transfer; counts up and stops at 0xFFFF.
        /// </summary>
        [Description("Bytes of the transfer; counts up and stops at 0xFFFF")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaCount = 0xC,
    }

    /// <summary>
    /// Bits of the interface control register.
    /// </summary>
    [Flags]
    public enum Sun2SCSIInterfaceControlBits : ushort
    {
        /// <summary>
        /// The board may interrupt.
        /// </summary>
        [Description("The board may interrupt")]
        InterruptEnable = 1 << 0,

        /// <summary>
        /// Transfers go to memory by themselves.
        /// </summary>
        [Description("Transfers go to memory by themselves")]
        DmaEnable = 1 << 1,

        /// <summary>
        /// Transfers use 16-bit words, not bytes.
        /// </summary>
        [Description("Transfers use 16-bit words, not bytes")]
        WordMode = 1 << 2,

        /// <summary>
        /// Parity of the SCSI bus is checked.
        /// </summary>
        [Description("Parity of the SCSI bus is checked")]
        ParityEnable = 1 << 3,

        /// <summary>
        /// Drives the reset line of the bus.
        /// </summary>
        [Description("Drives the reset line of the bus")]
        Reset = 1 << 4,

        /// <summary>
        /// Drives the select line, with the number in the data register.
        /// </summary>
        [Description("Drives the select line, with the number in the data register")]
        Select = 1 << 5,

        /// <summary>
        /// A device holds the bus (read only).
        /// </summary>
        [Description("A device holds the bus (read only)")]
        Busy = 1 << 6,

        /// <summary>
        /// Parity line of the bus (read only).
        /// </summary>
        [Description("Parity line of the bus (read only)")]
        Parity = 1 << 7,

        /// <summary>
        /// 1 = the device sends, 0 = the computer sends (read only).
        /// </summary>
        [Description("1 = the device sends, 0 = the computer sends (read only)")]
        InputOutput = 1 << 8,

        /// <summary>
        /// 1 = command or status, 0 = data (read only).
        /// </summary>
        [Description("1 = command or status, 0 = data (read only)")]
        CommandData = 1 << 9,

        /// <summary>
        /// The transfer is a message (read only).
        /// </summary>
        [Description("The transfer is a message (read only)")]
        Message = 1 << 10,

        /// <summary>
        /// The device waits for the next byte (read only).
        /// </summary>
        [Description("The device waits for the next byte (read only)")]
        Request = 1 << 11,

        /// <summary>
        /// The board asks for an interrupt (read only).
        /// </summary>
        [Description("The board asks for an interrupt (read only)")]
        InterruptRequest = 1 << 12,

        /// <summary>
        /// One byte was left over in word mode (read only).
        /// </summary>
        [Description("One byte was left over in word mode (read only)")]
        OddLength = 1 << 13,

        /// <summary>
        /// A memory access of the transfer failed (read only).
        /// </summary>
        [Description("A memory access of the transfer failed (read only)")]
        BusError = 1 << 14,

        /// <summary>
        /// A byte had wrong parity (read only).
        /// </summary>
        [Description("A byte had wrong parity (read only)")]
        ParityError = 1 << 15,
    }
}
