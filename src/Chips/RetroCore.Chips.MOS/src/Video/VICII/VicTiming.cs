//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// Per-variant raster timing + visible-window geometry for a VIC-II chip.
    /// One instance describes the PAL 6569, another the NTSC 6567R8.
    /// </summary>
    /// <remarks>
    /// The dimensions come from the MOS 6567/6569 application note §3.4:
    ///  - 6569 (PAL-B): 312 lines, 63 cycles/line, 403 visible pixels/line.
    ///  - 6567R8 (NTSC-M): 263 lines, 65 cycles/line, 418 visible pixels/line.
    ///
    /// The per-cycle memory-access engine (see <see cref="Vic2Base"/>) is
    /// identical for the two variants except for the right-border idle tail:
    /// the 40-column display window (cycles 16-55) and the front sprite/refresh
    /// sequence (cycles 1-15) are bit-for-bit the same. NTSC merely inserts two
    /// extra idle cycles between the last graphics access (cycle 55) and the
    /// sprite-0 access — exactly the "g g g i i i i 0" (NTSC) versus
    /// "g g g i i 0" (PAL) difference shown in the timing diagrams of §3.6.3.
    /// That is why <see cref="Sprite0Cycle"/> is always <see cref="LastCycle"/>
    /// minus 5, and everything from there to end-of-line is positioned relative
    /// to <see cref="LastCycle"/>.
    ///
    /// The visible-area fields (<see cref="VisibleX"/> ... <see cref="VisibleH"/>)
    /// are a cosmetic crop — they only decide which slice of the generated frame
    /// is blitted to the framebuffer, not the emulated behaviour. A machine may
    /// adjust them without affecting timing.
    /// </remarks>
    public sealed class VicTiming
    {
        /// <summary>Diagnostic name ("6569 PAL", "6567R8 NTSC").</summary>
        public readonly string Name;

        /// <summary>Number of clock cycles in a raster line (HTOTAL). 63 PAL, 65 NTSC.</summary>
        public readonly byte LastCycle;

        /// <summary>Total raster lines per frame (VTOTAL). 312 PAL, 263 NTSC.</summary>
        public readonly int VTotal;

        /// <summary>
        /// Raster line at which the CRT vertical beam counter resets to 0.
        /// PAL resets mid-blanking (303); NTSC resets at the frame wrap
        /// (<see cref="VTotal"/> - 1) because its vertical blank does not wrap
        /// around line 0.
        /// </summary>
        public readonly int VRetracePos;

        /// <summary>
        /// Cycle of the sprite-0 pointer/data access — always
        /// <see cref="LastCycle"/> - 5. The idle cycles between the last graphics
        /// access (55) and this cycle absorb the variant's extra line length.
        /// </summary>
        public readonly byte Sprite0Cycle;

        /// <summary>Refresh rate in Hz (≈50.12 PAL, ≈59.83 NTSC).</summary>
        public readonly double RefreshRate;

        // ── Visible-window crop (in pixels; X must be a multiple of 8) ──
        /// <summary>Left edge of the visible window, in pixels.</summary>
        public readonly ushort VisibleX;
        /// <summary>Top edge of the visible window, in raster lines.</summary>
        public readonly ushort VisibleY;
        /// <summary>Width of the visible window, in pixels.</summary>
        public readonly ushort VisibleW;
        /// <summary>Height of the visible window, in raster lines.</summary>
        public readonly ushort VisibleH;

        private VicTiming(string name, byte lastCycle, int vTotal, int vRetracePos,
            double refreshRate, ushort visibleX, ushort visibleY, ushort visibleW, ushort visibleH)
        {
            Name = name;
            LastCycle = lastCycle;
            VTotal = vTotal;
            VRetracePos = vRetracePos;
            Sprite0Cycle = (byte)(lastCycle - 5);
            RefreshRate = refreshRate;
            VisibleX = visibleX;
            VisibleY = visibleY;
            VisibleW = visibleW;
            VisibleH = visibleH;
        }

        /// <summary>
        /// Timing for the PAL-B MOS 6569 (63 cycles/line, 312 lines, ≈50.12 Hz).
        /// </summary>
        public static VicTiming Pal()
        {
            return new VicTiming(
                name: "6569 PAL",
                lastCycle: 63,
                vTotal: 312,
                vRetracePos: 303,
                refreshRate: 50.12,
                visibleX: 64,
                visibleY: 24,
                visibleW: 392,
                visibleH: 272);
        }

        /// <summary>
        /// Timing for the NTSC-M MOS 6567R8 (65 cycles/line, 263 lines, ≈59.83 Hz).
        /// </summary>
        /// <remarks>
        /// The cycle count (65) and line count (263) are taken directly from the
        /// application-note dimension table; the engine derives the sprite-access
        /// cycle positions from <see cref="Sprite0Cycle"/>. The visible crop is
        /// chosen so the 320x200 display window plus a border margin lands inside
        /// the framebuffer.
        /// </remarks>
        public static VicTiming Ntsc()
        {
            return new VicTiming(
                name: "6567R8 NTSC",
                lastCycle: 65,
                vTotal: 263,
                vRetracePos: 262,
                refreshRate: 59.83,
                visibleX: 64,
                visibleY: 28,
                visibleW: 392,
                visibleH: 235);
        }
    }
}
