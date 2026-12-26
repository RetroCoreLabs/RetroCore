//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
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

        /// <summary>Border colour as palette index (for external inspection).</summary>
        public byte bc_index;

        /// <summary>Border colour as packed RGBA8 (updated when $D020 is written).</summary>
        public uint bc_rgba8;

        /// <summary>Clear both flip-flops.</summary>
        public void Reset()
        {
            main = false;
            vert = false;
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
        /// Cycle-63 check: set the vertical flip-flop at the bottom comparison
        /// line, clear it at the top comparison line if DEN is set.
        /// </summary>
        /// <param name="v_count">Current raster line.</param>
        /// <param name="ctrl_1">Control register 1 ($D011).</param>
        public void End(ushort v_count, byte ctrl_1)
        {
            // 2. If the Y coordinate reaches the bottom comparison value in cycle 63, the vertical border flip flop is set.
            if (v_count == bottom)
            {
                vert = true;
            }
            // 3. If the Y coordinate reaches the top comparison value in cycle 63 and the DEN bit in register $d011 is set, the vertical border flip flop is reset.
            else if ((v_count == top) && ((ctrl_1 & VicConstants.CTRL1_DEN) != 0))
            {
                vert = false;
            }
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
                // 4. If the X coordinate reaches the left comparison value and the Y coordinate reaches the bottom one, the vertical border flip flop is set.
                if (v_count == bottom)
                {
                    vert = true;
                }
                // 5. If the X coordinate reaches the left comparison value and the Y coordinate reaches the top one and the DEN bit in register $d011 is set, the vertical border flip flop is reset.
                else if ((v_count == top) && ((ctrl_1 & VicConstants.CTRL1_DEN) != 0))
                {
                    vert = false;
                }
                // 6. If the X coordinate reaches the left comparison value and the vertical border flip flop is not set, the main flip flop is reset.
                if (!vert)
                {
                    main = false;
                }
            }
        }
    }
}
