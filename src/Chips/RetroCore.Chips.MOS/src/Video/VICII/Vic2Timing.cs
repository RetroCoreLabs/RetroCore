//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// What differs between the chips for the television standards: the line, the number of lines, and which part of the
    /// frame the picture shows.
    /// </summary>
    public sealed class Vic2Timing
    {
        private static readonly Vic2Timing s_pal = new Vic2Timing("PAL", Vic2Line.Clocks63, 312, 985248, 15, 272, 303);
        private static readonly Vic2Timing s_ntsc = new Vic2Timing("NTSC", Vic2Line.Clocks65, 263, 1022727, 27, 235, 17);
        private static readonly Vic2Timing s_oldNtsc = new Vic2Timing("NTSC, 262 lines", Vic2Line.Clocks64, 262, 1022727, 27, 235, 17);

        // 1023445 Hz is the PAL-N colour carrier, 3.58205625 MHz, times 4, divided by 14 as in the 6567. No document about the
        // chip gives its clock. Lines and clocks are second hand, and that its picture and its sync stand in the same lines as
        // on the 6569 is [no document].
        private static readonly Vic2Timing s_palN = new Vic2Timing("PAL-N", Vic2Line.Clocks65, 312, 1023445, 15, 272, 303);

        private Vic2Timing(string standard, Vic2Line line, int lines, int clockHz, int firstVisibleLine, int visibleHeight, int syncLine)
        {
            Standard = standard;
            Line = line;
            Lines = lines;
            ClockHz = clockHz;
            FirstVisibleLine = firstVisibleLine;
            VisibleHeight = visibleHeight;
            SyncLine = syncLine;
        }

        /// <summary>
        /// The television standard.
        /// </summary>
        public string Standard { get; }

        /// <summary>
        /// The steps of one line.
        /// </summary>
        public Vic2Line Line { get; }

        /// <summary>
        /// Lines in a frame ([B] 3.4).
        /// </summary>
        public int Lines { get; }

        /// <summary>
        /// Clocks in a line ([B] 3.4).
        /// </summary>
        public int ClocksPerLine => Line.Clocks;

        /// <summary>
        /// Clocks in a frame.
        /// </summary>
        public int ClocksPerFrame => Lines * Line.Clocks;

        /// <summary>
        /// Clocks in a second.
        /// </summary>
        public int ClockHz { get; }

        /// <summary>
        /// Frames in a second.
        /// </summary>
        public double RefreshRate => (double)ClockHz / ClocksPerFrame;

        /// <summary>
        /// Width of the picture in dots. Our choice: the 320 dots of the window with 32 to its left and 40 to its right. The
        /// chip shows a little more, 403 to 418 dots ([B] 3.4).
        /// </summary>
        public int VisibleWidth => 392;

        /// <summary>
        /// Height of the picture in lines.
        /// </summary>
        public int VisibleHeight { get; }

        /// <summary>
        /// The raster line of the picture's first row. Our choice, which puts the window near the middle; the chip blanks
        /// lines 13 to 40 on the 6567 and 300 to 15 on the 6569 ([B] 3.4).
        /// </summary>
        public int FirstVisibleLine { get; }

        /// <summary>
        /// The first line of the vertical sync pulse: 17 on the 6567 ([D] sheet 13), 303 on the 6569 ([T] c128/interlace).
        /// </summary>
        public int SyncLine { get; }

        /// <summary>
        /// The 6569, 8565 and 8566: 312 lines of 63 clocks ([B] 3.4).
        /// </summary>
        /// <returns>
        /// The timing; always the same object.
        /// </returns>
        public static Vic2Timing Pal() => s_pal;

        /// <summary>
        /// The 6567R8, 8562 and 8564: 263 lines of 65 clocks ([B] 3.4).
        /// </summary>
        /// <returns>
        /// The timing; always the same object.
        /// </returns>
        public static Vic2Timing Ntsc() => s_ntsc;

        /// <summary>
        /// The 6567R56A, the first of the NTSC chips: 262 lines of 64 clocks ([B] 3.4).
        /// </summary>
        /// <returns>
        /// The timing; always the same object.
        /// </returns>
        public static Vic2Timing OldNtsc() => s_oldNtsc;

        /// <summary>
        /// The 6572 for Argentina: 312 lines of 65 clocks.
        /// </summary>
        /// <returns>
        /// The timing; always the same object.
        /// </returns>
        public static Vic2Timing PalN() => s_palN;
    }
}
