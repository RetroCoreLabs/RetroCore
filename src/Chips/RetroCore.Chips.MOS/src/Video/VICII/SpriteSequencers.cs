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
    /// What a sprite shows in one cell.
    /// </summary>
    internal struct SpriteCell
    {
        /// <summary>
        /// The dots that are not transparent.
        /// </summary>
        internal ulong Dots;

        /// <summary>
        /// The code of the colour of each of these dots, 0 elsewhere.
        /// </summary>
        internal ulong Codes;

        /// <summary>
        /// The dots at which the sprite stands behind the foreground.
        /// </summary>
        internal ulong Behind;
    }

    /// <summary>
    /// The picture side of the sprites: eight shift registers of 24 bits, started by the beam ([B] 3.8.1 rule 6), and the
    /// choice of the sprite in front ([B] 3.8.2).
    /// </summary>
    internal sealed class SpriteSequencers
    {
        private const int Count = SpriteCounters.Count;
        private const int TopBit = 1 << 23;
        private const int RegisterMask = 0xFFFFFF;

        // Dots in the cells of the two clocks in which a sprite reads its pointer and its data. A sprite cannot be shown while
        // its register is filled: the program "spritegap" ([T]) finds the gap on real chips, from X $163 to $16E for sprite 0.
        // What happens inside the gap, and at which dot, is [no document].
        private const int StopsAt = 3;
        private const int LineEndsAt = 2;
        private const int DataComeAt = 4;
        private const int GoesOnAt = 7;

        // The dot of the cell at which the display check of the line has its effect: X $164 in clock 58 of the 6569
        // ([B] 3.8.1).
        private const int DisplayChangesAt = 4;

        // The dots at which a register written in this clock works: X expansion and priority [no document], multicolour from the
        // program "spritesplit" ([T]).
        private const int ExpansionChangesAt = 6;
        private const int PriorityChangesAt = 6;
        private const int MulticolourChangesAt = 7;
        private const int MulticolourChangesAtLaterChip = 6;

        private readonly VicLine _line;
        private readonly Sequencer[] _sequencers = new Sequencer[Count];
        private readonly SpriteCell[] _cells = new SpriteCell[Count];

        // For each cell of the line the sprites whose X the beam meets in it.
        private readonly byte[] _startsIn;
        private int _moved;
        private int _running;
        private int _display;
        private int _displayNext;
        private int _expandX;
        private int _expandXNext;
        private int _multicolour;
        private int _multicolourNext;
        private int _behind;
        private int _behindNext;

        /// <summary>
        /// Makes the sequencers.
        /// </summary>
        /// <param name="line">
        /// The line, for the place at which the beam meets an X.
        /// </param>
        internal SpriteSequencers(VicLine line)
        {
            _line = line;
            _startsIn = new byte[line.Clocks];
        }

        /// <summary>
        /// True for the 8562 and 8565.
        /// </summary>
        internal bool IsLaterChip { get; set; }

        /// <summary>
        /// The sprites whose display is on.
        /// </summary>
        internal int Display => _displayNext;

        /// <summary>
        /// The sprites whose shift register is running.
        /// </summary>
        internal int Running => _running;

        /// <summary>
        /// The sprites with a dot in the last cell.
        /// </summary>
        internal int Shown { get; private set; }

        /// <summary>
        /// What each sprite showed in the last cell; only those in <see cref="Shown"/> count.
        /// </summary>
        internal SpriteCell[] Cells => _cells;

        /// <summary>
        /// The bits left in the shift register of a sprite, for the debugger.
        /// </summary>
        /// <param name="sprite">
        /// The sprite.
        /// </param>
        /// <returns>
        /// 24 bits.
        /// </returns>
        internal int ShiftRegister(int sprite) => _sequencers[sprite].Shift;

        /// <summary>
        /// Empties all shift registers.
        /// </summary>
        internal void Reset()
        {
            _running = 0;
            _display = 0;
            _displayNext = 0;
            Shown = 0;
            for (int i = 0; i < Count; i++)
            {
                int x = _sequencers[i].X;
                _sequencers[i] = default;
                _sequencers[i].X = x;
            }
            _moved = 0xFF;
            TakeRegisters();
        }

        /// <summary>
        /// The program writes the X of a sprite. The beam is compared with it from the next cell on.
        /// </summary>
        /// <param name="sprite">
        /// The sprite.
        /// </param>
        /// <param name="x">
        /// X, 9 bits.
        /// </param>
        internal void SetX(int sprite, int x)
        {
            _sequencers[sprite].X = x;
            _moved |= 1 << sprite;
        }

        /// <summary>
        /// The program writes $D01D.
        /// </summary>
        /// <param name="sprites">
        /// The sprites expanded in X.
        /// </param>
        internal void SetExpandX(int sprites)
        {
            _expandXNext = sprites;
        }

        /// <summary>
        /// The program writes $D01C.
        /// </summary>
        /// <param name="sprites">
        /// The multicolour sprites.
        /// </param>
        internal void SetMulticolour(int sprites)
        {
            _multicolourNext = sprites;
        }

        /// <summary>
        /// The program writes $D01B.
        /// </summary>
        /// <param name="sprites">
        /// The sprites behind the foreground.
        /// </param>
        internal void SetBehind(int sprites)
        {
            _behindNext = sprites;
        }

        /// <summary>
        /// The display check ([B] 3.8.1 rule 4).
        /// </summary>
        /// <param name="starting">
        /// The sprites whose display goes on.
        /// </param>
        /// <param name="dma">
        /// The sprites with their DMA on; the display of the others goes off.
        /// </param>
        internal void CheckDisplay(int starting, int dma)
        {
            _displayNext = (_display | starting) & dma;
        }

        /// <summary>
        /// Keeps a byte for a shift register; all three go in together.
        /// </summary>
        /// <param name="sprite">
        /// The sprite.
        /// </param>
        /// <param name="number">
        /// 0 for the byte of the upper 8 bits, 1 for the middle, 2 for the lower ones.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        internal void SetData(int sprite, int number, int value)
        {
            int place = 16 - (8 * number);
            ref Sequencer sequencer = ref _sequencers[sprite];
            sequencer.Data = (sequencer.Data & ~(0xFF << place)) | ((value & 0xFF) << place);
        }

        /// <summary>
        /// Shows the next eight dots of all sprites.
        /// </summary>
        /// <param name="cell">
        /// The place of the cell in the line.
        /// </param>
        /// <param name="pointerSprite">
        /// The sprite that reads its pointer in this clock, or -1.
        /// </param>
        /// <param name="dataSprite">
        /// The sprite that gets its last data in this clock, or -1.
        /// </param>
        /// <returns>
        /// True if any sprite has a dot in the cell.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool NextCell(int cell, int pointerSprite, int dataSprite)
        {
            int busy = _running | (_startsIn[cell] & (_display | _displayNext));
            Shown = 0;
            if (busy != 0)
            {
                ShowSprites(cell, busy, pointerSprite, dataSprite);
            }
            if (dataSprite >= 0 && (busy & (1 << dataSprite)) == 0)
            {
                _sequencers[dataSprite].Shift = _sequencers[dataSprite].Data;
            }
            _display = _displayNext;
            if (_moved != 0 || _expandX != _expandXNext || _multicolour != _multicolourNext || _behind != _behindNext)
            {
                TakeRegisters();
            }
            return Shown != 0;
        }

        /// <summary>
        /// Lays the sprites of the last cell over the graphics ([B] 3.8.2): the lowest number wins among the sprites, and its
        /// own priority bit decides between it and the foreground.
        /// </summary>
        /// <param name="graphics">
        /// The cell of the graphics.
        /// </param>
        /// <param name="foreground">
        /// The foreground dots of the graphics.
        /// </param>
        /// <returns>
        /// The cell with the sprites.
        /// </returns>
        internal ulong Over(ulong graphics, ulong foreground)
        {
            ulong taken = 0;
            ulong codes = 0;
            ulong hidden = 0;
            for (int i = 0; i < Count; i++)
            {
                if ((Shown & (1 << i)) != 0)
                {
                    ulong front = _cells[i].Dots & ~taken;
                    taken |= front;
                    codes |= _cells[i].Codes & front;
                    hidden |= _cells[i].Behind & front;
                }
            }
            ulong visible = taken & ~(hidden & foreground);
            return (graphics & ~visible) | (codes & visible);
        }

        private void ShowSprites(int cell, int busy, int pointerSprite, int dataSprite)
        {
            for (int i = 0; i < Count; i++)
            {
                if ((busy & (1 << i)) != 0)
                {
                    ShowSprite(cell, i, i == pointerSprite, i == dataSprite);
                }
            }
        }

        private void ShowSprite(int cell, int sprite, bool readsPointer, bool readsData)
        {
            ref Sequencer s = ref _sequencers[sprite];
            int bit = 1 << sprite;
            bool running = (_running & bit) != 0;
            bool display = (_display & bit) != 0;
            bool multicolour = (_multicolour & bit) != 0;
            bool expanded = (_expandX & bit) != 0;
            int multicolourDot = IsLaterChip ? MulticolourChangesAtLaterChip : MulticolourChangesAt;
            int start = s.Place - (cell * Dots.InCell);
            uint own = (uint)VReg.SP0COL + (uint)sprite;
            ulong dots = 0;
            ulong codes = 0;
            for (int dot = 0; dot < Dots.InCell; dot++)
            {
                if (dot == DisplayChangesAt)
                {
                    display = (_displayNext & bit) != 0;
                }
                if (dot == ExpansionChangesAt)
                {
                    expanded = (_expandXNext & bit) != 0;
                }
                if (dot == multicolourDot)
                {
                    bool changes = multicolour != ((_multicolourNext & bit) != 0);
                    multicolour ^= changes;
                    if (changes && IsLaterChip && running)
                    {
                        s.ChangeMulticolourLaterChip(multicolour);
                    }
                }
                bool stands = (readsPointer && dot >= StopsAt) || (readsData && dot < GoesOnAt);
                if (readsData && dot == LineEndsAt)
                {
                    running = false;
                }
                if (readsData && dot == DataComeAt)
                {
                    s.Shift = s.Data;
                }
                if (!stands)
                {
                    if (!running && dot == start && display && s.Shift != 0)
                    {
                        running = true;
                        s.Start();
                    }
                    if (running)
                    {
                        // The later chips show the last dot before the gap by its own bit alone, as without multicolour, and
                        // hold it through the gap ([T] spritefetchbug, a C64C).
                        bool isLastBeforeGap = readsPointer && dot == StopsAt - 1;
                        running = IsLaterChip
                            ? s.NextDotLaterChip(multicolour && !isLastBeforeGap, expanded)
                            : s.NextDot(multicolour, expanded);
                    }
                }
                if (running && s.Held != 0)
                {
                    uint code = s.Held == 2 ? own : (s.Held == 1 ? (uint)VReg.SPMCO : (uint)VReg.SPMC1);
                    dots |= 0xFFUL << (dot * 8);
                    codes |= (ulong)code << (dot * 8);
                }
            }
            _running = running ? _running | bit : _running & ~bit;
            if (dots != 0)
            {
                Shown |= bit;
                ulong before = (_behind & bit) != 0 ? Dots.Before(PriorityChangesAt) : 0;
                ulong after = (_behindNext & bit) != 0 ? ~Dots.Before(PriorityChangesAt) : 0;
                _cells[sprite].Dots = dots;
                _cells[sprite].Codes = codes;
                _cells[sprite].Behind = before | after;
            }
        }

        private void TakeRegisters()
        {
            _expandX = _expandXNext;
            _multicolour = _multicolourNext;
            _behind = _behindNext;
            for (int i = 0; _moved != 0; i++)
            {
                int bit = 1 << i;
                if ((_moved & bit) != 0)
                {
                    _moved &= ~bit;
                    Move(i, (byte)bit);
                }
            }
        }

        private void Move(int sprite, byte bit)
        {
            ref Sequencer s = ref _sequencers[sprite];
            for (int cell = 0; cell < _startsIn.Length; cell++)
            {
                _startsIn[cell] &= (byte)~bit;
            }
            s.Place = _line.PlaceOfX(s.X);
            if (s.Place != VicLine.NoPlace)
            {
                _startsIn[s.Place / Dots.InCell] |= bit;
            }
        }

        // The shift register of one sprite.
        private struct Sequencer
        {
            // The register, and the three bytes waiting for it.
            internal int Shift;
            internal int Data;

            // X and the place in the line at which the beam meets it.
            internal int X;
            internal int Place;

            // The bits that are shown: 0 transparent, 1 $D025, 2 the colour of the sprite, 3 $D026 ([B] 3.8.1).
            internal int Held;

            private bool _secondOfWideDot;
            private bool _secondOfPair;

            internal void Start()
            {
                Held = 0;
                _secondOfWideDot = false;
                _secondOfPair = false;
            }

            // Goes on by one dot in a 6567 or 6569. Gives false when the register has run empty.
            internal bool NextDot(bool multicolour, bool expanded)
            {
                if (_secondOfWideDot)
                {
                    _secondOfWideDot = false;
                    return true;
                }
                bool isSecond = multicolour && _secondOfPair;
                if (Shift == 0 && !isSecond)
                {
                    Held = 0;
                    return false;
                }
                if (!isSecond)
                {
                    Held = multicolour ? Shift >> 22 : Single;
                }

                // Without multicolour the flip-flop that counts the pairs is held: the next dot of a sprite that goes to
                // multicolour is the second of a pair ([T] spritesplit).
                _secondOfPair = !isSecond;
                Shift = (Shift << 1) & RegisterMask;
                _secondOfWideDot = expanded;
                return true;
            }

            // Goes on by one dot in an 8562 or 8565: a sprite that goes to multicolour starts with the first of a pair
            // ([T] spritesplit), and a pair that has begun is shown to its end [no document].
            internal bool NextDotLaterChip(bool multicolour, bool expanded)
            {
                if (_secondOfWideDot)
                {
                    _secondOfWideDot = false;
                    return true;
                }
                if (Shift == 0 && !_secondOfPair)
                {
                    Held = 0;
                    return false;
                }
                if (_secondOfPair)
                {
                    _secondOfPair = false;
                }
                else
                {
                    Held = multicolour ? Shift >> 22 : Single;
                    _secondOfPair = multicolour;
                }
                Shift = (Shift << 1) & RegisterMask;
                _secondOfWideDot = expanded;
                return true;
            }

            // Multicolour changes in an 8562 or 8565. In the second half of a wide dot the pairs count from the start of that dot
            // ([T] spritesplit).
            internal void ChangeMulticolourLaterChip(bool multicolour)
            {
                if (_secondOfWideDot)
                {
                    _secondOfPair = multicolour;
                }
            }

            private readonly int Single => (Shift & TopBit) != 0 ? 2 : 0;
        }
    }
}
