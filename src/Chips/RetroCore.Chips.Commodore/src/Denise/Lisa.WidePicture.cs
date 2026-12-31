//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Commodore.Denise
{
    // Rows with dots of 35 ns. They have a buffer of their own, so that the other pictures cost no more than before.
    public sealed partial class Lisa
    {
        /// <summary>
        /// Width of a PAL picture that has a line in super high resolution, border included.
        /// </summary>
        public const int WidePictureWidth = PictureWidth * 2;

        private uint[] _wide = Array.Empty<uint>();

        // The rows that are in _wide and not in _drawing. An interlaced picture keeps the rows of its other half.
        private bool[] _wideRows = Array.Empty<bool>();

        // What the host gets, one buffer for each width.
        private uint[]? _narrowPicture;
        private uint[]? _widePicture;

        private bool _rowIsWide;
        private int _currentRow;

        // Bits 7 to 0 of HBSTRT and HBSTOP.
        private int _blankStart;
        private int _blankStop;

        // EXTBLKEN: the blank comes from the two registers. BPLCON3 only counts with ECSENA of BPLCON0.
        private bool HasOwnBlank => (_control0 & BorderBitsOn) != 0 && (_control3 & BlankFromRegisters) != 0;

        // The registers are compared with the counter that DotOf gives, whose dots are DotOffset later (not in the
        // Commodore documents). The steps finer than a colour clock are left out.
        private protected override int RowStartClock => HasOwnBlank ? _blankStop + (DotOffset / 2) : base.RowStartClock;

        private protected override int RowEndClock => HasOwnBlank ? _blankStart + (DotOffset / 2) : base.RowEndClock;

        private protected override void PictureChanged()
        {
            _wide = new uint[_drawing.Length * 2];
            _wideRows = new bool[_shape.Height];
            _narrowPicture = null;
            _widePicture = null;
        }

        private protected override void RowStarts(int row)
        {
            _currentRow = row;
            _rowIsWide = _dotShift == 0;
            _wideRows[row] = _rowIsWide;
        }

        // Super high resolution begins in the middle of a row: what is drawn already goes along.
        private void WidenRow()
        {
            if (_rowIsWide) return;
            _rowIsWide = true;
            if (_currentRow >= _wideRows.Length) return;
            _wideRows[_currentRow] = true;
            DoubleDots(_currentRow, _wide);
        }

        private protected override void RowIsDoubled(int row)
        {
            _wideRows[row + 1] = _wideRows[row];
            if (_wideRows[row]) Array.Copy(_wide, row * _shape.Width * 2, _wide, (row + 1) * _shape.Width * 2, _shape.Width * 2);
        }

        private void PutDot(int target, uint first, uint second)
        {
            if (!_rowIsWide)
            {
                _drawing[target] = first;
                return;
            }
            _wide[target << 1] = first;
            _wide[(target << 1) + 1] = second;
        }

        private void DoubleDots(int row, uint[] into)
        {
            int from = row * _shape.Width;
            int to = from * 2;
            for (int i = 0; i < _shape.Width; i++)
            {
                into[to++] = _drawing[from + i];
                into[to++] = _drawing[from + i];
            }
        }

        private protected override void HandOver()
        {
            bool wide = Array.IndexOf(_wideRows, true) >= 0;
            if (wide) Framebuffer = _widePicture ??= new uint[_wide.Length];
            else Framebuffer = _narrowPicture ??= new uint[_drawing.Length];
            TellSize(halfDots: wide);
            if (!wide)
            {
                base.HandOver();
                return;
            }
            int width = _shape.Width * 2;
            for (int row = 0; row < _shape.Height; row++)
            {
                if (_wideRows[row]) Array.Copy(_wide, row * width, Framebuffer, row * width, width);
                else DoubleDots(row, Framebuffer);
            }
        }
    }
}
