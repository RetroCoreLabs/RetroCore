//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Agnus
{
    // The sound pointers and the four sound slots of each line. Agnus follows Paula's request lines;
    // whether a channel's DMA is on is Paula's business.
    internal sealed class SoundSlots
    {
        private const int Channels = 4;

        // Figure 6-9 has the slots at $D, $F, $11 and $13. The beam counter is 4 further on (not in the
        // Commodore manuals).
        private const int FirstSlot = 0x11;
        private const int LastSlot = 0x17;

        // Paula sends its requests for the line in the clock after the line strobe (not in the Commodore
        // manuals). The first word comes 13 clocks later; the manual says "about 14" (chapter 5, "The
        // Audio State Machine").
        private const int RequestClock = 4;

        // Data register of channel 0; the others are 16 bytes apart.
        private const int FirstData = AmigaRegister.AUD0LCH + 0xA;

        private readonly ChipMemory _memory;
        private readonly RegisterWriter _write;
        private readonly AmigaBeam _beam;

        // AUDxLC, and the working pointers that no program can see.
        private readonly uint[] _locations = new uint[Channels];
        private readonly uint[] _pointers = new uint[Channels];

        // A bit for each channel, for this line.
        private int _wanted;
        private int _restarts;

        public SoundSlots(ChipMemory memory, RegisterWriter write, AmigaBeam beam)
        {
            _memory = memory;
            _write = write;
            _beam = beam;
        }

        // The other end of the request lines; null when no Paula is connected.
        public IPaulaDma? Paula { get; set; }

        public void Reset()
        {
            System.Array.Clear(_locations);
            System.Array.Clear(_pointers);
            _wanted = 0;
            _restarts = 0;
        }

        // One colour clock. True when this unit used the memory slot.
        public bool Clock()
        {
            int clock = _beam.Horizontal;
            if (clock > LastSlot) return false;
            if (clock == RequestClock) TakeRequests();
            if (_wanted == 0 || clock < FirstSlot || (clock & 1) == 0) return false;

            int channel = (clock - FirstSlot) >> 1;
            if ((_wanted & (1 << channel)) == 0) return false;
            ushort word = _memory.Read(_pointers[channel]);
            // The word is still fetched at the old place, and the pointer goes back after it. That is why
            // the first word of a sound is thrown away.
            _pointers[channel] = (_restarts & (1 << channel)) != 0 ? _locations[channel] : _memory.Add(_pointers[channel], 2);
            _write(FirstData + (channel << 4), word);
            return true;
        }

        // The start of a channel's samples, which no program can read. True for the registers of this unit.
        public bool PeekRegister(int offset, out uint value)
        {
            value = 0;
            if (offset < AmigaRegister.AUD0LCH || offset > AmigaRegister.AUD3DAT || (offset & 0xF) != 0) return false;
            value = _locations[(offset - AmigaRegister.AUD0LCH) >> 4];
            return true;
        }

        // True when the register belongs to this unit.
        public bool WriteRegister(int offset, ushort value)
        {
            if (offset < AmigaRegister.AUD0LCH || offset > AmigaRegister.AUD3DAT) return false;
            int channel = (offset - AmigaRegister.AUD0LCH) >> 4;
            switch (offset & 0xF)
            {
                case 0: _locations[channel] = _memory.WithHigh(_locations[channel], value); return true;
                case 2: _locations[channel] = _memory.WithLow(_locations[channel], value); return true;
                default: return false;
            }
        }

        private void TakeRequests()
        {
            _wanted = 0;
            _restarts = 0;
            if (Paula == null) return;
            for (int i = 0; i < Channels; i++)
            {
                if (Paula.SoundWantsWord(i, out bool restart)) _wanted |= 1 << i;
                if (restart) _restarts |= 1 << i;
            }
        }
    }
}
