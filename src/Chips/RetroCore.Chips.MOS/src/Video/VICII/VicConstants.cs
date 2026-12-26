//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// VIC-II constants shared by every chip variant: register-bit masks, the
    /// virtual "pin" bits used internally to pass BA/AEC/IRQ between the engine
    /// and the units, and the display-window border comparison values.
    /// </summary>
    /// <remarks>
    /// The control-register bit masks are kept as plain <see cref="byte"/>
    /// constants (rather than only the decorated <see cref="Ctrl1Bits"/> /
    /// <see cref="Ctrl2Bits"/> flag enums) so the hot-path unit code can do
    /// branch-free <c>(reg &amp; MASK) != 0</c> tests without enum casts.
    ///
    /// The border first/last comparison values are identical for PAL and NTSC —
    /// the display window is the same 320x200 (40x25) area on both; only the
    /// surrounding blanking differs. See MOS 6567/6569 application note §3.4.
    /// </remarks>
    public static class VicConstants
    {
        // ── Control register 1 ($D011) bit masks ──
        /// <summary>Raster-compare MSB.</summary>
        public const byte CTRL1_RST8 = 1 << 7;
        /// <summary>Extended colour mode.</summary>
        public const byte CTRL1_ECM = 1 << 6;
        /// <summary>Bitmap mode.</summary>
        public const byte CTRL1_BMM = 1 << 5;
        /// <summary>Display enable.</summary>
        public const byte CTRL1_DEN = 1 << 4;
        /// <summary>Row select (25/24 rows).</summary>
        public const byte CTRL1_RSEL = 1 << 3;
        /// <summary>Vertical scroll (low 3 bits).</summary>
        public const byte CTRL1_YSCROLL = (1 << 2) | (1 << 1) | (1 << 0);

        // ── Control register 2 ($D016) bit masks ──
        /// <summary>Reset bit (unused on production silicon).</summary>
        public const byte CTRL2_RES = 1 << 5;
        /// <summary>Multicolour mode.</summary>
        public const byte CTRL2_MCM = 1 << 4;
        /// <summary>Column select (40/38 columns).</summary>
        public const byte CTRL2_CSEL = 1 << 3;
        /// <summary>Horizontal scroll (low 3 bits).</summary>
        public const byte CTRL2_XSCROLL = (1 << 2) | (1 << 1) | (1 << 0);

        // ── Interrupt latch / mask ($D019/$D01A) bit masks ──
        /// <summary>Main IRQ flag (latch bit 7).</summary>
        public const byte INT_IRQ = 1 << 7;
        /// <summary>Light-pen interrupt latch.</summary>
        public const byte INT_ILP = 1 << 3;
        /// <summary>Sprite-to-sprite collision interrupt latch.</summary>
        public const byte INT_IMMC = 1 << 2;
        /// <summary>Sprite-to-background collision interrupt latch.</summary>
        public const byte INT_IMBC = 1 << 1;
        /// <summary>Raster interrupt latch.</summary>
        public const byte INT_IRST = 1 << 0;

        // ── Display-window border comparison values (shared PAL/NTSC) ──
        /// <summary>Top border raster when RSEL=1 (25 rows).</summary>
        public const byte RSEL1_BORDER_TOP = 51;
        /// <summary>Bottom border raster when RSEL=1.</summary>
        public const byte RSEL1_BORDER_BOTTOM = 251;
        /// <summary>Top border raster when RSEL=0 (24 rows).</summary>
        public const byte RSEL0_BORDER_TOP = 55;
        /// <summary>Bottom border raster when RSEL=0.</summary>
        public const byte RSEL0_BORDER_BOTTOM = 247;
        /// <summary>Left border cycle when CSEL=1 (40 columns).</summary>
        public const byte CSEL1_BORDER_LEFT = 16;
        /// <summary>Right border cycle when CSEL=1.</summary>
        public const byte CSEL1_BORDER_RIGHT = 56;
        /// <summary>Left border cycle when CSEL=0 (38 columns).</summary>
        public const byte CSEL0_BORDER_LEFT = 17;
        /// <summary>Right border cycle when CSEL=0.</summary>
        public const byte CSEL0_BORDER_RIGHT = 55;

        /// <summary>Number of sprites (MOBs — Movable OBject Blocks).</summary>
        public const int NUM_MOBS = 8;

        // ── Internal virtual "pin" bits ──
        // These mirror the legacy floooh/chips pin layout; they are passed as a
        // bit field through the per-cycle engine to communicate side-band signal
        // state (the CPU RDY/BA halt and the AEC bus-grant) without a real pin bus.
        /// <summary>IRQ output pin (shared with the CPU IRQ input).</summary>
        public const ulong PIN_IRQ = 1UL << 26;
        /// <summary>BA (Bus Available) pin — drives the CPU RDY/halt during badlines and sprite DMA.</summary>
        public const ulong PIN_BA = 1UL << 28;
        /// <summary>AEC (Address Enable Control) pin — VIC has taken the bus.</summary>
        public const ulong PIN_AEC = 1UL << 29;
    }
}
