//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Commodore.Agnus
{
    /// <summary>
    /// Where the video beam is. Agnus moves it; the picture side reads it, as a monitor follows the
    /// sync signals.
    /// </summary>
    public sealed class AmigaBeam
    {
        /// <summary>
        /// Colour clocks in a PAL line (Amiga Hardware Reference Manual, chapter 2, "Horizontal Beam
        /// Position").
        /// </summary>
        public const int LineClocks = 227;

        /// <summary>
        /// Lines in a short PAL picture; a long one has one more (same manual, "Vertical Beam
        /// Position").
        /// </summary>
        public const int ShortFrameLines = 312;

        /// <summary>
        /// Last line of the PAL vertical blank (same manual, chapter 7, "Vertical Blanking
        /// Interrupt").
        /// </summary>
        public const int LastBlankLine = 25;

        // The line counter steps when the horizontal counter reaches 2, not 0 (not in the Commodore
        // manuals; seen by reading VHPOSR over the end of a line).
        internal const int LineStepsAt = 2;

        /// <summary>
        /// Colour clock on the line, 0 to 226. The processor reads the next one in VHPOSR.
        /// </summary>
        public int Horizontal { get; internal set; }

        /// <summary>
        /// Line of the picture.
        /// </summary>
        public int Line { get; internal set; }

        /// <summary>
        /// True in a long picture (LOF, VPOSR bit 15).
        /// </summary>
        public bool LongFrame { get; internal set; }

        /// <summary>
        /// True while pictures take turns being long and short (BPLCON0 bit 2).
        /// </summary>
        public bool Interlace { get; internal set; }

        /// <summary>
        /// True in the clock where the line number changed.
        /// </summary>
        public bool LineStarted { get; private set; }

        /// <summary>
        /// True in the clock where a new picture began.
        /// </summary>
        public bool FrameStarted { get; private set; }

        // What the counters will hold on the next clock.
        internal int NextClock => Horizontal + 1 >= LineClocks ? 0 : Horizontal + 1;

        internal int LineOfNextClock => NextClock != LineStepsAt ? Line : Line + 1 > LastLine ? 0 : Line + 1;

        // The number of the last line of this picture: 312 in a long one, 311 in a short one.
        internal int LastLine => ShortFrameLines - 1 + (LongFrame ? 1 : 0);

        internal void Reset()
        {
            Horizontal = 0;
            Line = 0;
            // ASSUMPTION: no Commodore document gives LOF after a reset. Long gives 49.92 pictures a second.
            LongFrame = true;
            Interlace = false;
            LineStarted = false;
            FrameStarted = false;
        }

        internal void Advance()
        {
            LineStarted = false;
            FrameStarted = false;
            Horizontal = NextClock;
            if (Horizontal != LineStepsAt) return;

            LineStarted = true;
            Line++;
            if (Line <= LastLine) return;
            Line = 0;
            FrameStarted = true;
            if (Interlace) LongFrame = !LongFrame;
        }
    }
}
