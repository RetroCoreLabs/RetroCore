//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.MMU.MOS8722
{
    /// <summary>
    /// Fields of a configuration register.
    /// </summary>
    [Flags]
    public enum MmuConfigurationBits : byte
    {
        /// <summary>
        /// $D000-$DFFF: 0 = I/O chips, 1 = what the C000 field picks.
        /// </summary>
        [Description("$D000-$DFFF: 0 = I/O chips, 1 = what the C000 field picks")]
        IoOff = 1 << 0,

        /// <summary>
        /// $4000-$7FFF: 0 = BASIC ROM, 1 = RAM.
        /// </summary>
        [Description("$4000-$7FFF: 0 = BASIC ROM, 1 = RAM")]
        LowBasicOff = 1 << 1,

        /// <summary>
        /// $8000-$BFFF: 0 system ROM, 1 ROM on the internal socket, 2 cartridge, 3 RAM.
        /// </summary>
        [Description("$8000-$BFFF: 0 system ROM, 1 ROM on the internal socket, 2 cartridge, 3 RAM")]
        Area8000 = 0x0C,

        /// <summary>
        /// $C000-$FFFF: 0 system ROM, 1 ROM on the internal socket, 2 cartridge, 3 RAM.
        /// </summary>
        [Description("$C000-$FFFF: 0 system ROM, 1 ROM on the internal socket, 2 cartridge, 3 RAM")]
        AreaC000 = 0x30,

        /// <summary>
        /// Which 64 KB of RAM the processor sees.
        /// </summary>
        [Description("Which 64 KB of RAM the processor sees")]
        RamBank = 0xC0,
    }

    /// <summary>
    /// Bits of the mode register, $D505.
    /// </summary>
    [Flags]
    public enum MmuModeBits : byte
    {
        /// <summary>
        /// Processor: 1 = 8502, 0 = Z80.
        /// </summary>
        [Description("Processor: 1 = 8502, 0 = Z80")]
        Is8502 = 1 << 0,

        /// <summary>
        /// Direction of the fast serial bus.
        /// </summary>
        [Description("Direction of the fast serial bus")]
        FastSerialOut = 1 << 3,

        /// <summary>
        /// GAME line of the cartridge port.
        /// </summary>
        [Description("GAME line of the cartridge port")]
        Game = 1 << 4,

        /// <summary>
        /// EXROM line of the cartridge port.
        /// </summary>
        [Description("EXROM line of the cartridge port")]
        Exrom = 1 << 5,

        /// <summary>
        /// C64 mode.
        /// </summary>
        [Description("C64 mode")]
        C64Mode = 1 << 6,

        /// <summary>
        /// 40/80 DISPLAY key: 1 = up, 0 = down.
        /// </summary>
        [Description("40/80 DISPLAY key: 1 = up, 0 = down")]
        Key4080 = 1 << 7,
    }

    /// <summary>
    /// Fields of the RAM configuration register, $D506.
    /// </summary>
    [Flags]
    public enum MmuRamConfigurationBits : byte
    {
        /// <summary>
        /// Size of the shared RAM: 0 = 1 KB, 1 = 4 KB, 2 = 8 KB, 3 = 16 KB.
        /// </summary>
        [Description("Size of the shared RAM: 0 = 1 KB, 1 = 4 KB, 2 = 8 KB, 3 = 16 KB")]
        SharedSize = 0x03,

        /// <summary>
        /// Shared RAM at the bottom of memory.
        /// </summary>
        [Description("Shared RAM at the bottom of memory")]
        SharedAtBottom = 1 << 2,

        /// <summary>
        /// Shared RAM at the top of memory.
        /// </summary>
        [Description("Shared RAM at the top of memory")]
        SharedAtTop = 1 << 3,

        /// <summary>
        /// Which 64 KB of RAM the VIC-II sees.
        /// </summary>
        [Description("Which 64 KB of RAM the VIC-II sees")]
        VicBank = 0xC0,
    }

    /// <summary>
    /// The high byte of a page pointer.
    /// </summary>
    [Flags]
    public enum MmuPageHighBits : byte
    {
        /// <summary>
        /// Bank the page is taken from.
        /// </summary>
        [Description("Bank the page is taken from")]
        Bank = 0x0F,
    }

    /// <summary>
    /// Fields of the version register, $D50B.
    /// </summary>
    [Flags]
    public enum MmuVersionBits : byte
    {
        /// <summary>
        /// Version of the chip.
        /// </summary>
        [Description("Version of the chip")]
        Version = 0x0F,

        /// <summary>
        /// Number of 64 KB banks.
        /// </summary>
        [Description("Number of 64 KB banks")]
        Banks = 0xF0,
    }
}
