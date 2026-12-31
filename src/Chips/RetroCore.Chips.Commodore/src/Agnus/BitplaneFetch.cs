//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Agnus
{
    // Fetches the bitplane words of each line and hands them to Denise. Amiga Hardware Reference
    // Manual, chapter 3 (fetch start and stop, modulo) and figure 6-9 (order of the planes).
    internal sealed class BitplaneFetch
    {
        // The order in which 8, 4 or 2 planes are fetched. Planes 8 and 7 have the slots that figure 6-9
        // shows free, and two planes alternate in super high resolution (neither is in the Commodore
        // manuals).
        private static readonly byte[] s_eightPlanes = { 8, 4, 6, 2, 7, 3, 5, 1 };
        private static readonly byte[] s_fourPlanes = { 4, 2, 3, 1 };
        private static readonly byte[] s_twoPlanes = { 2, 1 };

        // One for each width of a fetch (16, 32 or 64 bits), and in it one for each resolution.
        private static readonly Pattern[] s_patterns =
        {
            new Pattern(s_eightPlanes, 8, 8), new Pattern(s_fourPlanes, 4, 8), new Pattern(s_twoPlanes, 2, 8),
            new Pattern(s_eightPlanes, 16, 16), new Pattern(s_eightPlanes, 8, 8), new Pattern(s_fourPlanes, 4, 8),
            new Pattern(s_eightPlanes, 32, 32), new Pattern(s_eightPlanes, 16, 16), new Pattern(s_eightPlanes, 8, 8)
        };

        // The unit after the stop has 8 clocks, also where the units before it are longer (not in the
        // Commodore documents).
        private const int LastUnitClocks = 8;

        // The words of a unit come 4 clocks after the count the registers are compared with: with
        // DDFSTRT $38 the last plane is read in slot $43 (not in the Commodore manuals).
        private const int FetchDelay = 4;

        // Outside these counts the registers do nothing (manual, "Maximum Display Window Size").
        private const int EarliestStart = 0x18;
        private const int LatestStop = 0xD8;

        private readonly ChipMemory _memory;
        private readonly RegisterWriter _write;
        private readonly AmigaBeam _beam;
        private readonly WideRegisterWriter? _writeWide;
        private readonly bool _enhanced;
        private readonly uint[] _pointers = new uint[8];

        private ushort _control;
        private short _moduloOdd;
        private short _moduloEven;
        private int _start;
        private int _stop;
        private int _firstLine;
        private int _endLine;

        // The three registers of the display window as they were written: a program that writes DIWSTRT or
        // DIWSTOP changes what DIWHIGH gave, so the lines above do not tell them any more.
        private ushort _windowStartWord;
        private ushort _windowStopWord;
        private ushort _windowHighWord;
        private bool _lineOpen;
        private bool _fetching;
        private bool _stopSeen;
        private bool _lastUnit;
        private int _slot;
        private Pattern _pattern = s_patterns[0];
        private int _planes;
        private int _fetchMode;

        // BSCAN2: a program shows each line of a picture on two lines of a fast monitor.
        private bool _linesTwice;
        private int _bytes = 2;

        public BitplaneFetch(ChipMemory memory, RegisterWriter write, WideRegisterWriter? writeWide, AmigaBeam beam, AgnusModel model)
        {
            _memory = memory;
            _write = write;
            _writeWide = writeWide;
            _beam = beam;
            _enhanced = model.Enhanced;
        }

        public void Reset()
        {
            _control = 0;
            _windowStartWord = 0;
            _windowStopWord = 0;
            _windowHighWord = 0;
            SetFetchMode(0, linesTwice: false);
            _lineOpen = false;
            _fetching = false;
        }

        public bool WriteRegister(int offset, ushort value)
        {
            if (offset >= AmigaRegister.BPL1PTH && offset <= AmigaRegister.BPL8PTL)
            {
                int plane = (offset - AmigaRegister.BPL1PTH) >> 2;
                _pointers[plane] = (offset & 2) == 0 ? _memory.WithHigh(_pointers[plane], value) : _memory.WithLow(_pointers[plane], value);
                return true;
            }
            switch (offset)
            {
                case AmigaRegister.BPLCON0:
                    _control = value;
                    ChoosePattern();
                    return true;
                case AmigaRegister.BPL1MOD: _moduloOdd = (short)(value & 0xFFFE); return true;
                case AmigaRegister.BPL2MOD: _moduloEven = (short)(value & 0xFFFE); return true;
                case AmigaRegister.DDFSTRT: _start = value & (_enhanced ? 0xFE : 0xFC); return true;
                case AmigaRegister.DDFSTOP: _stop = value & (_enhanced ? 0xFE : 0xFC); return true;
                case AmigaRegister.DIWSTRT:
                    _windowStartWord = value;
                    _firstLine = value >> 8;
                    SetEndLine(_endLine);
                    CompareLine();
                    return true;
                case AmigaRegister.DIWSTOP:
                    _windowStopWord = value;
                    _firstLine &= 0xFF;
                    SetEndLine(value >> 8);
                    CompareLine();
                    return true;
                case AmigaRegister.DIWHIGH when _enhanced:
                    // Holds until one of the two registers above is written again (manual, appendix C,
                    // "Display Window Specification").
                    _windowHighWord = value;
                    _firstLine = (_firstLine & 0xFF) | ((value & 7) << 8);
                    _endLine = (_endLine & 0xFF) | (value & 0x700);
                    CompareLine();
                    return true;
                default: return false;
            }
        }

        // What the chip holds for a register of this unit, which no program can read. True when it is one.
        public bool PeekRegister(int offset, out uint value)
        {
            value = 0;
            if (offset >= AmigaRegister.BPL1PTH && offset <= AmigaRegister.BPL8PTL)
            {
                value = _pointers[(offset - AmigaRegister.BPL1PTH) >> 2];
                return (offset & 2) == 0;
            }
            switch (offset)
            {
                case AmigaRegister.BPLCON0: value = _control; return true;
                case AmigaRegister.BPL1MOD: value = (ushort)_moduloOdd; return true;
                case AmigaRegister.BPL2MOD: value = (ushort)_moduloEven; return true;
                case AmigaRegister.DDFSTRT: value = (uint)_start; return true;
                case AmigaRegister.DDFSTOP: value = (uint)_stop; return true;
                case AmigaRegister.DIWSTRT: value = _windowStartWord; return true;
                case AmigaRegister.DIWSTOP: value = _windowStopWord; return true;
                case AmigaRegister.DIWHIGH: value = _windowHighWord; return true;
                default: return false;
            }
        }

        // FMODE bits 1 and 0: how many bits one slot fetches. Bit 14: two lines for each line of the picture.
        public void SetFetchMode(int mode, bool linesTwice)
        {
            _linesTwice = linesTwice;
            _fetchMode = mode;
            _bytes = mode == 0 ? 2 : mode == 3 ? 8 : 4;
            ChoosePattern();
        }

        public void LineStarted()
        {
            _fetching = false;
            CompareLine();
        }

        // One colour clock. Returns true when a word was fetched.
        public bool Clock(bool dmaOn)
        {
            int count = _beam.Horizontal - FetchDelay;
            if (count < 0) count += _beam.ClocksOfLineBefore;

            if (!_fetching)
            {
                if (!dmaOn || !StartsAt(count)) return false;
                _fetching = true;
                _stopSeen = false;
                _slot = 0;
            }
            if (count == _stop || (count == LatestStop && !WithoutLimits)) _stopSeen = true;
            // After the stop the running unit ends and one more follows (not in the Commodore manuals,
            // but it gives their two formulas for the number of words).
            if (_slot == 0) _lastUnit = _stopSeen;

            int plane = _pattern.Planes[_slot];
            bool lastWord = _lastUnit && _slot >= _pattern.LastRound;
            _slot++;
            if (_lastUnit)
            {
                if (_slot >= LastUnitClocks) _fetching = false;
            }
            else if (_slot >= _pattern.Planes.Length)
            {
                _slot = 0;
            }
            if (plane > _planes || !dmaOn) return false;
            Fetch(plane - 1, lastWord);
            return true;
        }

        // Asked after Clock. A running fetch keeps sprites out, also in the slots where it reads no plane,
        // and the original Agnus loses a sprite slot already one clock before the fetch starts (neither is
        // in the Commodore manuals; chapter 3 names only sprite 7 as lost when DDFSTRT is $30).
        public bool KeepsSpritesOut(bool dmaOn) => dmaOn && (_fetching || (!_enhanced && StartsAt(_beam.Horizontal + 1 - FetchDelay)));

        // The number of planes is not asked: with none the slots run by all the same and only read nothing
        // (not in the Commodore manuals).
        private bool StartsAt(int count)
        {
            return count == _start && ((count >= EarliestStart && count < LatestStop) || WithoutLimits) && _lineOpen && !_beam.InBlank;
        }

        // On the enhanced chips super high resolution switches the two fixed limits off, as programmed line
        // lengths do (not in the Commodore manuals).
        private bool WithoutLimits => (_enhanced && (_control & 0x40) != 0) || _beam.WithoutFetchLimits;

        // The resolution, the number of planes and the width of a fetch decide the order of the slots.
        private void ChoosePattern()
        {
            int resolution = (_control & 0x8000) != 0 ? 1 : 0;
            if (_enhanced && (_control & 0x40) != 0) resolution = 2;
            int width = _fetchMode == 0 ? 0 : _fetchMode == 3 ? 2 : 1;
            _pattern = s_patterns[(width * 3) + resolution];
            if (_slot >= _pattern.Planes.Length) _slot &= _pattern.Planes.Length - 1;

            // BPU, bits 14-12, and with wide fetches bit 4 for eight planes. More planes than there are slots
            // for: none is fetched. Only the older chips take 7 planes in low resolution as 4 (neither is in
            // the Commodore manuals).
            _planes = (_control >> 12) & 7;
            if (_writeWide != null) _planes = (_control & 0x10) != 0 ? 8 : _planes;
            else if (_planes == 7 && resolution == 0) _planes = 4;
            if (_planes > _pattern.Most) _planes = 0;
        }

        private void Fetch(int plane, bool addModulo)
        {
            uint pointer = _pointers[plane];
            int modulo = !addModulo ? 0 : UsesOddModulo(plane) ? _moduloOdd : _moduloEven;
            int offset = AmigaRegister.BPL1DAT + (plane << 1);
            if (_bytes == 2)
            {
                _pointers[plane] = _memory.Add(pointer, 2 + modulo);
                _write(offset, _memory.Read(pointer));
                return;
            }
            _pointers[plane] = _memory.Step(pointer, _bytes, modulo);
            _writeWide!(offset, _memory.ReadWide(pointer, _bytes, fullLong: _fetchMode != 2));
        }

        // With each line shown twice all planes take the same modulo: that of the odd planes on the lines that are
        // even or odd as the first line is, the other one between them. One of the two leads back to the start of
        // the line (AA specification, FMODE).
        private bool UsesOddModulo(int plane) => _linesTwice ? ((_beam.Line ^ _firstLine) & 1) == 0 : (plane & 1) == 0;

        // The ninth bit is the opposite of the eighth.
        private void SetEndLine(int low) => _endLine = (low & 0xFF) | ((low & 0x80) == 0 ? 0x100 : 0);

        // The vertical window is a switch: the first line turns it on, the end line turns it off. The
        // last line of the picture turns it off too. A first line inside the blank does count: the
        // window is then open when the fetches start after it (not in the Commodore manuals).
        private void CompareLine()
        {
            int line = _beam.Line;
            if (line == _firstLine) _lineOpen = true;
            if (line == _endLine || (line == _beam.LastLine && !_beam.WithoutLineLimit)) _lineOpen = false;
        }

        // The slots of one unit.
        private sealed class Pattern
        {
            // The plane fetched in each slot; one that no chip has stands for a free slot.
            public readonly byte[] Planes;

            // How many planes there is room for.
            public readonly int Most;

            // The first slot of the last round of the planes in the last unit: there the modulo is added.
            public readonly int LastRound;

            public Pattern(byte[] order, int roundClocks, int unitClocks)
            {
                Planes = new byte[unitClocks];
                Array.Fill(Planes, byte.MaxValue);
                for (int slot = 0; slot < unitClocks; slot++)
                {
                    if (slot % roundClocks < order.Length) Planes[slot] = order[slot % roundClocks];
                }
                Most = order.Length;
                LastRound = LastUnitClocks - Math.Min(roundClocks, LastUnitClocks);
            }
        }
    }
}
