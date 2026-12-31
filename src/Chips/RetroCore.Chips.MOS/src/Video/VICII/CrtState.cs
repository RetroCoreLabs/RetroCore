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
    /// Tracks the simulated CRT raster-beam position and owns the RGBA frame
    /// buffer the pixel decoder writes into.
    /// </summary>
    /// <remarks>
    /// <see cref="x"/> / <see cref="y"/> are the beam coordinates in
    /// character-cell units (one step = 8 pixels horizontally). The visible
    /// window <c>[vis_x0,vis_x1) x [vis_y0,vis_y1)</c> is the slice of the
    /// generated frame that is actually rendered into <see cref="rgba8_buffer"/>.
    /// </remarks>
    public sealed class CrtState
    {
        /// <summary>Horizontal beam position (reset each line).</summary>
        public ushort x;

        /// <summary>Vertical beam position (reset at vertical retrace).</summary>
        public ushort y;

        /// <summary>Visible-area left/top edges (character-cell units).</summary>
        public ushort vis_x0, vis_y0;

        /// <summary>Visible-area right/bottom edges (character-cell units).</summary>
        public ushort vis_x1, vis_y1;

        /// <summary>Visible-area width/height (character-cells / lines).</summary>
        public ushort vis_w, vis_h;

        /// <summary>The framebuffer the pixel decoder fills (ARGB 0xAARRGGBB).</summary>
        public uint[]? rgba8_buffer;

        /// <summary>
        /// Allocate the framebuffer and compute the visible window from the
        /// pixel-space description. Horizontal coordinates must be multiples of 8.
        /// </summary>
        /// <param name="visX">Left edge in pixels.</param>
        /// <param name="visY">Top edge in raster lines.</param>
        /// <param name="visW">Width in pixels.</param>
        /// <param name="visH">Height in raster lines.</param>
        public void InitCrtState(ushort visX, ushort visY, ushort visW, ushort visH)
        {
            vis_x0 = (ushort)(visX / 8);
            vis_y0 = visY;
            vis_w = (ushort)(visW / 8);
            vis_h = visH;
            vis_x1 = (ushort)(vis_x0 + vis_w);
            vis_y1 = (ushort)(vis_y0 + vis_h);

            rgba8_buffer = new uint[visW * visH];
        }

        /// <summary>
        /// Advance to the next CRT line. The horizontal position resets. The vertical one goes
        /// back to 0 at the vertical sync, and without one after a whole frame of lines, as the
        /// vertical oscillator of a television does; otherwise it increments.
        /// </summary>
        /// <param name="sync">Whether the vertical sync is in this line.</param>
        /// <param name="frameLines">Raster lines of a normal frame.</param>
        /// <remarks>
        /// A program can leave the sync out with the test bit of the VIC-IIe, which makes the raster
        /// counter run through the lines in one clock each. The d030tester program does it in every
        /// frame.
        /// </remarks>
        public void NextCrtline(bool sync, int frameLines)
        {
            x = 0;
            if (sync || y >= frameLines - 1)
            {
                y = 0;
            }
            else
            {
                y++;
            }
        }

        /// <summary>Reset the beam position.</summary>
        public void Reset()
        {
            x = 0;
            y = 0;
        }
    }
}
