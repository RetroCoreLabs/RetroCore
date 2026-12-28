//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Atari.Shifter;

namespace RetroCore.Chips.Atari.Tests.Shifter
{
    /// <summary>
    /// Draws whole pictures with a shifter that is clocked by hand.
    /// </summary>
    internal static class ShifterPicture
    {
        // More clocks than any picture has: 313 lines of 512.
        private const int LongestPicture = 313 * 512;

        /// <summary>
        /// Clocks the shifter to the end of a picture that was drawn with its registers of now.
        /// </summary>
        /// <param name="shifter">
        /// The chip, connected to no scheduler.
        /// </param>
        public static void Finish(AtariSTShifter shifter)
        {
            // The first end may belong to a picture that began before the registers were set.
            for (int i = 0; i < 2; i++)
            {
                _ = shifter.HasNewFrame;
                int clocks = 0;
                while (!shifter.HasNewFrame && clocks++ <= LongestPicture) shifter.Tick();
            }
        }

        /// <summary>
        /// Draws one picture of the given memory with a chip of its own.
        /// </summary>
        /// <param name="ram">
        /// Reads a word of the memory.
        /// </param>
        /// <param name="videoBase">
        /// Start of the picture, a multiple of 256.
        /// </param>
        /// <param name="resolution">
        /// 0 low, 1 medium, 2 high.
        /// </param>
        /// <param name="palette">
        /// The 16 palette words.
        /// </param>
        /// <returns>The finished picture.</returns>
        public static uint[] Draw(AtariSTShifterRamRead ram, uint videoBase, byte resolution, ushort[] palette)
        {
            AtariSTShifter shifter = new AtariSTShifter(ram, null, 0xFF8200, 0x70, "Picture");
            shifter.Reset();
            shifter.WriteByte(0xFF8201, (byte)(videoBase >> 16));
            shifter.WriteByte(0xFF8203, (byte)(videoBase >> 8));
            shifter.WriteByte(0xFF8260, resolution);
            for (int i = 0; i < 16; i++)
            {
                shifter.WriteByte((uint)(0xFF8240 + (2 * i)), (byte)(palette[i] >> 8));
                shifter.WriteByte((uint)(0xFF8241 + (2 * i)), (byte)palette[i]);
            }
            Finish(shifter);
            return shifter.GetDisplayBuffer()!;
        }
    }
}
