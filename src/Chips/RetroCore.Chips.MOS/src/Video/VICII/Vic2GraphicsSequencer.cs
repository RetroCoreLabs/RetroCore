//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The graphics sequencer: a shift register of eight bits that turns the bytes of the graphics reads into dots
    /// ([B] 3.7.3).
    /// </summary>
    internal sealed class Vic2GraphicsSequencer
    {
        // The shift register, the pointer data that belong to its bits, and the pair of bits a wide dot shows.
        private int _shift;
        private int _pointer;
        private int _held;
        private bool _secondOfPair;

        // The read of the last clock, and that of the clock before, which is shown next: a byte is seen about 12 dots after
        // its read ([B] 3.6.1).
        private Column _read;
        private Column _next;

        // XSCROLL is taken over with each column. For the columns behind the last one it waits; that is [no document].
        private int _scrollX;
        private int _scrollXWritten;

        private Vic2GraphicsMode _mode;
        private Vic2GraphicsMode _modeShown;
        private Vic2GraphicsMode _modeShownBefore;

        private const int MulticolourCell = 0x800;

        /// <summary>
        /// True for the 8562 and 8565.
        /// </summary>
        internal bool IsLaterChip { get; set; }

        /// <summary>
        /// The bits left in the shift register.
        /// </summary>
        internal int ShiftRegister => _shift;

        /// <summary>
        /// The dots of the last cell that count as foreground for priority and collisions ([B] 3.8.2).
        /// </summary>
        internal ulong ForegroundDots { get; private set; }

        /// <summary>
        /// Empties the shift register.
        /// </summary>
        internal void Reset()
        {
            _shift = 0;
            _pointer = 0;
            _held = 0;
            _secondOfPair = false;
            _read = default;
            _next = default;
            _scrollX = _scrollXWritten;
            _modeShown = _mode;
            _modeShownBefore = _mode;
            ForegroundDots = 0;
        }

        /// <summary>
        /// The program writes $D011 or $D016.
        /// </summary>
        /// <param name="mode">
        /// ECM, BMM and MCM.
        /// </param>
        internal void SetMode(Vic2GraphicsMode mode)
        {
            _mode = mode;
        }

        /// <summary>
        /// The program writes $D016.
        /// </summary>
        /// <param name="scrollX">
        /// XSCROLL.
        /// </param>
        internal void SetScroll(int scrollX)
        {
            _scrollXWritten = scrollX;
        }

        /// <summary>
        /// A graphics read is done.
        /// </summary>
        /// <param name="bits">
        /// The byte read.
        /// </param>
        /// <param name="pointer">
        /// The pointer data of the column, 12 bits; 0 in idle state ([B] 3.7.3.9).
        /// </param>
        internal void Read(int bits, int pointer)
        {
            _read = new Column((byte)bits, (ushort)pointer);
        }

        /// <summary>
        /// Shows the next eight dots.
        /// </summary>
        /// <param name="shutOff">
        /// The vertical border flip-flop is set: no data come in, and the last background colour stays ([B] 3.7.3, 3.9).
        /// </param>
        /// <returns>
        /// The cell.
        /// </returns>
        internal ulong NextCell(bool shutOff)
        {
            Column column = _next;
            _next = _read;
            _read = default;

            ulong cell;
            if (_mode == _modeShown && _modeShown == _modeShownBefore)
            {
                cell = CellInOneMode(column, shutOff);
            }
            else
            {
                cell = CellWithModeChange(column, shutOff);
                _modeShownBefore = _modeShown;
                _modeShown = _mode;
            }
            if (_next.IsValid)
            {
                _scrollX = _scrollXWritten;
            }
            return cell;
        }

        private ulong CellInOneMode(Column column, bool shutOff)
        {
            if (_scrollX == 0)
            {
                Load(column, shutOff);
                ulong whole = Shift(Vic2Dots.InCell, _mode, _mode, out ulong wholeForeground);
                ForegroundDots = wholeForeground;
                return whole;
            }
            int scroll = _scrollX;
            ulong before = Vic2Dots.Before(scroll);
            ulong left = Shift(scroll, _mode, _mode, out ulong leftForeground);
            Load(column, shutOff);
            ulong right = Shift(Vic2Dots.InCell - scroll, _mode, _mode, out ulong rightForeground);
            ForegroundDots = (leftForeground & before) | (rightForeground << (scroll * 8));
            return (left & before) | (right << (scroll * 8));
        }

        // A mode bit has just been written: dot by dot, because each bit is seen at a dot of its own.
        private ulong CellWithModeChange(Column column, bool shutOff)
        {
            ulong cell = 0;
            ulong foreground = 0;
            for (int dot = 0; dot < Vic2Dots.InCell; dot++)
            {
                if (dot == _scrollX)
                {
                    Load(column, shutOff);
                }
                ulong one = Shift(1, ModeAtDot(dot), PairModeAtDot(dot), out ulong oneForeground);
                cell |= (one & 0xFF) << (dot * 8);
                foreground |= (oneForeground & 0xFF) << (dot * 8);
            }
            ForegroundDots = foreground;
            return cell;
        }

        // Which mode chooses the colours at a dot of the cell of the clock with the write. The dots were read off pictures of
        // real chips ([T] videomode, modesplit); they can differ with the chip and its temperature.
        // MCM, all chips:   on at dot 4, off at dot 4; 6567 and 6569 with ECM at dot 5.
        // 6567 and 6569:    ECM and BMM on at dot 4. BMM off at dot 6, or 5 with ECM or MCM. ECM off at dot 6.
        // 8562 and 8565:    in the cell after it, ECM and BMM on at dot 0, off at dot 1.
        private Vic2GraphicsMode ModeAtDot(int dot)
        {
            Vic2GraphicsMode mode = _modeShown;
            Vic2GraphicsMode on = _mode & ~_modeShown;
            Vic2GraphicsMode off = _modeShown & ~_mode;
            bool ecm = (_mode & Vic2GraphicsMode.Ecm) != 0;
            if (dot >= 4)
            {
                mode |= on & Vic2GraphicsMode.Mcm;
            }
            if (dot >= (ecm && !IsLaterChip ? 5 : 4))
            {
                mode &= ~(off & Vic2GraphicsMode.Mcm);
            }
            if (IsLaterChip)
            {
                const Vic2GraphicsMode Late = Vic2GraphicsMode.Ecm | Vic2GraphicsMode.Bmm;
                Vic2GraphicsMode leaving = _modeShownBefore & ~_modeShown & Late;
                return dot == 0 ? mode | leaving : mode;
            }
            if (dot >= 4)
            {
                mode |= on;
            }
            if (dot >= ((mode & (Vic2GraphicsMode.Ecm | Vic2GraphicsMode.Mcm)) != 0 ? 5 : 6))
            {
                mode &= ~(off & Vic2GraphicsMode.Bmm);
            }
            if (dot >= 6)
            {
                mode &= ~(off & Vic2GraphicsMode.Ecm);
            }
            return mode;
        }

        // Which mode decides whether the shift register gives its bits in pairs. MCM works on it from dot 7 on; in a 6567 or 6569
        // MCM that goes off with ECM set works one dot later still ([T] videomode, modesplit). BMM works at the same dot as on the
        // colours [no document].
        private Vic2GraphicsMode PairModeAtDot(int dot)
        {
            const Vic2GraphicsMode Mcm = Vic2GraphicsMode.Mcm;
            Vic2GraphicsMode mcm = (dot == 7 ? _mode : _modeShown) & Mcm;
            if (!IsLaterChip && (_mode & Vic2GraphicsMode.Ecm) != 0)
            {
                mcm |= _modeShown & Mcm;
            }
            return mcm | (ModeAtDot(dot) & ~Mcm);
        }

        // The register is loaded in every cell. After the last column there is nothing to load: a wide pair that begins
        // with the last dot of that column is cut off there ([T] vicii_timing), and the last background colour stays ([B] 3.7.3).
        private void Load(Column column, bool shutOff)
        {
            _secondOfPair = false;
            if (shutOff || !column.IsValid)
            {
                _shift = 0;
                return;
            }
            _shift = column.Bits;
            _pointer = column.Pointer;
        }

        // Shifts out a number of dots in one mode. The dots after that number in the result mean nothing.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ulong Shift(int count, Vic2GraphicsMode mode, Vic2GraphicsMode pairMode, out ulong foreground)
        {
            ulong high;
            ulong low;
            if (GivesPairs(pairMode))
            {
                if (_secondOfPair)
                {
                    byte rest = (byte)(_shift << 1);
                    high = (Vic2Dots.PairHigh(rest) << 8) | ((_held & 2) != 0 ? 0xFFUL : 0);
                    low = (Vic2Dots.PairLow(rest) << 8) | ((_held & 1) != 0 ? 0xFFUL : 0);
                }
                else
                {
                    high = Vic2Dots.PairHigh((byte)_shift);
                    low = Vic2Dots.PairLow((byte)_shift);
                }
                _secondOfPair ^= (count & 1) != 0;
            }
            else
            {
                high = Vic2Dots.Single((byte)_shift);
                low = 0;
                // "1" stands for "10". Without MCM the flip-flop that counts the pairs is held: a dot that follows a change to MCM
                // is the second of a pair ([T] modesplit). In a character with single dots it goes on counting [no document].
                _secondOfPair = (pairMode & Vic2GraphicsMode.Mcm) == 0 || (_secondOfPair ^ ((count & 1) != 0));
            }
            int last = (count - 1) * 8;
            _held = ((int)(high >> last) & 2) | ((int)(low >> last) & 1);
            _shift = (_shift << count) & 0xFF;
            foreground = high;

            ColoursOf(mode, out uint c00, out uint c01, out uint c10, out uint c11);
            return Vic2Dots.Fill(c00)
                ^ (low & Vic2Dots.Fill(c00 ^ c01))
                ^ (high & Vic2Dots.Fill(c00 ^ c10))
                ^ (high & low & Vic2Dots.Fill(c00 ^ c01 ^ c10 ^ c11));
        }

        // Pairs come in multicolour bitmaps, and in multicolour text for the characters with bit 11 of the pointer data set
        // ([B] 3.7.3.2, 3.7.3.4).
        private bool GivesPairs(Vic2GraphicsMode mode)
        {
            return (mode & Vic2GraphicsMode.Mcm) != 0 && ((mode & Vic2GraphicsMode.Bmm) != 0 || (_pointer & MulticolourCell) != 0);
        }

        // The colours of the bit pairs, or of "0" and "1" as 00 and 11 ([B] 3.7.3.1 to 3.7.3.8).
        private void ColoursOf(Vic2GraphicsMode mode, out uint c00, out uint c01, out uint c10, out uint c11)
        {
            const uint Background = (uint)Vic2Register.BGCOL0;
            uint pointer = (uint)_pointer;
            uint colour = pointer >> 8;
            switch (mode)
            {
                case Vic2GraphicsMode.Text:
                    c00 = Background;
                    c01 = Background;
                    c10 = colour;
                    c11 = colour;
                    break;
                case Vic2GraphicsMode.Mcm:
                    c00 = Background;
                    c01 = Background + 1;
                    c11 = colour & 7;
                    c10 = (pointer & MulticolourCell) != 0 ? Background + 2 : c11;
                    break;
                case Vic2GraphicsMode.Bmm:
                    c00 = pointer & 0x0F;
                    c01 = c00;
                    c10 = (pointer >> 4) & 0x0F;
                    c11 = c10;
                    break;
                case Vic2GraphicsMode.Bmm | Vic2GraphicsMode.Mcm:
                    c00 = Background;
                    c01 = (pointer >> 4) & 0x0F;
                    c10 = pointer & 0x0F;
                    c11 = colour;
                    break;
                case Vic2GraphicsMode.Ecm:
                    c00 = Background + ((pointer >> 6) & 3);
                    c01 = c00;
                    c10 = colour;
                    c11 = colour;
                    break;
                default:
                    // The invalid modes are black, but they still have foreground ([B] 3.7.3.6 to 3.7.3.8).
                    c00 = 0;
                    c01 = 0;
                    c10 = 0;
                    c11 = 0;
                    break;
            }
        }

        // One graphics read with the pointer data that go with it.
        private readonly struct Column
        {
            internal readonly byte Bits;
            internal readonly bool IsValid;
            internal readonly ushort Pointer;

            internal Column(byte bits, ushort pointer)
            {
                Bits = bits;
                Pointer = pointer;
                IsValid = true;
            }
        }
    }
}
