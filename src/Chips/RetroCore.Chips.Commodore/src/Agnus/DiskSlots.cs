//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Agnus
{
    // The disk pointer and the three disk slots of each line: Amiga Hardware Reference Manual, chapter 8
    // (DSKPTH) and figure 6-9.
    internal sealed class DiskSlots
    {
        // Figure 6-9 has the slots at 7, 9 and $B. The beam counter is 4 further on (not in the
        // Commodore manuals).
        private const int FirstSlot = 0x0B;
        private const int LastSlot = 0x0F;
        private const int SlotCount = 3;

        // Paula sends its requests for the line in the clock after the line strobe (not in the
        // Commodore manuals).
        private const int RequestClock = 4;

        private readonly ChipMemory _memory;
        private readonly AmigaBeam _beam;

        private uint _pointer;
        private int _words;
        private bool _toMemory;

        public DiskSlots(ChipMemory memory, AmigaBeam beam)
        {
            _memory = memory;
            _beam = beam;
        }

        // The other end of the request lines; null when no Paula is connected.
        public IPaulaDma? Paula { get; set; }

        public void Reset()
        {
            _pointer = 0;
            _words = 0;
        }

        // One colour clock. True when this unit used the memory slot.
        public bool Clock(bool enabled)
        {
            int clock = _beam.Horizontal;
            if (clock > LastSlot || Paula == null) return false;
            if (clock == RequestClock) _words = Paula.DiskWordsWanted(out _toMemory);
            if (_words == 0 || !enabled || clock < FirstSlot || (clock & 1) == 0) return false;

            // Fewer than three words: a read uses the last slots of the line, a write the first ones
            // (not in the Commodore manuals).
            int slot = (clock - FirstSlot) >> 1;
            if (_toMemory ? slot < SlotCount - _words : slot >= _words) return false;

            if (_toMemory) _memory.Write(_pointer, Paula.DiskWordToMemory());
            else Paula.DiskWordFromMemory(_memory.Read(_pointer));
            _pointer = _memory.Add(_pointer, 2);
            return true;
        }

        // Where the disk DMA is in memory, which no program can read. True for the register of this unit.
        public bool PeekRegister(int offset, out uint value)
        {
            value = _pointer;
            return offset == AmigaRegister.DSKPTH;
        }

        // True when the register belongs to this unit.
        public bool WriteRegister(int offset, ushort value)
        {
            switch (offset)
            {
                case AmigaRegister.DSKPTH: _pointer = _memory.WithHigh(_pointer, value); return true;
                case AmigaRegister.DSKPTL: _pointer = _memory.WithLow(_pointer, value); return true;
                default: return false;
            }
        }
    }
}
