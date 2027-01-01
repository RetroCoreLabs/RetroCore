//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The colour registers and the television behind the chip: turns cells into the dots of the picture.
    /// </summary>
    internal sealed class Vic2PictureOutput
    {
        private readonly Vic2Timing _timing;
        private readonly uint[] _dots;

        // Screen colour for each code of a dot (see Vic2Dots): 0-15 the colours, $20-$2E the colour registers.
        private readonly uint[] _colours = new uint[CodeMask + 1];
        private readonly uint[] _coloursAtWrite = new uint[CodeMask + 1];

        // Colour registers written in this clock, one bit each from $D020 up.
        private int _written;
        private int _line;
        private int _rowStart;
        private int _clocksInSync;

        // The picture begins in the cell of clock 13, eight dots before X 0 ([B] 3.6.3).
        private const int FirstCell = 12;
        private const int CodeMask = 0x3F;
        private const int FirstColourRegister = (int)Vic2Register.EXTCOL_ec;
        private const int LightGrey = 15;

        /// <summary>
        /// Makes the picture.
        /// </summary>
        /// <param name="timing">
        /// The size of frame and picture.
        /// </param>
        internal Vic2PictureOutput(Vic2Timing timing)
        {
            _timing = timing;
            _dots = new uint[timing.VisibleWidth * timing.VisibleHeight];
            Array.Fill(_colours, Vic2Palette.Colors[0]);
            Array.Fill(_dots, Vic2Palette.Colors[0]);
            Vic2Palette.Colors.CopyTo(_colours, 0);
            _colours.CopyTo(_coloursAtWrite, 0);
        }

        /// <summary>
        /// The dots of the picture, 0xAARRGGBB, row after row.
        /// </summary>
        internal uint[] Picture => _dots;

        /// <summary>
        /// The line the beam of the television is in, numbered as the lines of the chip.
        /// </summary>
        internal int Line => _line;

        /// <summary>
        /// True for the 8562 and 8565.
        /// </summary>
        internal bool IsLaterChip { get; set; }

        /// <summary>
        /// Puts the beam into line 0.
        /// </summary>
        internal void Reset()
        {
            _clocksInSync = 0;
            Seek(0);
        }

        /// <summary>
        /// The program writes a colour register.
        /// </summary>
        /// <param name="register">
        /// The register, $20 to $2E.
        /// </param>
        /// <param name="colour">
        /// The colour, 0 to 15.
        /// </param>
        internal void SetColour(int register, int colour)
        {
            _written |= 1 << (register - FirstColourRegister);
            _coloursAtWrite[register] = Vic2Palette.Colors[colour];
        }

        /// <summary>
        /// The beam goes to the next line. It starts at the top again by itself after a frame, as a television does when no
        /// sync pulse comes.
        /// </summary>
        internal void NextLine()
        {
            Seek(_line + 1 == _timing.Lines ? 0 : _line + 1);
        }

        /// <summary>
        /// Looks at the vertical sync pulse, once in each clock. A pulse shorter than a line is not taken: a program for the
        /// C128 that cuts these lines loses the sync ([T] c128/interlace).
        /// </summary>
        /// <param name="rasterLine">
        /// The line number of the chip.
        /// </param>
        internal void WatchSync(int rasterLine)
        {
            if (rasterLine != _timing.SyncLine)
            {
                _clocksInSync = 0;
                return;
            }
            _clocksInSync++;
            if (_clocksInSync == _timing.ClocksPerLine && _line != rasterLine)
            {
                Seek(rasterLine);
            }
        }

        /// <summary>
        /// Shows a cell. A colour register written in this clock is seen from the second dot of the cell on ([M] gives 8.5 dots
        /// from the start of the clock). In the later chips the first dot is then light grey ([M], [T] greydot).
        /// </summary>
        /// <param name="cell">
        /// The place of the cell in the line: the clock less 1.
        /// </param>
        /// <param name="codes">
        /// The dots.
        /// </param>
        internal void ShowCell(int cell, ulong codes)
        {
            int x = (cell - FirstCell) * Vic2Dots.InCell;
            bool visible = _rowStart >= 0 && (uint)x < (uint)_timing.VisibleWidth;
            if (_written != 0)
            {
                uint first = FirstDot((int)codes & CodeMask);
                TakeWrittenColours();
                if (visible)
                {
                    Put(x, codes);
                    _dots[_rowStart + x] = first;
                }
                return;
            }
            if (visible)
            {
                Put(x, codes);
            }
        }

        private void Put(int x, ulong codes)
        {
            Span<uint> dots = _dots.AsSpan(_rowStart + x, Vic2Dots.InCell);
            uint[] colours = _colours;
            dots[0] = colours[(int)codes & CodeMask];
            dots[1] = colours[(int)(codes >> 8) & CodeMask];
            dots[2] = colours[(int)(codes >> 16) & CodeMask];
            dots[3] = colours[(int)(codes >> 24) & CodeMask];
            dots[4] = colours[(int)(codes >> 32) & CodeMask];
            dots[5] = colours[(int)(codes >> 40) & CodeMask];
            dots[6] = colours[(int)(codes >> 48) & CodeMask];
            dots[7] = colours[(int)(codes >> 56) & CodeMask];
        }

        private uint FirstDot(int code)
        {
            bool justWritten = code >= FirstColourRegister && (_written & (1 << (code - FirstColourRegister))) != 0;
            return justWritten && IsLaterChip ? Vic2Palette.Colors[LightGrey] : _colours[code];
        }

        private void TakeWrittenColours()
        {
            for (int register = FirstColourRegister; _written != 0; register++)
            {
                if ((_written & 1) != 0)
                {
                    _colours[register] = _coloursAtWrite[register];
                }
                _written >>= 1;
            }
        }

        private void Seek(int line)
        {
            _line = line;
            int row = line - _timing.FirstVisibleLine;
            _rowStart = (uint)row < (uint)_timing.VisibleHeight ? row * _timing.VisibleWidth : -1;
        }
    }
}
