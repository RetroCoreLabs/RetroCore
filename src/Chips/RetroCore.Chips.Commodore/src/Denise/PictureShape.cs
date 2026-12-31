//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Commodore.Agnus;

namespace RetroCore.Chips.Commodore.Denise
{
    // Which part of the beam's way is shown, and how it lies in the picture buffer. It is measured once for each
    // picture, before its first line.
    internal readonly record struct PictureShape
    {
        // From this many lines on, a picture without interlace is as high as both halves of an interlaced one
        // (PAL 572, NTSC 482), so each line gets one row and not two. The monitor drivers of the system software give
        // 201 to 307 lines or at least 401.
        private const int LinesOfHighPicture = 400;

        // The first count of a row, and the count after its last one. The end is nearly always in the next line.
        public int FirstClock { get; init; }

        public int EndClock { get; init; }

        // Colour clocks in a row.
        public int Clocks { get; init; }

        public int FirstLine { get; init; }

        public int Lines { get; init; }

        public int RowsOfLine { get; init; }

        public int Width => Clocks * 4;

        public int Height => Lines * RowsOfLine;

        public static PictureShape Pal { get; } = new PictureShape
        {
            FirstClock = DeniseBase.FirstClock,
            EndClock = DeniseBase.BlankClock,
            Clocks = DeniseBase.PictureWidth / 4,
            FirstLine = DeniseBase.FirstPictureLine,
            Lines = DeniseBase.PictureHeight / 2,
            RowsOfLine = 2
        };

        // One without a dot when the registers leave nothing to show.
        public static PictureShape Measure(AmigaBeam beam, int firstClock, int endClock)
        {
            int length = beam.ShortLineClocks;
            int lines = beam.ShownLinesEnd - beam.BlankStopLine - 1;
            if (firstClock >= length || endClock >= length || lines <= 0) return default;
            return new PictureShape
            {
                FirstClock = firstClock,
                EndClock = endClock,
                Clocks = endClock > firstClock ? endClock - firstClock : endClock + length - firstClock,
                FirstLine = beam.BlankStopLine + 1,
                Lines = lines,
                RowsOfLine = lines >= LinesOfHighPicture && !beam.Interlace ? 1 : 2
            };
        }

        // How many times the host draws a dot side by side and a row one below the other. A 70 ns dot of a television
        // picture is as wide as one of its rows is high, and so is a 35 ns dot where the lines come twice as fast.
        public (int X, int Y) DotFactors(bool halfDots)
        {
            int width = halfDots ? 1 : 2;
            if (Lines < LinesOfHighPicture) return halfDots ? (1, 2) : (1, 1);
            return (width * RowsOfLine, 1);
        }
    }
}
