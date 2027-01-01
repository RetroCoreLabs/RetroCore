//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Sinclair.Tests
{
    /// <summary>
    /// Small helpers of the ULA tests: running to a moment and looking at a pixel.
    /// </summary>
    internal static class UlaTestBeam
    {
        internal const int Border = UlaConstants.DefaultBorder;
        internal const int Width = UlaConstants.ScreenWidth + (Border * 2);
        internal const int Height = UlaConstants.ScreenHeight + (Border * 2);

        /// <summary>
        /// A pixel of the finished picture; 0,0 is the first pixel inside the border, and the border has negative places.
        /// </summary>
        internal static uint Pixel(Ula ula, int x, int y) => ula.GetDisplayBuffer()![((Border + y) * Width) + Border + x];

        /// <summary>
        /// Runs until a T-state of a frame is done. What the test does next happens inside that T-state.
        /// </summary>
        internal static void RunThrough(Ula ula, int frameTState)
        {
            do
            {
                ula.Tick();
            }
            while (ula.FrameTState != frameTState + 1);
        }

        /// <summary>
        /// Runs to the end of the frame, when its picture is given to the host.
        /// </summary>
        internal static void FinishFrame(Ula ula)
        {
            do
            {
                ula.Tick();
            }
            while (ula.FrameTState != 0);
        }

        /// <summary>
        /// Writes port $FE with an OUT instruction that is over when a T-state begins.
        /// </summary>
        /// <remarks>
        /// The last machine cycle of OUT has 4 T-states, and the Z80 pulls IORQ and WR low at the start of the second one.
        /// </remarks>
        internal static void OutThatEndsAt(Ula ula, int frameTState, byte value)
        {
            RunThrough(ula, frameTState - 3);
            ula.WritePort(0x00FE, value);
        }
    }
}
