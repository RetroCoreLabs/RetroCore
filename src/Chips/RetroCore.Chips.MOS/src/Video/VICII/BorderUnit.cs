//
// SPDX-License-Identifier: MIT AND Zlib
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from chips, chips/m6569.h:
//   https://github.com/floooh/chips
//   Copyright (c) 2018 Andre Weissflog, Zlib licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The border unit and its two flip-flops. The main border flip-flop has the
    /// highest display priority — when set, the VIC outputs the border colour
    /// over everything else.
    /// </summary>
    /// <remarks>
    /// The flip-flop logic follows the rules in the C64 VIC-II reference
    /// (zimmers.net "vic-ii.txt" §3.9). The left/right comparison values are
    /// cycle positions; the top/bottom are raster lines.
    /// </remarks>
    public sealed class BorderUnit
    {
        /// <summary>Left border comparison cycle (from CSEL).</summary>
        public ushort left;

        /// <summary>Right border comparison cycle (from CSEL).</summary>
        public ushort right;

        /// <summary>Top border comparison raster (from RSEL).</summary>
        public ushort top;

        /// <summary>Bottom border comparison raster (from RSEL).</summary>
        public ushort bottom;

        /// <summary>Main border flip-flop.</summary>
        public bool main;

        /// <summary>Vertical border flip-flop.</summary>
        public bool vert;

        /// <summary>
        /// True once the bottom comparison line was seen. It sets <see cref="vert"/> at the next
        /// start of a line or left comparison, whichever comes first.
        /// </summary>
        public bool vert_pending;

        /// <summary>Main flip-flop as it was for the last dot drawn.</summary>
        private bool _main_drawn;

        /// <summary>Border colour as palette index (for external inspection).</summary>
        public byte bc_index;

        /// <summary>Border colour as packed RGBA8 (updated when $D020 is written).</summary>
        public uint bc_rgba8;

        /// <summary>Clear both flip-flops.</summary>
        public void Reset()
        {
            main = false;
            vert = false;
            vert_pending = false;
            _main_drawn = false;
        }

        /// <summary>
        /// Update the left/right comparison cycles when CSEL changes.
        /// </summary>
        /// <param name="ctrl_2">Control register 2 ($D016).</param>
        public void UpdateBorderCSEL(byte ctrl_2)
        {
            if ((ctrl_2 & VicConstants.CTRL2_CSEL) != 0)
            {
                // CSEL 1: 40 columns
                left = VicConstants.CSEL1_BORDER_LEFT;
                right = VicConstants.CSEL1_BORDER_RIGHT;
            }
            else
            {
                // CSEL 0: 38 columns
                left = VicConstants.CSEL0_BORDER_LEFT;
                right = VicConstants.CSEL0_BORDER_RIGHT;
            }
        }

        /// <summary>
        /// Update the top/bottom comparison rasters when RSEL changes.
        /// </summary>
        /// <param name="ctrl_1">Control register 1 ($D011).</param>
        public void UpdateBorderRSEL(byte ctrl_1)
        {
            if ((ctrl_1 & VicConstants.CTRL1_RSEL) != 0)
            {
                // RSEL 1: 25 rows
                top = VicConstants.RSEL1_BORDER_TOP;
                bottom = VicConstants.RSEL1_BORDER_BOTTOM;
            }
            else
            {
                // RSEL 0: 24 rows
                top = VicConstants.RSEL0_BORDER_TOP;
                bottom = VicConstants.RSEL0_BORDER_BOTTOM;
            }
        }

        /// <summary>
        /// Compares the raster line with the top and bottom lines. The comparison is made in every
        /// cycle: opening the vertical border works at once, closing it waits for
        /// <see cref="End"/> or <see cref="Left"/>.
        /// </summary>
        /// <param name="v_count">Current raster line.</param>
        /// <param name="ctrl_1">Control register 1 ($D011).</param>
        public void CompareLine(ushort v_count, byte ctrl_1)
        {
            if (v_count == bottom)
            {
                vert_pending = true;
            }
            else if ((v_count == top) && ((ctrl_1 & VicConstants.CTRL1_DEN) != 0))
            {
                vert = false;
                vert_pending = false;
            }
        }

        /// <summary>
        /// The check between two lines: set the vertical flip-flop at the bottom comparison
        /// line, clear it at the top comparison line if DEN is set ("vic-ii.txt" 3.9 rules 2, 3).
        /// </summary>
        /// <param name="v_count">Current raster line.</param>
        /// <param name="ctrl_1">Control register 1 ($D011).</param>
        public void End(ushort v_count, byte ctrl_1)
        {
            CompareLine(v_count, ctrl_1);
            vert = vert_pending;
        }

        /// <summary>
        /// Right-edge check: set the main flip-flop when the beam reaches the
        /// right comparison cycle.
        /// </summary>
        /// <param name="hpos">Current cycle within the line.</param>
        public void Right(uint hpos)
        {
            if (hpos == right)
            {
                main = true;
            }
        }

        /// <summary>
        /// Left-edge check: at the left comparison cycle, update the vertical
        /// flip-flop (rules 4/5) and clear the main flip-flop if the vertical one
        /// is clear (rule 6).
        /// </summary>
        /// <param name="hpos">Current cycle within the line.</param>
        /// <param name="v_count">Current raster line.</param>
        /// <param name="ctrl_1">Control register 1 ($D011).</param>
        public void Left(uint hpos, ushort v_count, byte ctrl_1)
        {
            if (hpos == left)
            {
                // 4. and 5. If the X coordinate reaches the left comparison value, the vertical border flip flop is set in the bottom line and reset in the top line when DEN is set.
                End(v_count, ctrl_1);
                // 6. If the X coordinate reaches the left comparison value and the vertical border flip flop is not set, the main flip flop is reset.
                if (!vert)
                {
                    main = false;
                }
            }
        }

        /// <summary>
        /// Tells which of the 8 dots of a cycle the border covers. With 40 columns the main
        /// flip-flop changes between two cycles, with 38 columns one dot earlier, before dot 7.
        /// </summary>
        /// <param name="ctrl_2">Control register 2 ($D016).</param>
        /// <returns>One bit per dot, bit 0 for the first; 1 is border.</returns>
        public byte CoveredDots(byte ctrl_2)
        {
            bool before = _main_drawn;
            _main_drawn = main;
            if ((ctrl_2 & VicConstants.CTRL2_CSEL) != 0)
            {
                return (byte)(before ? 0xFF : 0x00);
            }
            return (byte)((before ? 0x7F : 0x00) | (main ? 0x80 : 0x00));
        }
    }
}
