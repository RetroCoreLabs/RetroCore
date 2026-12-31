//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.MMU.MOS6510
{
    /// <summary>
    /// The two addresses of the port inside the 6510 processor.
    /// </summary>
    /// <remarks>
    /// The names of the pins are those of the Commodore 64: Programmer's Reference Guide, chapter 5, memory map,
    /// locations 0 and 1.
    /// </remarks>
    public enum Mos6510PortRegister
    {
        /// <summary>
        /// Direction of each pin: 1 = output.
        /// </summary>
        [Description("Direction of each pin: 1 = output")]
        [ChipRegisterBits(typeof(Mos6510PortBits), Access = RegisterAccess.ReadWrite)]
        Direction = 0x00,

        /// <summary>
        /// The pins: memory switching and the datasette.
        /// </summary>
        [Description("The pins: memory switching and the datasette")]
        [ChipRegisterBits(typeof(Mos6510PortBits), Access = RegisterAccess.ReadWrite)]
        Data = 0x01,
    }

    /// <summary>
    /// The pins of the port, as the Commodore 64 uses them.
    /// </summary>
    [Flags]
    public enum Mos6510PortBits : byte
    {
        /// <summary>
        /// BASIC ROM at $A000 (0 = RAM).
        /// </summary>
        [Description("BASIC ROM at $A000 (0 = RAM)")]
        LORAM = 1 << 0,

        /// <summary>
        /// KERNAL ROM at $E000 (0 = RAM).
        /// </summary>
        [Description("KERNAL ROM at $E000 (0 = RAM)")]
        HIRAM = 1 << 1,

        /// <summary>
        /// I/O chips at $D000 (0 = character ROM).
        /// </summary>
        [Description("I/O chips at $D000 (0 = character ROM)")]
        CHAREN = 1 << 2,

        /// <summary>
        /// Data line to the datasette.
        /// </summary>
        [Description("Data line to the datasette")]
        CassetteWrite = 1 << 3,

        /// <summary>
        /// 0 = a button of the datasette is down.
        /// </summary>
        [Description("0 = a button of the datasette is down")]
        CassetteSense = 1 << 4,

        /// <summary>
        /// Datasette motor: 0 = on.
        /// </summary>
        [Description("Datasette motor: 0 = on")]
        CassetteMotor = 1 << 5,

        /// <summary>
        /// C128 only: 0 = the CAPS LOCK key is down.
        /// </summary>
        [Description("C128 only: 0 = the CAPS LOCK key is down")]
        CapsLock = 1 << 6,
    }
}
