//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Agnus
{
    // The copper: runs a list of MOVE, WAIT and SKIP in step with the beam. Amiga Hardware Reference
    // Manual, chapter 2. It gets a turn only in even colour clocks that nobody above it has taken.
    internal sealed class Copper
    {
        private enum Step
        {
            Stopped,
            Restart,
            FirstWord,
            SecondWord,
            WaitPause,
            WaitCompare,
            SkipPause,
            SkipCompare
        }

        private readonly ChipMemory _memory;
        private readonly RegisterWriter _write;
        private readonly AmigaBeam _beam;
        private readonly Blitter _blitter;
        private readonly int _lowestWithDanger;

        private uint _location1;
        private uint _location2;
        private uint _pc;
        private ushort _ir1;
        private ushort _ir2;
        private bool _danger;
        private bool _skipNext;
        private Step _step;

        public Copper(ChipMemory memory, RegisterWriter write, AmigaBeam beam, Blitter blitter, bool enhanced)
        {
            _memory = memory;
            _write = write;
            _beam = beam;
            _blitter = blitter;
            // Appendix C, "Interpretational Differences": the enhanced chips have no limit then.
            _lowestWithDanger = enhanced ? 0 : 0x40;
        }

        public void Reset()
        {
            _danger = false;
            _skipNext = false;
            _step = Step.Stopped;
        }

        // Drops whatever it was doing and starts the list at COP1LC (1) or COP2LC (2).
        public void Restart(int list)
        {
            _pc = list == 1 ? _location1 : _location2;
            _skipNext = false;
            _step = Step.Restart;
        }

        public bool WriteRegister(int offset, ushort value)
        {
            switch (offset)
            {
                case AmigaRegister.COPCON: _danger = (value & 2) != 0; return true;
                case AmigaRegister.COP1LCH: _location1 = _memory.WithHigh(_location1, value); return true;
                case AmigaRegister.COP1LCL: _location1 = _memory.WithLow(_location1, value); return true;
                case AmigaRegister.COP2LCH: _location2 = _memory.WithHigh(_location2, value); return true;
                case AmigaRegister.COP2LCL: _location2 = _memory.WithLow(_location2, value); return true;
                case AmigaRegister.COPJMP1: Restart(1); return true;
                case AmigaRegister.COPJMP2: Restart(2); return true;
                default: return false;
            }
        }

        // What the chip holds for a register of this unit, which no program can read. True when it is one.
        public bool PeekRegister(int offset, out uint value)
        {
            switch (offset)
            {
                case AmigaRegister.COPCON: value = _danger ? 2u : 0u; return true;
                case AmigaRegister.COP1LCH: value = _location1; return true;
                case AmigaRegister.COP2LCH: value = _location2; return true;
                default: value = 0; return false;
            }
        }

        // One turn. Returns true when the turn took the memory slot. The two turns after a WAIT or a
        // SKIP fetch nothing, so each takes at least 8 colour clocks (not in the Commodore manuals,
        // which say 6 and 4).
        public bool TakeTurn()
        {
            switch (_step)
            {
                case Step.Restart:
                    _step = Step.FirstWord;
                    return true;
                case Step.FirstWord:
                    _ir1 = Fetch();
                    _step = Step.SecondWord;
                    return true;
                case Step.SecondWord:
                    _ir2 = Fetch();
                    Decode();
                    return true;
                case Step.WaitPause:
                    _step = Step.WaitCompare;
                    return false;
                case Step.WaitCompare:
                    if (PositionReached()) _step = Step.FirstWord;
                    return false;
                case Step.SkipPause:
                    _step = Step.SkipCompare;
                    return false;
                case Step.SkipCompare:
                    _skipNext = PositionReached();
                    _step = Step.FirstWord;
                    return false;
                default:
                    return false;
            }
        }

        private ushort Fetch()
        {
            ushort word = _memory.Read(_pc);
            _pc = _memory.Add(_pc, 2);
            return word;
        }

        private void Decode()
        {
            bool skipped = _skipNext;
            _skipNext = false;
            if ((_ir1 & 1) != 0)
            {
                _step = (_ir2 & 1) == 0 ? Step.WaitPause : Step.SkipPause;
                return;
            }

            // Set before the write: a MOVE to COPJMP1 changes the step again.
            _step = Step.FirstWord;
            if (skipped) return;
            int offset = _ir1 & 0x1FE;
            // Registers below $80 only with CDANG, below $40 never on the original chips (manual,
            // appendix B). A MOVE that is refused stops the copper until it is started again (not in
            // the Commodore manuals).
            if (offset < (_danger ? _lowestWithDanger : 0x80))
            {
                _step = Step.Stopped;
                return;
            }
            _write(offset, _ir2);
        }

        // Line and column are compared as two numbers, line first. The bit for line bit 7 in the mask
        // is used for "blitter finished", so that line bit is always compared.
        private bool PositionReached()
        {
            int lineMask = ((_ir2 >> 8) & 0x7F) | 0x80;
            int columnMask = _ir2 & 0xFE;
            int line = _beam.Line & lineMask;
            int wantedLine = (_ir1 >> 8) & lineMask;
            if (line < wantedLine) return false;
            if (line == wantedLine && (_beam.Horizontal & columnMask) < (_ir1 & columnMask)) return false;
            return (_ir2 & 0x8000) != 0 || !_blitter.Busy;
        }
    }
}
