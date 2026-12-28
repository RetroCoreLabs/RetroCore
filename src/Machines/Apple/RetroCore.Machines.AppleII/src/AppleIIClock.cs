//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The clocks of the Apple II board. All come from one crystal.
    /// </summary>
    public static class AppleIIClock
    {
        /// <summary>
        /// The master crystal, 14.31818 MHz (Apple IIe Technical Reference Manual, page 162).
        /// </summary>
        public const double CrystalHz = 14_318_180.0;

        /// <summary>
        /// CPU cycles in a line of the picture: the horizontal counter has 65 states (the same, page 174).
        /// </summary>
        public const int CyclesPerLine = 65;

        /// <summary>
        /// Lines in a picture, the 192 that are shown and the blank ones (the same, page 175).
        /// </summary>
        public const int LinesPerPicture = 262;

        /// <summary>
        /// Lines that are shown, the first ones of the picture; lines 192 to 261 are blank (the same, page 175).
        /// </summary>
        public const int ShownLines = 192;

        /// <summary>
        /// The CPU's cycles in a second, 1,020,484.
        /// </summary>
        /// <remarks>
        /// A cycle is 14 periods of the crystal, 1.0227 MHz (table 7-5), but the last one of each line is
        /// two periods, 140 ns, longer so that every line starts at the same point of the colour signal
        /// (Apple IIc Technical Reference Manual, page 270; in all Apple II computers: Apple IIgs
        /// Hardware Reference, chapter 2). The machine gives every cycle the mean length.
        /// </remarks>
        public const double CpuHz = CrystalHz * CyclesPerLine / (CyclesPerLine * 14 + 2);

        /// <summary>
        /// Pictures in a second, 59.92.
        /// </summary>
        public const double PictureHz = CpuHz / (CyclesPerLine * LinesPerPicture);

        /// <summary>
        /// Tells whether the picture is in its blank lines.
        /// </summary>
        /// <param name="cycles">
        /// CPU cycles since the power came on. Line 0 of the first picture is taken to start with them:
        /// the manuals do not say where the counters stand at power-on.
        /// </param>
        /// <returns>
        /// True in lines 192 to 261.
        /// </returns>
        public static bool IsVerticalBlanking(long cycles)
            => cycles % (CyclesPerLine * LinesPerPicture) >= CyclesPerLine * ShownLines;
    }
}
