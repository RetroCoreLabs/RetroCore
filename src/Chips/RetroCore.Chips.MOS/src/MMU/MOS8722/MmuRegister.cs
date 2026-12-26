//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;

namespace RetroCore.Chips.MOS.MMU.MOS8722
{
    /// <summary>
    /// The 12 MMU registers visible in the I/O block at <c>$D500-$D50B</c>.
    /// </summary>
    /// <remarks>
    /// The MMU's 17 registers are split into two groups: these twelve in the I/O
    /// block, and a second group of five "load configuration" registers at
    /// <c>$FF00-$FF04</c> that are visible in every memory configuration. The
    /// configuration register appears in both groups (it is one register at two
    /// addresses). See the Commodore 128 Programmer's Reference Guide and
    /// http://www.oxyron.de/html/registers_mmu.html.
    /// </remarks>
    public enum MmuRegister
    {
        /// <summary>$D500 — configuration register (also at $FF00): selects the visible memory resources.</summary>
        [Description("Configuration register (mirrored at $FF00)")]
        CR = 0,

        /// <summary>$D501 — preconfiguration register A (loaded into CR by a store to $FF01).</summary>
        [Description("Preconfiguration register A")]
        PRE_A = 1,

        /// <summary>$D502 — preconfiguration register B (loaded into CR by a store to $FF02).</summary>
        [Description("Preconfiguration register B")]
        PRE_B = 2,

        /// <summary>$D503 — preconfiguration register C (loaded into CR by a store to $FF03).</summary>
        [Description("Preconfiguration register C")]
        PRE_C = 3,

        /// <summary>$D504 — preconfiguration register D (loaded into CR by a store to $FF04).</summary>
        [Description("Preconfiguration register D")]
        PRE_D = 4,

        /// <summary>$D505 — mode configuration register (MMUMCR): processor select, 64/128 mode, GAME/EXROM/FSDIR, 40/80 key.</summary>
        [Description("Mode configuration register — processor/mode/GAME/EXROM/40-80")]
        MCR = 5,

        /// <summary>$D506 — RAM configuration register (MMURCR): common-RAM area + VIC RAM block.</summary>
        [Description("RAM configuration register — common RAM + VIC block")]
        RCR = 6,

        /// <summary>$D507 — page 0 page pointer (relocates zero page); commits the P0H latch.</summary>
        [Description("Page 0 page pointer (commits P0H latch)")]
        P0L = 7,

        /// <summary>$D508 — page 0 block pointer (latched; bits 4-7 read high).</summary>
        [Description("Page 0 block pointer (latched)")]
        P0H = 8,

        /// <summary>$D509 — page 1 page pointer (relocates the stack page); commits the P1H latch.</summary>
        [Description("Page 1 page pointer (commits P1H latch)")]
        P1L = 9,

        /// <summary>$D50A — page 1 block pointer (latched; bits 4-7 read high).</summary>
        [Description("Page 1 block pointer (latched)")]
        P1H = 10,

        /// <summary>$D50B — MMU version register (read-only): RAM-block count + chip version.</summary>
        [Description("Version register — RAM block count + MMU version")]
        VER = 11,

        /// <summary>Number of registers in the I/O-block group (12).</summary>
        NUM_REGS = 12
    }
}
