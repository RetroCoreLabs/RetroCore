//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Agnus
{
    // Fetches the bitplane words of each line and hands them to Denise. Amiga Hardware Reference
    // Manual, chapter 3 (fetch start and stop, modulo) and figure 6-9 (order of the planes).
    internal sealed class BitplaneFetch
    {
        // Slots of one 8-clock unit: the plane fetched in it, 0 = free.
        private static readonly byte[] s_lowResolution = { 0, 4, 6, 2, 0, 3, 5, 1 };
        private static readonly byte[] s_highResolution = { 4, 2, 3, 1, 4, 2, 3, 1 };

        // The words of a unit come 4 clocks after the count the registers are compared with: with
        // DDFSTRT $38 the last plane is read in slot $43 (not in the Commodore manuals).
        private const int FetchDelay = 4;

        // Outside these counts the registers do nothing (manual, "Maximum Display Window Size").
        private const int EarliestStart = 0x18;
        private const int LatestStop = 0xD8;

        private readonly ChipMemory _memory;
        private readonly RegisterWriter _write;
        private readonly AmigaBeam _beam;
        private readonly uint[] _pointers = new uint[6];

        private ushort _control;
        private short _moduloOdd;
        private short _moduloEven;
        private int _start;
        private int _stop;
        private int _firstLine;
        private int _endLine;
        private bool _lineOpen;
        private bool _fetching;
        private bool _stopSeen;
        private bool _lastUnit;
        private int _slot;

        public BitplaneFetch(ChipMemory memory, RegisterWriter write, AmigaBeam beam)
        {
            _memory = memory;
            _write = write;
            _beam = beam;
        }

        public void Reset()
        {
            _control = 0;
            _lineOpen = false;
            _fetching = false;
        }

        public bool WriteRegister(int offset, ushort value)
        {
            if (offset >= AmigaRegister.BPL1PTH && offset <= AmigaRegister.BPL6PTL)
            {
                int plane = (offset - AmigaRegister.BPL1PTH) >> 2;
                _pointers[plane] = (offset & 2) == 0 ? _memory.WithHigh(_pointers[plane], value) : _memory.WithLow(_pointers[plane], value);
                return true;
            }
            switch (offset)
            {
                case AmigaRegister.BPLCON0: _control = value; return true;
                case AmigaRegister.BPL1MOD: _moduloOdd = (short)(value & 0xFFFE); return true;
                case AmigaRegister.BPL2MOD: _moduloEven = (short)(value & 0xFFFE); return true;
                case AmigaRegister.DDFSTRT: _start = value & 0xFC; return true;
                case AmigaRegister.DDFSTOP: _stop = value & 0xFC; return true;
                case AmigaRegister.DIWSTRT:
                    _firstLine = value >> 8;
                    CompareLine();
                    return true;
                case AmigaRegister.DIWSTOP:
                    // The ninth bit is the opposite of the eighth.
                    _endLine = (value >> 8) | ((value & 0x8000) == 0 ? 0x100 : 0);
                    CompareLine();
                    return true;
                default: return false;
            }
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
            if (count < 0) count += AmigaBeam.LineClocks;

            if (!_fetching)
            {
                if (!dmaOn || !StartsAt(count)) return false;
                _fetching = true;
                _stopSeen = false;
                _slot = 0;
            }
            if (count == _stop || count == LatestStop) _stopSeen = true;
            // After the stop the running unit ends and one more follows (not in the Commodore manuals,
            // but it gives their two formulas for the number of words).
            if (_slot == 0) _lastUnit = _stopSeen;

            bool high = (_control & 0x8000) != 0;
            int plane = (high ? s_highResolution : s_lowResolution)[_slot];
            bool lastWord = _lastUnit && (!high || _slot >= 4);
            _slot++;
            if (_slot == 8)
            {
                _slot = 0;
                if (_lastUnit) _fetching = false;
            }
            if (plane == 0 || plane > PlaneCount() || !dmaOn) return false;
            Fetch(plane - 1, lastWord);
            return true;
        }

        // Asked after Clock. A running fetch keeps sprites out, also in the slots where it reads no plane,
        // and the original Agnus loses a sprite slot already one clock before the fetch starts (neither is
        // in the Commodore manuals; chapter 3 names only sprite 7 as lost when DDFSTRT is $30).
        public bool KeepsSpritesOut(bool dmaOn) => dmaOn && (_fetching || StartsAt(_beam.Horizontal + 1 - FetchDelay));

        // The number of planes is not asked: with none the slots run by all the same and only read nothing
        // (not in the Commodore manuals).
        private bool StartsAt(int count)
        {
            return count == _start && count >= EarliestStart && count < LatestStop && _lineOpen && _beam.Line > AmigaBeam.LastBlankLine;
        }

        // BPU, bits 14-12. More planes than the slots allow: only the four that fit are fetched (not
        // in the Commodore manuals).
        private int PlaneCount()
        {
            int planes = (_control >> 12) & 7;
            if ((_control & 0x8000) != 0) return planes > 4 ? 4 : planes;
            return planes == 7 ? 4 : planes;
        }

        private void Fetch(int plane, bool addModulo)
        {
            uint pointer = _pointers[plane];
            int step = 2;
            if (addModulo) step += (plane & 1) == 0 ? _moduloOdd : _moduloEven;
            _pointers[plane] = _memory.Add(pointer, step);
            _write(AmigaRegister.BPL1DAT + (plane << 1), _memory.Read(pointer));
        }

        // The vertical window is a switch: the first line turns it on, the end line turns it off. The
        // last line of the picture turns it off too. A first line inside the blank does count: the
        // window is then open when the fetches start after it (not in the Commodore manuals).
        private void CompareLine()
        {
            int line = _beam.Line;
            if (line == _firstLine) _lineOpen = true;
            if (line == _endLine || line == _beam.LastLine) _lineOpen = false;
        }
    }
}
