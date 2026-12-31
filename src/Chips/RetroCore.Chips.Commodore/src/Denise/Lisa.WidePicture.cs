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
        /// Width of a picture that has a line in super high resolution, border included.
        /// </summary>
        public const int WidePictureWidth = PictureWidth * 2;

        private readonly uint[] _wide = new uint[WidePictureWidth * PictureHeight];

        // The rows that are in _wide and not in _drawing. An interlaced picture keeps the rows of its other half.
        private readonly bool[] _wideRows = new bool[PictureHeight];

        // What the host gets, one buffer for each width.
        private uint[]? _narrowPicture;
        private uint[]? _widePicture;

        private bool _rowIsWide;
        private int _currentRow;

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
            _wideRows[_currentRow] = true;
            DoubleDots(_currentRow, _wide);
        }

        private protected override void RowIsDoubled(int row)
        {
            _wideRows[row + 1] = _wideRows[row];
            if (_wideRows[row]) Array.Copy(_wide, row * WidePictureWidth, _wide, (row + 1) * WidePictureWidth, WidePictureWidth);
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
            int from = row * PictureWidth;
            int to = row * WidePictureWidth;
            for (int i = 0; i < PictureWidth; i++)
            {
                into[to++] = _drawing[from + i];
                into[to++] = _drawing[from + i];
            }
        }

        private protected override void HandOver()
        {
            bool wide = Array.IndexOf(_wideRows, true) >= 0;
            ShowWidth(wide);
            if (!wide)
            {
                base.HandOver();
                return;
            }
            for (int row = 0; row < PictureHeight; row++)
            {
                if (_wideRows[row]) Array.Copy(_wide, row * WidePictureWidth, Framebuffer!, row * WidePictureWidth, WidePictureWidth);
                else DoubleDots(row, Framebuffer!);
            }
        }

        // Dots of half the width: the host draws each row twice as high, so the picture keeps its shape.
        private void ShowWidth(bool wide)
        {
            if (wide == (_capabilities.Width == WidePictureWidth)) return;
            _narrowPicture ??= Framebuffer;
            Framebuffer = wide ? _widePicture ??= new uint[_wide.Length] : _narrowPicture;
            _capabilities.Width = wide ? WidePictureWidth : PictureWidth;
            _capabilities.YFactor = wide ? 2 : 1;
        }
    }
}
