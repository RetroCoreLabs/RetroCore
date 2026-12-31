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
    /// The raster / sequencer state: horizontal &amp; vertical counters, the
    /// video-counter (VC) and row-counter (RC), Bad-Line detection, and the
    /// raster-compare interrupt line.
    /// </summary>
    /// <remarks>
    /// Behaviour follows the C64 VIC-II reference (zimmers.net "vic-ii.txt"
    /// §3.5-§3.7.2). The synthetic <see cref="vsync_flag"/> / <see cref="hsync_flag"/>
    /// are raised so the owning chip can surface VSYNC/HSYNC events to the host.
    /// </remarks>
    public sealed class RasterUnit
    {
        /// <summary>Current horizontal position (cycle within the line).</summary>
        public byte h_count;

        /// <summary>Current raster line.</summary>
        public ushort v_count;

        /// <summary>
        /// True while the raster line equals the compare line, so that the interrupt comes once
        /// per match and not in every cycle of the line.
        /// </summary>
        public bool irqline_matched;

        /// <summary>Raster-compare interrupt line.</summary>
        public ushort v_irqline;

        /// <summary>Video counter (10-bit), loadable from <see cref="vc_base"/>.</summary>
        public ushort vc;

        /// <summary>Video counter base (10-bit).</summary>
        public ushort vc_base;

        /// <summary>Row counter (3-bit).</summary>
        public byte rc;

        /// <summary>True = in display state, false = in idle state.</summary>
        public bool display_state;

        /// <summary>True when the current line is a Bad Line.</summary>
        public bool badline;

        /// <summary>True once the DEN bit was seen set in raster line $30.</summary>
        public bool frame_badlines_enabled;

        /// <summary>Set when a vertical sync occurs (end of last raster line).</summary>
        public bool vsync_flag;

        /// <summary>Set when a horizontal sync occurs (end of each raster line).</summary>
        public bool hsync_flag;

        /// <summary>Reset every counter and flag.</summary>
        public void Reset()
        {
            // Line 0 begins in cycle 2 (the line counter is cleared one cycle late in the first
            // line of a frame), so the state "a frame has just begun" is cycle 2 of line 0.
            h_count = 2;
            v_count = 0;
            irqline_matched = false;
            v_irqline = 0;
            vc = 0;
            vc_base = 0;
            vsync_flag = false;
            hsync_flag = false;
            rc = 0;
            display_state = false;
            badline = false;
            frame_badlines_enabled = false;
        }

        /// <summary>
        /// Recompute the raster-compare line from the RST8 bit of $D011 and the
        /// $D012 value.
        /// </summary>
        /// <param name="ctrl_1">Control register 1 ($D011).</param>
        /// <param name="rast">Raster-compare low byte ($D012).</param>
        public void UpdateRasterIrqLine(byte ctrl_1, byte rast)
        {
            v_irqline = (ushort)(((ctrl_1 & VicConstants.CTRL1_RST8) << 1) | rast);
        }

        /// <summary>
        /// Cycle-58 display/idle-state update: at RC=7 latch VCBASE from VC and
        /// (absent a Bad Line) drop to idle; while in display state increment RC.
        /// </summary>
        public void UpdateDisplayState()
        {
            if (rc == 7)
            {
                vc_base = vc;
                if (!badline)
                {
                    display_state = false;
                }
            }
            if (display_state)
            {
                rc = (byte)((rc + 1) & 7);
            }
        }

        /// <summary>
        /// Advance to the next raster line, raising HSYNC every line and VSYNC at
        /// the last line of the frame (wrapping the counter).
        /// </summary>
        /// <param name="vTotal">Variant-specific total raster lines.</param>
        public void MoveToNextRasterline(int vTotal)
        {
            hsync_flag = true;  // HSYNC fires at end of every scanline

            if (v_count == (vTotal - 1))
            {
                v_count = 0;
                vc = 0;
                vc_base = 0;
                vsync_flag = true;  // VSYNC fires at end of last rasterline
            }
            else
            {
                v_count++;
            }
        }

        /// <summary>
        /// Compares the raster line with the compare line and latches the raster interrupt when
        /// they become equal. That happens when the line changes, and also when $D011 or $D012 is
        /// written ("vic-ii.txt" 3.12), so the owner calls this in every cycle.
        /// </summary>
        /// <param name="reg">Register file (to set the interrupt latch).</param>
        public void CheckIRQ(VicRegisters reg)
        {
            bool matched = v_count == v_irqline;
            if (matched && !irqline_matched)
            {
                reg[VReg.VICIRQ_int_latch] |= VicConstants.INT_IRST;
            }
            irqline_matched = matched;
        }

        private bool RastRange(ushort r0, ushort r1) => (v_count >= r0) && (v_count <= r1);

        private bool Rast(ushort r) => v_count == r;

        /// <summary>
        /// Allows Bad Lines for this frame when the DEN bit is set in raster line $30.
        /// </summary>
        /// <param name="ctrl_1">Control register 1 ($D011).</param>
        public void LatchDisplayEnable(byte ctrl_1)
        {
            if (Rast(0x30) && (ctrl_1 & VicConstants.CTRL1_DEN) != 0)
            {
                frame_badlines_enabled = true;
            }
        }

        /// <summary>
        /// Update the Bad-Line condition from the current raster line and YSCROLL.
        /// A Bad Line forces display state and steals the bus for c-accesses.
        /// </summary>
        /// <param name="ctrl_1">Control register 1 ($D011).</param>
        public void UpdateBadline(byte ctrl_1)
        {
            if (RastRange(0x30, 0xF7))
            {
                LatchDisplayEnable(ctrl_1);

                // A Bad Line is active when the low 3 raster bits match YSCROLL.
                bool yscroll_match = (v_count & 7) == (byte)(ctrl_1 & 7);
                badline = frame_badlines_enabled && yscroll_match;
            }
            else
            {
                frame_badlines_enabled = false;
                badline = false;
            }
            if (badline)
            {
                display_state = true;
            }
        }

        /// <summary>
        /// Tells whether a write to YSCROLL has just made this line a Bad Line. The graphics access
        /// comes first in the cycle, before <see cref="UpdateBadline"/> takes the change over.
        /// </summary>
        /// <param name="ctrl_1">Control register 1 ($D011).</param>
        /// <returns>True in the first cycle of the Bad Line condition.</returns>
        public bool BadLineBegins(byte ctrl_1)
            => !badline && frame_badlines_enabled && RastRange(0x30, 0xF7) && (v_count & 7) == (ctrl_1 & 7);

        /// <summary>
        /// Cycle-14 rewind: load VC from VCBASE, clear VMLI, and (on a Bad Line)
        /// reset RC to 0.
        /// </summary>
        /// <param name="vm">Video-matrix buffer to rewind.</param>
        public void Rewind_vc_vmli_rc(VideoMatrix vm)
        {
            vc = vc_base;
            vm.vmli = 0;
            if (badline)
            {
                rc = 0;
            }
        }
    }
}
