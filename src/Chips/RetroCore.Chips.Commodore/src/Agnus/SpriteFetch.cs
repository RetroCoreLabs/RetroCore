//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Agnus
{
    // The sprite pointers and the sixteen sprite slots of each line: two words for each of the eight
    // sprites, either its two control words or one line of its picture. Amiga Hardware Reference
    // Manual, chapter 4 ("Sprite Hardware Details", "Reusing Sprite DMA Channels") and figure 6-9.
    internal sealed class SpriteFetch
    {
        // Slots of sprite 0's first and sprite 7's second word, on every second clock between them.
        // The numbers printed in figure 6-9 are 4 lower than the beam count.
        public const int FirstSlot = 0x19;
        public const int LastSlot = 0x37;

        private const int Sprites = 8;
        private const int RegistersOfOneSprite = 8;
        // From SPRxPOS and SPRxCTL to SPRxDATA and SPRxDATB.
        private const int DataWords = 4;

        private enum Words
        {
            None,
            Control,
            Data
        }

        private readonly ChipMemory _memory;
        private readonly RegisterWriter _write;
        private readonly WideRegisterWriter? _writeWide;
        private readonly AmigaBeam _beam;
        private readonly uint[] _pointers = new uint[Sprites];
        private readonly ushort[] _position = new ushort[Sprites];
        private readonly ushort[] _control = new ushort[Sprites];

        // One bit for each sprite whose lines are being fetched.
        private int _running;

        // SPRxCTL bits 6 and 5, the tenth bits of the lines, or 0 on a chip that has none.
        private readonly int _tenthBits;
        private int _bytes = 2;
        private bool _fullLong;

        // SSCAN2: a sprite with bit 7 of its position set gets each line of its dots shown twice.
        private bool _linesTwice;
        private Words _words;

        public SpriteFetch(ChipMemory memory, RegisterWriter write, WideRegisterWriter? writeWide, AmigaBeam beam, AgnusModel model)
        {
            _memory = memory;
            _write = write;
            _writeWide = writeWide;
            _beam = beam;
            _tenthBits = model.Enhanced ? 0x60 : 0;
        }

        public void Reset()
        {
            _running = 0;
            _words = Words.None;
            SetFetchMode(0, linesTwice: false);
        }

        // FMODE bits 3 and 2: how many bits one slot fetches. Bit 15: lines can be shown twice.
        public void SetFetchMode(int mode, bool linesTwice)
        {
            _linesTwice = linesTwice;
            _bytes = mode == 0 ? 2 : mode == 3 ? 8 : 4;
            _fullLong = mode != 2;
        }

        // One sprite slot (an odd count from FirstSlot to LastSlot). True when a word was fetched.
        // Blocked: a bitplane fetch keeps the sprite out. The lines are compared all the same, also
        // with sprite DMA off.
        public bool Clock(bool enabled, bool blocked)
        {
            int place = _beam.Horizontal - FirstSlot;
            int sprite = place >> 2;
            bool second = (place & 2) != 0;
            if (!second) _words = ChooseWords(sprite);
            if (_words == Words.None || !enabled || blocked) return false;
            if (_words == Words.Data && ShowsLineAgain(sprite)) return false;

            int offset = AmigaRegister.SPR0POS + (sprite * RegistersOfOneSprite) + (second ? 2 : 0);
            if (_words == Words.Data) offset += DataWords;
            uint pointer = _pointers[sprite];
            _pointers[sprite] = _memory.Step(pointer, _bytes, 0);
            // Of wide control words only the first 16 bits count (not in the Commodore documents).
            if (_bytes == 2) _write(offset, _memory.Read(pointer));
            else if (_words == Words.Data) _writeWide!(offset, _memory.ReadWide(pointer, _bytes, _fullLong));
            else _write(offset, (ushort)(_memory.ReadWide(pointer, _bytes, _fullLong) >> 48));
            return true;
        }

        // Where the fetch of a sprite is in memory, which no program can read. True for the registers of this unit.
        public bool PeekRegister(int offset, out uint value)
        {
            value = 0;
            if (offset < AmigaRegister.SPR0PTH || offset > AmigaRegister.SPR7PTL || (offset & 2) != 0) return false;
            value = _pointers[(offset - AmigaRegister.SPR0PTH) >> 2];
            return true;
        }

        // True when the register belongs to this unit.
        public bool WriteRegister(int offset, ushort value)
        {
            if (offset >= AmigaRegister.SPR0PTH && offset <= AmigaRegister.SPR7PTL)
            {
                int channel = (offset - AmigaRegister.SPR0PTH) >> 2;
                _pointers[channel] = (offset & 2) == 0 ? _memory.WithHigh(_pointers[channel], value) : _memory.WithLow(_pointers[channel], value);
                return true;
            }
            if (offset < AmigaRegister.SPR0POS || offset > AmigaRegister.SPR7DATB) return false;
            // The data words are for Denise only.
            if ((offset & DataWords) != 0) return true;

            // The lines are compared with the old value and with the new one (not in the Commodore
            // manuals). This holds for fetched words too: they come in over the same bus.
            int sprite = (offset - AmigaRegister.SPR0POS) / RegistersOfOneSprite;
            CompareLines(sprite);
            if ((offset & 2) == 0) _position[sprite] = value;
            else _control[sprite] = value;
            CompareLines(sprite);
            return true;
        }

        // In the vertical blank nothing is fetched, except on its last line: there every sprite reads
        // its first control words (not in the Commodore manuals, which only say that the pointers must
        // be set in the blank). The stop line reads the control words of the sprite's next use.
        private Words ChooseWords(int sprite)
        {
            if (BeforeFirstWords) return Words.None;
            if (CompareLines(sprite)) return Words.Control;
            return (_running & (1 << sprite)) != 0 ? Words.Data : Words.None;
        }

        // In the blank, but not on its last line.
        private bool BeforeFirstWords => _beam.InBlank && _beam.Line != _beam.BlankStopLine;

        // On every second line of such a sprite nothing is fetched, and Lisa shows the words that she has (AA
        // specification, FMODE and SPRxPOS).
        private bool ShowsLineAgain(int sprite)
        {
            return _linesTwice && (_position[sprite] & 0x80) != 0 && ((_beam.Line ^ (_position[sprite] >> 8)) & 1) != 0;
        }

        // Start is looked at first and stop last, so a sprite with both on one line shows nothing.
        // True on a line where the sprite stops.
        private bool CompareLines(int sprite)
        {
            int line = _beam.Line;
            if (BeforeFirstWords) return false;
            int control = _control[sprite];
            int tenth = control & _tenthBits;
            // The ninth bits of the lines are bits 2 (start) and 1 (stop) of SPRxCTL.
            if (line == ((_position[sprite] >> 8) | ((control & 4) << 6) | ((tenth & 0x40) << 3))) _running |= 1 << sprite;
            if (line != ((control >> 8) | ((control & 2) << 7) | ((tenth & 0x20) << 4)) && line != _beam.BlankStopLine) return false;
            _running &= ~(1 << sprite);
            return true;
        }
    }
}
