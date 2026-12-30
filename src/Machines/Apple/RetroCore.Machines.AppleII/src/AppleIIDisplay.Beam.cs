//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.AppleII
{
    // The beam: which byte of RAM the display logic reads in each cycle, and the picture made from them as
    // the beam goes, so that a program that changes a switch or the RAM in the middle of a picture changes
    // the rest of it only.
    // Sources: Apple IIe Technical Reference Manual, pages 174 to 179 (the counters and the addresses);
    // J. Sather, "Understanding the Apple II" (1983), chapter 5 (what is read while the screen is blank)
    // and chapter 8 (the colour burst).
    public sealed partial class AppleIIDisplay
    {
        // The first 25 cycles of a line are blank (page 174).
        private const int FirstShownCycle = AppleIIClock.CyclesPerLine - TextCols;

        private const int CyclesPerPicture = AppleIIClock.CyclesPerLine * AppleIIClock.LinesPerPicture;

        // The vertical counter has eight bits below its top one. After 256 lines it starts again from 250,
        // for the six lines that are left.
        private const int CounterLines = 256;
        private const int CounterRestart = 250;

        // The last four rows of text, lines 160 to 191: counter bits V4 and V2.
        private const int TextRowsOfMixedMode = 0xA0;

        // The colour burst comes after the horizontal sync pulse, before the first dot of the line.
        private const int BurstCycle = 13;

        // The kinds of cell.
        private const byte WideDots = 0;        // seven dots, two positions each
        private const byte NarrowDots = 1;      // fourteen dots
        private const byte Block = 2;           // low resolution: a colour

        // What the line under the beam is made of, a cell to each of the 40 columns.
        private readonly byte[] _cellKind = new byte[TextCols];
        private readonly ushort[] _cellBits = new ushort[TextCols];     // the left dot in bit 0, or the colour
        private readonly bool[] _cellDelayed = new bool[TextCols];      // half a dot later

        // The picture that is being drawn. The one that is shown is the last whole one.
        private readonly uint[] _beamBuffer = new uint[ScreenWidth * ScreenHeight];

        private Func<long>? _cycles;
        private long _drawnTo;
        private bool _hasBurst;

        /// <summary>
        /// Gets or sets whether this is the first board of the Apple II, revision 0. It takes no notice of bit 7 in
        /// high resolution, so it has no blue and orange, and it sends the colour burst with text too, so text has
        /// coloured edges (Apple II Reference Manual, page 26).
        /// </summary>
        public bool IsRevision0 { get; set; }

        /// <summary>
        /// Sets where the display reads the time from: the CPU cycles since power-on. Line 0 starts at 0.
        /// </summary>
        /// <param name="cycles">Gives the number of the CPU cycle that is running.</param>
        public void SetCycleSource(Func<long> cycles) => _cycles = cycles;

        /// <summary>
        /// Draws up to the CPU cycle that is running, this one included: the display reads RAM in the first half
        /// of a cycle and the CPU has the second. Called before anything the picture is made of changes.
        /// </summary>
        public void CatchUp()
        {
            if (_cycles != null) DrawTo(_cycles() + 1);
        }

        /// <summary>
        /// The byte the display logic reads from RAM in the CPU cycle that is running. It stays on the data bus
        /// when nothing answers the CPU, so a read of such an address gives this byte ("Understanding the Apple
        /// II", chapter 5, "Reading Video Data From a Program"; the same for the //e in "Understanding the Apple
        /// IIe", chapter 5).
        /// </summary>
        /// <returns>The byte.</returns>
        public byte ByteOnTheBus()
        {
            if (_cycles == null) return 0;
            int cycle = (int)(_cycles() % CyclesPerPicture);
            return _memory.MainRam[ScannedAddress(cycle / AppleIIClock.CyclesPerLine, cycle % AppleIIClock.CyclesPerLine)];
        }

        private void DrawTo(long cycle)
        {
            if (cycle < _drawnTo) _drawnTo = 0;    // the power was off
            while (_drawnTo < cycle)
            {
                int inPicture = (int)(_drawnTo % CyclesPerPicture);
                int line = inPicture / AppleIIClock.CyclesPerLine;
                int from = inPicture % AppleIIClock.CyclesPerLine;
                int to = (int)Math.Min(AppleIIClock.CyclesPerLine, from + cycle - _drawnTo);
                DrawPartOfLine(line, from, to);
                _drawnTo += to - from;
            }
        }

        private void DrawPartOfLine(int line, int from, int to)
        {
            if (line == 0 && from == 0) FlashText();
            if (line < ScreenHeight)
            {
                if (from <= BurstCycle && to > BurstCycle) _hasBurst = IsRevision0 || !_softSwitches.TextMode;
                for (int cycle = Math.Max(from, FirstShownCycle); cycle < to; cycle++)
                {
                    ReadCell(line, cycle - FirstShownCycle, ScannedAddress(line, cycle));
                }
                if (to == AppleIIClock.CyclesPerLine) DrawLine(_beamBuffer.AsSpan(line * ScreenWidth, ScreenWidth));
            }
            if (line == AppleIIClock.LinesPerPicture - 1 && to == AppleIIClock.CyclesPerLine) ShowPicture();
        }

        // Whether the line shows text. The switch over to the four rows of text in mixed mode comes a cycle
        // after the line begins, so the first cycle still has the mode of the line before.
        private bool ShowsText(int counter)
            => _softSwitches.TextMode || (_softSwitches.MixedMode && (counter & TextRowsOfMixedMode) == TextRowsOfMixedMode);

        private static int LineCounter(int line) => line < CounterLines ? line : line - CounterLines + CounterRestart;

        // The address the display logic reads in a cycle (pages 176 to 178). In the blank cycles the counters
        // go on: the first two cycles of a line count 0.
        private int ScannedAddress(int line, int cycle)
        {
            int counter = LineCounter(line);
            int horizontal = cycle == 0 ? 0 : cycle - 1;
            int group = counter >> 6;       // V4 and V3: which third of the screen, 3 in the blank lines
            int low = ((group * TextCols) + horizontal - (FirstShownCycle - 1)) & 0x7F;
            int row = ((counter >> 3) & 7) << 7;

            int modeCounter = cycle == 0 ? LineCounter(line == 0 ? AppleIIClock.LinesPerPicture - 1 : line - 1) : counter;
            if (_softSwitches.HiRes && !ShowsText(modeCounter))
            {
                return (Page2 ? 0x4000 : 0x2000) + ((counter & 7) << 10) + row + low;
            }

            // On a ][ the blanking signal stands on address line 12, to refresh the smaller RAM chips.
            int blank = cycle < FirstShownCycle && !_softSwitches.IIeMemoryManagement ? 0x1000 : 0;
            return blank + (Page2 ? 0x0800 : 0x0400) + row + low;
        }

        // Takes in one byte, or with 80 columns one of each memory, as the dots it stands for.
        private void ReadCell(int line, int col, int address)
        {
            byte main = _memory.MainRam[address];
            _cellDelayed[col] = false;
            if (ShowsText(line))
            {
                int dots = GlyphDots(main, line & 7);
                if (_softSwitches.Col80)
                {
                    _cellKind[col] = NarrowDots;
                    _cellBits[col] = (ushort)(GlyphDots(_memory.AuxRam[address], line & 7) | (dots << DotsPerByte));
                    return;
                }
                _cellKind[col] = WideDots;
                _cellBits[col] = (ushort)dots;
            }
            else if (!_softSwitches.HiRes)
            {
                // The low half of a byte is the upper block.
                _cellKind[col] = Block;
                _cellBits[col] = (ushort)((line & BlockHeight) == 0 ? main & 0x0F : main >> 4);
            }
            else if (_softSwitches.Col80 && _softSwitches.DoubleHighRes)
            {
                _cellKind[col] = NarrowDots;
                _cellBits[col] = (ushort)((_memory.AuxRam[address] & 0x7F) | ((main & 0x7F) << DotsPerByte));
            }
            else
            {
                _cellKind[col] = WideDots;
                _cellBits[col] = (ushort)(main & 0x7F);
                _cellDelayed[col] = (main & HighBit) != 0 && !IsRevision0;
            }
        }

        // The picture is whole.
        private void ShowPicture()
        {
            Array.Copy(_beamBuffer, _displayBuffer, _beamBuffer.Length);
            string mode = CurrentMode();
            _capabilities.VideoMode = mode;
            _displayStats.VideoMode = mode;
            _hasNewFrame = true;
            // TODO: RecordFrameRendered — chip extends ChipBase directly, needs Path C tracker (see Chips.Sun/TODO.md)
            _displayStats.FrameCount++;
        }

        private string CurrentMode()
        {
            if (_softSwitches.TextMode) return _softSwitches.Col80 ? Text80Mode : Text40Mode;
            if (!_softSwitches.HiRes) return LowResMode;
            return _softSwitches.Col80 && _softSwitches.DoubleHighRes ? DoubleHighResMode : HighResMode;
        }
    }
}
