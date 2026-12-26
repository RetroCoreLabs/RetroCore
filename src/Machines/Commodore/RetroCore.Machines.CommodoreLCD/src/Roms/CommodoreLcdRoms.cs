//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.CommodoreLCD.Roms
{
    /// <summary>
    /// The sizes of the Commodore LCD's ROMs (the 13-apr-1985 prototype configuration):
    /// four 32 KB application/KERNAL ROMs and the 4 KB LCD character generator. The ROM
    /// bytes themselves are not in the code: each ROM is a file in the machine's ROMs
    /// folder, found by <c>RomManager</c> through its slot on <c>CommodoreLcdMachine</c>.
    /// </summary>
    /// <remarks>
    /// Physical placement in the 18-bit (256 KB) address space — upper 128 KB is ROM,
    /// laid out exactly as the original cartridge sockets U102-U105:
    ///  - <c>$20000</c>..<c>$27FFF</c> — U105 SS,CALC (spreadsheet / calculator).
    ///  - <c>$28000</c>..<c>$2FFFF</c> — U104 WP,T,M (word processor / terminal / memo).
    ///  - <c>$30000</c>..<c>$37FFF</c> — U103 (applications).
    ///  - <c>$38000</c>..<c>$3FFFF</c> — U102 KERNAL (holds the reset / IRQ vectors at the top).
    /// The CPU's reset vector at <c>$FFFC</c> is mapped by the MMU to the top of U102.
    /// </remarks>
    public static class CommodoreLcdRoms
    {
        /// <summary>Size of each application / KERNAL ROM socket, in bytes (32 KB).</summary>
        public const int ApplicationRomSize = 0x8000;

        /// <summary>Size of the LCD character generator ROM, in bytes (4 KB).</summary>
        public const int CharacterRomSize = 0x1000;
    }
}
