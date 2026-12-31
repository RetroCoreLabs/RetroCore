//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Agnus
{
    /// <summary>
    /// Where the video beam is, and how long a line and a picture are. Agnus moves it; the picture side reads
    /// it, as a monitor follows the sync signals.
    /// </summary>
    /// <remarks>
    /// On the enhanced chips the lengths and the vertical blank can be set by a program. The sync and
    /// composite blank registers only shape the signals for a monitor and are not built. Sources: Amiga Hardware
    /// Reference Manual, chapters 2 and 7 and appendix C; AA chip set specification.
    /// </remarks>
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

        // The same two numbers of an NTSC picture. Its short lines are as long as those of PAL.
        private const int NtscShortFrameLines = 262;
        private const int NtscLastBlankLine = 20;

        // BEAMCON0 (manual, appendix C, "New BEAMCON0 Register").
        private const int FixedLimitsOff = 0x4000;
        private const int ProgrammedBlank = 0x1000;
        private const int NoLongLines = 0x0800;
        private const int ProgrammedLengths = 0x0080;
        private const int Pal = 0x0020;

        // The line counter has 11 bits on the enhanced chips.
        private const int LineBits = 0x7FF;

        // The line counter steps when the horizontal counter reaches 2, not 0 (not in the Commodore
        // manuals; seen by reading VHPOSR over the end of a line).
        internal const int LineStepsAt = 2;

        private int _control;
        private int _lineTotal;
        private int _frameTotal;
        private int _blankStart;
        private int _blankStop;

        // The highest count of the line that runs now, long lines included.
        private int _lastClock;

        /// <summary>
        /// Colour clock on the line. The processor reads the next one in VHPOSR.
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
        /// True on a line with one colour clock more, as every second line of NTSC (LOL, VPOSR bit 7).
        /// </summary>
        public bool LongLine { get; private set; }

        /// <summary>
        /// True while pictures take turns being long and short (BPLCON0 bit 2).
        /// </summary>
        public bool Interlace { get; internal set; }

        /// <summary>
        /// True while the sync signals must come from outside (BPLCON0 bit 1). Nothing gives them here, so the
        /// beam goes to the end of its line and waits there.
        /// </summary>
        public bool SyncFromOutside { get; internal set; }

        /// <summary>
        /// True in the clock where the line number changed.
        /// </summary>
        public bool LineStarted { get; private set; }

        /// <summary>
        /// True in the clock where a new picture began.
        /// </summary>
        public bool FrameStarted { get; private set; }

        /// <summary>
        /// True on the lines of the vertical blank.
        /// </summary>
        public bool InBlank { get; private set; }

        // Colour clocks in a line that is not a long one.
        internal int ShortLineClocks { get; private set; }

        // Colour clocks in the line before this one: the picture side draws the end of a line in the first
        // counts of the next.
        internal int ClocksOfLineBefore { get; private set; }

        internal int LinesOfShortFrame { get; private set; }

        // The line on which the vertical blank ends. Sprites fetch their first control words on it.
        internal int BlankStopLine { get; private set; }

        // The line after the last one of the picture that is shown. A blank that starts on the last line of the
        // picture has the first full blank line after it, so that last line still counts as shown, as in PAL.
        internal int ShownLinesEnd
        {
            get
            {
                bool early = (_control & ProgrammedBlank) != 0 && _blankStart > BlankStopLine && _blankStart < LinesOfShortFrame - 1;
                return early ? _blankStart : LinesOfShortFrame;
            }
        }

        // The fixed first and last count of a bitplane fetch do not hold.
        internal bool WithoutFetchLimits { get; private set; }

        // The last line of the picture does not close the display window by itself.
        internal bool WithoutLineLimit { get; private set; }

        // At the end of the line, waiting for a sync signal that does not come. That it waits at count 0 is not
        // in the Commodore manuals; Kickstart only looks whether the count stays the same.
        internal bool Waits => SyncFromOutside && Horizontal == 0;

        // What the counters will hold on the next clock.
        internal int NextClock => Waits || Horizontal >= _lastClock ? 0 : Horizontal + 1;

        internal int LineOfNextClock => NextClock != LineStepsAt ? Line : Line + 1 > LastLine ? 0 : Line + 1;

        // The number of the last line of this picture, in PAL 312 in a long one and 311 in a short one.
        internal int LastLine => LinesOfShortFrame - 1 + (LongFrame ? 1 : 0);

        internal void Reset()
        {
            Horizontal = 0;
            Line = 0;
            // ASSUMPTION: no Commodore document gives LOF after a reset. Long gives 49.92 pictures a second.
            LongFrame = true;
            LongLine = false;
            Interlace = false;
            SyncFromOutside = false;
            LineStarted = false;
            FrameStarted = false;
            InBlank = true;
            _control = Pal;
            // ASSUMPTION: no document gives the other registers after a reset. These are the PAL lengths and a
            // blank that no line meets.
            _lineTotal = LineClocks - 1;
            _frameTotal = ShortFrameLines - 1;
            _blankStart = LineBits;
            _blankStop = LineBits;
            ChooseLengths();
            ClocksOfLineBefore = ShortLineClocks;
        }

        // Only the enhanced chips have these registers. True when it was one of them.
        internal bool WriteRegister(int offset, ushort value)
        {
            switch (offset)
            {
                case AmigaRegister.HTOTAL: _lineTotal = value & 0xFF; break;
                case AmigaRegister.VTOTAL: _frameTotal = value & LineBits; break;
                case AmigaRegister.VBSTRT: _blankStart = value & LineBits; break;
                case AmigaRegister.VBSTOP: _blankStop = value & LineBits; break;
                case AmigaRegister.BEAMCON0: _control = value; break;
                default: return false;
            }
            ChooseLengths();
            return true;
        }

        // What the chip holds for one of the registers above, which no program can read. True when it is one.
        internal bool PeekRegister(int offset, out uint value)
        {
            switch (offset)
            {
                case AmigaRegister.HTOTAL: value = (uint)_lineTotal; return true;
                case AmigaRegister.VTOTAL: value = (uint)_frameTotal; return true;
                case AmigaRegister.VBSTRT: value = (uint)_blankStart; return true;
                case AmigaRegister.VBSTOP: value = (uint)_blankStop; return true;
                case AmigaRegister.BEAMCON0: value = (uint)_control; return true;
                default: value = 0; return false;
            }
        }

        internal void Advance()
        {
            LineStarted = false;
            FrameStarted = false;
            if (Horizontal >= _lastClock && !Waits) ClocksOfLineBefore = _lastClock + 1;
            Horizontal = NextClock;
            if (Horizontal != LineStepsAt) return;

            LineStarted = true;
            StepLongLine();
            StepBlank();
            Line++;
            if (Line <= LastLine) return;
            Line = 0;
            FrameStarted = true;
            if ((_control & ProgrammedBlank) == 0) InBlank = true;
            if (Interlace) LongFrame = !LongFrame;
        }

        private void ChooseLengths()
        {
            bool programmed = (_control & ProgrammedLengths) != 0;
            bool pal = (_control & Pal) != 0;
            ShortLineClocks = programmed ? _lineTotal + 1 : LineClocks;
            LinesOfShortFrame = programmed ? _frameTotal + 1 : pal ? ShortFrameLines : NtscShortFrameLines;
            BlankStopLine = (_control & ProgrammedBlank) != 0 ? _blankStop : pal ? LastBlankLine : NtscLastBlankLine;
            WithoutFetchLimits = (_control & (FixedLimitsOff | ProgrammedLengths)) != 0;
            WithoutLineLimit = (_control & (FixedLimitsOff | ProgrammedLengths | ProgrammedBlank)) != 0;
            _lastClock = ShortLineClocks - 1 + (LongLine ? 1 : 0);
        }

        // Without the PAL bit every second line is a long one, also when the lengths are programmed.
        private void StepLongLine()
        {
            LongLine = !LongLine && (_control & (Pal | NoLongLines)) == 0;
            _lastClock = ShortLineClocks - 1 + (LongLine ? 1 : 0);
        }

        // The blank is a switch, set and reset at the end of the line that a register names (not in the Commodore
        // manuals). Line is still the one that ends here.
        private void StepBlank()
        {
            if (Line == BlankStopLine) InBlank = false;
            else if (Line == _blankStart && (_control & ProgrammedBlank) != 0) InBlank = true;
        }
    }
}
