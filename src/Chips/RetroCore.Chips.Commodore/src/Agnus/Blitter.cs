//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Agnus
{
    // The blitter: combines up to three blocks of memory into a fourth, fills areas and draws lines.
    // Amiga Hardware Reference Manual, chapter 6. One Advance is one colour clock that nobody above
    // the blitter has taken. Rules marked (*) are not in the Commodore manuals.
    internal sealed class Blitter
    {
        private enum Cycle
        {
            Idle,
            Start1,
            Start2,
            FetchA,
            FetchB,
            FetchC,
            Fourth,
            LastPause,
            LastWrite,
            LineSlope,
            LineFetch,
            LineStep,
            LineWrite
        }

        private readonly ChipMemory _memory;
        private readonly bool _enhanced;

        private ushort _control0;
        private ushort _control1;
        private ushort _firstMask;
        private ushort _lastMask;
        private uint _pointerA;
        private uint _pointerB;
        private uint _pointerC;
        private uint _pointerD;
        private short _moduloA;
        private short _moduloB;
        private short _moduloC;
        private short _moduloD;
        private ushort _dataA;
        private ushort _dataB;
        private ushort _dataC;

        private Cycle _cycle;
        private bool _justWritten;
        private int _width;
        private int _nextHeight;
        private int _rowsLeft;
        private int _column;
        private ushort _previousA;
        private ushort _previousB;
        private ushort _shiftedB;
        private bool _fillState;

        // The finished word waiting for its write, which comes during the next word.
        private bool _resultWaiting;
        private uint _resultAddress;
        private ushort _result;

        private bool _lineDraws;
        private bool _lineRowHasDot;
        private bool _lineSignBefore;

        // Raised when a blit is over: Agnus's INT3 pin.
        public event BlitterFinished? OnFinished;

        public Blitter(ChipMemory memory, bool enhanced)
        {
            _memory = memory;
            _enhanced = enhanced;
        }

        // BBUSY, DMACONR bit 14.
        public bool Busy { get; private set; }

        // BZERO, DMACONR bit 13: every bit made in the last blit was 0.
        public bool Zero { get; private set; }

        private bool UseA => (_control0 & 0x800) != 0;
        private bool UseB => (_control0 & 0x400) != 0;
        private bool UseC => (_control0 & 0x200) != 0;
        private bool UseD => (_control0 & 0x100) != 0;
        // DOFF of the enhanced chips: the write cycle runs, but nothing is put on the data lines.
        private bool DataOff => _enhanced && (_control1 & 0x80) != 0;
        private bool LineMode => (_control1 & 1) != 0;
        private bool Descending => (_control1 & 2) != 0;
        private bool Filling => (_control1 & 0x18) != 0;

        public void Reset()
        {
            _cycle = Cycle.Idle;
            _justWritten = false;
            _resultWaiting = false;
            Busy = false;
            Zero = false;
        }

        public bool WriteRegister(int offset, ushort value)
        {
            switch (offset)
            {
                case AmigaRegister.BLTCON0: _control0 = value; return true;
                case AmigaRegister.BLTCON1: _control1 = value; return true;
                case AmigaRegister.BLTAFWM: _firstMask = value; return true;
                case AmigaRegister.BLTALWM: _lastMask = value; return true;
                case AmigaRegister.BLTAPTH: _pointerA = _memory.WithHigh(_pointerA, value); return true;
                // Bit 0 is kept for line mode, where the low word is a number and not an address.
                case AmigaRegister.BLTAPTL: _pointerA = _memory.WithLow(_pointerA, value) | (value & 1u); return true;
                case AmigaRegister.BLTBPTH: _pointerB = _memory.WithHigh(_pointerB, value); return true;
                case AmigaRegister.BLTBPTL: _pointerB = _memory.WithLow(_pointerB, value); return true;
                case AmigaRegister.BLTCPTH: _pointerC = _memory.WithHigh(_pointerC, value); return true;
                case AmigaRegister.BLTCPTL: _pointerC = _memory.WithLow(_pointerC, value); return true;
                case AmigaRegister.BLTDPTH: _pointerD = _memory.WithHigh(_pointerD, value); return true;
                case AmigaRegister.BLTDPTL: _pointerD = _memory.WithLow(_pointerD, value); return true;
                case AmigaRegister.BLTAMOD: _moduloA = Modulo(value); return true;
                case AmigaRegister.BLTBMOD: _moduloB = Modulo(value); return true;
                case AmigaRegister.BLTCMOD: _moduloC = Modulo(value); return true;
                case AmigaRegister.BLTDMOD: _moduloD = Modulo(value); return true;
                case AmigaRegister.BLTADAT: _dataA = value; return true;
                case AmigaRegister.BLTBDAT: LoadB(value); return true;
                case AmigaRegister.BLTCDAT: _dataC = value; return true;
                case AmigaRegister.BLTSIZE: Start(value & 0x3F, value >> 6, 64, 1024); return true;
                // The registers of the enhanced chips: manual, appendix C, "Big Blits".
                case AmigaRegister.BLTCON0L when _enhanced: _control0 = (ushort)((_control0 & 0xFF00) | (value & 0xFF)); return true;
                case AmigaRegister.BLTSIZV when _enhanced: _nextHeight = value & 0x7FFF; return true;
                case AmigaRegister.BLTSIZH when _enhanced: Start(value & 0x7FF, _nextHeight, 2048, 32768); return true;
                default: return false;
            }
        }

        // What the chip holds for a register of this unit, which no program can read. True when it is one.
        public bool PeekRegister(int offset, out uint value)
        {
            switch (offset)
            {
                case AmigaRegister.BLTCON0: value = _control0; return true;
                case AmigaRegister.BLTCON1: value = _control1; return true;
                case AmigaRegister.BLTAFWM: value = _firstMask; return true;
                case AmigaRegister.BLTALWM: value = _lastMask; return true;
                case AmigaRegister.BLTAPTH: value = _pointerA; return true;
                case AmigaRegister.BLTBPTH: value = _pointerB; return true;
                case AmigaRegister.BLTCPTH: value = _pointerC; return true;
                case AmigaRegister.BLTDPTH: value = _pointerD; return true;
                case AmigaRegister.BLTAMOD: value = (ushort)_moduloA; return true;
                case AmigaRegister.BLTBMOD: value = (ushort)_moduloB; return true;
                case AmigaRegister.BLTCMOD: value = (ushort)_moduloC; return true;
                case AmigaRegister.BLTDMOD: value = (ushort)_moduloD; return true;
                case AmigaRegister.BLTADAT: value = _dataA; return true;
                case AmigaRegister.BLTBDAT: value = _dataB; return true;
                case AmigaRegister.BLTCDAT: value = _dataC; return true;
                default: value = 0; return false;
            }
        }

        // Called once in every colour clock: a start written in this clock counts from the next (*).
        public void NewClock() => _justWritten = false;

        // Moves on by one cycle. Returns true when the cycle used the memory. Cycles of a channel that
        // is off keep their place but leave the memory free.
        public bool Advance()
        {
            if (_justWritten) return false;
            switch (_cycle)
            {
                case Cycle.Start1:
                    Zero = true;
                    _cycle = Cycle.Start2;
                    return false;
                case Cycle.Start2:
                    _cycle = LineMode ? Cycle.LineSlope : Cycle.FetchA;
                    return false;
                case Cycle.FetchA:
                    if (UseA)
                    {
                        _dataA = _memory.Read(_pointerA);
                        StepPointer(ref _pointerA, _moduloA);
                    }
                    _cycle = UseB ? Cycle.FetchB : Cycle.FetchC;
                    return UseA;
                case Cycle.FetchB:
                    LoadB(_memory.Read(_pointerB));
                    StepPointer(ref _pointerB, _moduloB);
                    _cycle = Cycle.FetchC;
                    return true;
                case Cycle.FetchC:
                    return FetchC();
                case Cycle.Fourth:
                    bool wrote = WriteWaitingResult();
                    FinishWord();
                    return wrote;
                case Cycle.LastPause:
                    _cycle = Cycle.LastWrite;
                    return false;
                case Cycle.LastWrite:
                    _cycle = Cycle.Idle;
                    return WriteWaitingResult();
                case Cycle.LineSlope:
                    LineSlope();
                    return false;
                case Cycle.LineFetch:
                    LineFetch();
                    return UseC;
                case Cycle.LineStep:
                    LineStep();
                    return false;
                case Cycle.LineWrite:
                    return LineWrite();
                default:
                    return false;
            }
        }

        private static short Modulo(ushort value) => (short)(value & 0xFFFE);

        // A width or height of 0 means the largest one.
        private void Start(int width, int height, int widest, int highest)
        {
            // The last word of the blit before may still wait for its write; it is not lost (*).
            WriteWaitingResult();
            _nextHeight = height;
            _rowsLeft = height == 0 ? highest : height;
            _width = width == 0 ? widest : width;
            _column = 0;
            _previousA = 0;
            _previousB = 0;
            _fillState = (_control1 & 4) != 0;
            _lineRowHasDot = false;
            Busy = true;
            _justWritten = true;
            _cycle = Cycle.Start1;
        }

        // Right shift going up in memory, left shift going down; the bits pushed out of one word come
        // in at the next one.
        private ushort Shift(ushort previous, ushort word, int count)
        {
            return Descending
                ? (ushort)((((uint)word << 16) | previous) >> (16 - count))
                : (ushort)((((uint)previous << 16) | word) >> count);
        }

        // The shifted B word is made when BLTBDAT is loaded and kept until the next load (*).
        private void LoadB(ushort value)
        {
            _dataB = value;
            _shiftedB = Shift(_previousB, value, _control1 >> 12);
            _previousB = value;
        }

        private void StepPointer(ref uint pointer, short modulo)
        {
            int step = 2;
            if (_column == _width - 1) step += modulo;
            pointer = _memory.Add(pointer, Descending ? -step : step);
        }

        private bool FetchC()
        {
            bool used;
            if (UseC)
            {
                _dataC = _memory.Read(_pointerC);
                StepPointer(ref _pointerC, _moduloC);
                used = true;
            }
            else
            {
                used = WriteWaitingResult();
            }
            // Four cycles when both C and D run, and when a fill writes without C (*).
            if (UseD && (UseC || Filling)) _cycle = Cycle.Fourth;
            else FinishWord();
            return used;
        }

        private bool WriteWaitingResult()
        {
            if (!_resultWaiting) return false;
            _resultWaiting = false;
            if (!DataOff) _memory.Write(_resultAddress, _result);
            return true;
        }

        private void FinishWord()
        {
            ushort a = _dataA;
            if (_column == 0) a &= _firstMask;
            if (_column == _width - 1) a &= _lastMask;
            ushort shiftedA = Shift(_previousA, a, _control0 >> 12);
            _previousA = a;

            ushort word = Combine(shiftedA, _shiftedB, _dataC);
            if (Filling) word = Fill(word);
            if (word != 0) Zero = false;
            if (UseD)
            {
                _result = word;
                _resultAddress = _pointerD;
                _resultWaiting = true;
                StepPointer(ref _pointerD, _moduloD);
            }

            _cycle = Cycle.FetchA;
            _column++;
            if (_column < _width) return;
            _column = 0;
            _fillState = (_control1 & 4) != 0;
            _rowsLeft--;
            if (_rowsLeft > 0) return;
            // Busy ends here, two cycles before the last word is written (*).
            _cycle = UseD ? Cycle.LastPause : Cycle.Idle;
            Finish();
        }

        // Each bit of BLTCON0 7-0 says whether one combination of A, B and C gives a 1.
        private ushort Combine(ushort a, ushort b, ushort c)
        {
            int function = _control0;
            int result = 0;
            if ((function & 0x80) != 0) result |= a & b & c;
            if ((function & 0x40) != 0) result |= a & b & ~c;
            if ((function & 0x20) != 0) result |= a & ~b & c;
            if ((function & 0x10) != 0) result |= a & ~b & ~c;
            if ((function & 0x08) != 0) result |= ~a & b & c;
            if ((function & 0x04) != 0) result |= ~a & b & ~c;
            if ((function & 0x02) != 0) result |= ~a & ~b & c;
            if ((function & 0x01) != 0) result |= ~a & ~b & ~c;
            return (ushort)result;
        }

        // From bit 0 up: a 1 in the data turns the filling on or off. The state goes on into the next
        // word of the row. With both fill bits set it works as exclusive (*).
        private ushort Fill(ushort data)
        {
            bool exclusive = (_control1 & 0x10) != 0;
            int result = 0;
            for (int bit = 1; bit < 0x10000; bit <<= 1)
            {
                bool edge = (data & bit) != 0;
                if (exclusive ? edge != _fillState : edge || _fillState) result |= bit;
                if (edge) _fillState = !_fillState;
            }
            return (ushort)result;
        }

        private void Finish()
        {
            Busy = false;
            OnFinished?.Invoke();
        }

        // ── Line mode: four cycles for each dot (*) ──────────────────────────

        private void LineSlope()
        {
            // With SING only the first dot on each row is drawn.
            _lineDraws = (_control1 & 2) == 0 || !_lineRowHasDot;
            _lineSignBefore = (_control1 & 0x40) != 0;
            if (UseA)
            {
                // The low word of BLTAPT is the running error of the line, not an address.
                int error = (ushort)_pointerA + (_lineSignBefore ? _moduloB : _moduloA);
                _pointerA = (_pointerA & 0xFFFF0000) | (ushort)error;
            }
            _cycle = Cycle.LineFetch;
        }

        private void LineFetch()
        {
            if (UseC) _dataC = _memory.Read(_pointerC);
            int shift = _control0 >> 12;
            ushort a = (ushort)((_dataA & _firstMask) >> shift);
            ushort b = ((_dataB >> (_control1 >> 12)) & 1) != 0 ? (ushort)0xFFFF : (ushort)0;
            _result = Combine(a, b, _dataC);
            if (_result != 0) Zero = false;
            _lineRowHasDot = true;

            // Bits 4, 3, 2: SUD, SUL, AUL give the direction of the long and the short axis.
            bool longAxisIsX = (_control1 & 0x10) != 0;
            bool shortNegative = (_control1 & 0x08) != 0;
            bool longNegative = (_control1 & 0x04) != 0;
            if (longAxisIsX)
            {
                MoveX(ref shift, longNegative);
                if (!_lineSignBefore) MoveY(shortNegative);
            }
            else
            {
                MoveY(longNegative);
                if (!_lineSignBefore) MoveX(ref shift, shortNegative);
            }
            _control0 = (ushort)((_control0 & 0x0FFF) | (shift << 12));
            _cycle = Cycle.LineStep;
        }

        private void MoveX(ref int shift, bool left)
        {
            if (left)
            {
                if (shift == 0) _pointerC = _memory.Add(_pointerC, -2);
                shift = (shift - 1) & 15;
            }
            else
            {
                if (shift == 15) _pointerC = _memory.Add(_pointerC, 2);
                shift = (shift + 1) & 15;
            }
        }

        private void MoveY(bool up)
        {
            _pointerC = _memory.Add(_pointerC, up ? -_moduloC : _moduloC);
            _lineRowHasDot = false;
        }

        private void LineStep()
        {
            bool negative = (_pointerA & 0x8000) != 0;
            int texture = ((_control1 >> 12) - 1) & 15;
            _control1 = (ushort)((_control1 & 0x0FBF) | (texture << 12) | (negative ? 0x40 : 0));
            // The first dot goes to BLTDPT, the later ones to where BLTCPT was after the dot before.
            _resultAddress = _pointerD;
            _pointerD = _pointerC;
            _cycle = Cycle.LineWrite;
        }

        private bool LineWrite()
        {
            bool writes = _lineDraws && UseC;
            if (writes && !DataOff) _memory.Write(_resultAddress, _result);
            _rowsLeft--;
            if (_rowsLeft > 0)
            {
                _cycle = Cycle.LineSlope;
            }
            else
            {
                _cycle = Cycle.Idle;
                Finish();
            }
            return writes;
        }
    }
}
