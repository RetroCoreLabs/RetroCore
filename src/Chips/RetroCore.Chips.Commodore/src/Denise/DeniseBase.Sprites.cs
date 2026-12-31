//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Numerics;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Denise
{
    // The eight sprites and the collision register. Amiga Hardware Reference Manual, chapters 4 (sprites)
    // and 7 (priority and collisions), appendix A (CLXCON, CLXDAT).
    public abstract partial class DeniseBase
    {
        private const int SpriteCount = 8;
        private const int RegistersOfOneSprite = 8;

        // The planes of playfield 1 (1, 3, 5, 7) and playfield 2 (2, 4, 6, 8) in a dot's number.
        private protected const int OddPlanes = 0x55;
        private protected const int EvenPlanes = 0xAA;

        // What FrontSprite adds to the number of a colour, so that the chip can tell where it came from.
        private protected const int FromEvenSprite = 0x10;
        private protected const int FromOddSprite = 0x20;
        private protected const int FromAttachedPair = 0x40;
        private protected const int SpriteColorBits = 0x0F;

        // CLXDAT bit 0, and the bit that no overlap uses and that reads as 1 (not in the Commodore manuals).
        private protected const int PlanesCollided = 0x0001;
        private const int UnusedCollisionBit = 0x8000;

        private const int AllStartBits = 0x1FF;

        // CLXDAT bits 9 to 14 for each set of sprite pairs that have a dot in the same place. Bit n of the
        // index is pair n.
        private static readonly ushort[] s_pairCollisions = MakePairCollisions();

        private readonly ushort[] _spritePosition = new ushort[SpriteCount];
        private readonly ushort[] _spriteControl = new ushort[SpriteCount];
        // The first dot is in bit 63.
        private readonly ulong[] _spriteDataA = new ulong[SpriteCount];
        private readonly ulong[] _spriteDataB = new ulong[SpriteCount];

        // The armed sprites that start at each dot number, one bit each.
        private readonly byte[] _spriteStarts = new byte[512];

        // The sprite dots still to come: a ring, so that a sprite may run on over the end of the line. Two
        // bits for each sprite, sprite 0 lowest.
        private readonly ushort[] _spriteDots;
        private readonly int _spriteRingMask;

        // Dots in a line of a sprite; places in the ring for each of them; dots for each place when two
        // share one.
        private protected int _spriteWidth = 16;
        private protected int _spriteRepeat = 1;
        private protected int _spriteStep = 1;

        // From this sprite on each dot takes two places, whatever the others take.
        private protected int _firstWideSprite = SpriteCount;

        // A sprite that begins in the middle of a low resolution dot shows its first dot as empty.
        private protected bool _finePlaceHidesFirstDot;

        // The bits of the dot counter that a sprite's start is compared with.
        private int _startMask = AllStartBits;

        private int _spriteDotIndex;
        private int _spriteDotsLeft;
        private protected int _spriteDotsBefore;
        private int _armedSprites;
        private int _attachedPairs;

        // False while no sprite is armed and none is being shown, which is nearly always: one question for
        // each dot is then all that sprites cost.
        private protected bool _spritesBusy;

        private protected int _collisions;
        private protected int _collisionPlanes;
        private protected int _collisionMatch;
        private int _collisionSprites;

        private protected int PlaceOfPlayfield1 => _control2 & 7;

        private protected int PlaceOfPlayfield2 => (_control2 >> 3) & 7;

        private static ushort[] MakePairCollisions()
        {
            ushort[] table = new ushort[16];
            for (int pairs = 0; pairs < table.Length; pairs++)
            {
                int bit = 9;
                for (int one = 0; one < 3; one++)
                {
                    for (int other = one + 1; other < 4; other++, bit++)
                    {
                        if (((pairs >> one) & (pairs >> other) & 1) != 0) table[pairs] |= (ushort)(1 << bit);
                    }
                }
            }
            return table;
        }

        private void ResetSprites()
        {
            Array.Clear(_spritePosition);
            Array.Clear(_spriteControl);
            Array.Clear(_spriteDataA);
            Array.Clear(_spriteDataB);
            Array.Clear(_spriteStarts);
            Array.Clear(_spriteDots);
            _spriteDotsLeft = 0;
            _spriteDotsBefore = 0;
            _armedSprites = 0;
            _attachedPairs = 0;
            _spritesBusy = false;
            _startMask = AllStartBits;
            _spriteWidth = 16;
            _spriteRepeat = 1;
            _spriteStep = 1;
            _collisions = 0;
            SetCollisionControl(0);
        }

        // At the dot just drawn both the old and the new place of an armed sprite count, and the new word is
        // the one shown. The old values were met there already, so only the new ones are looked at here.
        private void WriteSpriteRegister(int offset, ushort value)
        {
            int sprite = (offset - AmigaRegister.SPR0POS) / RegistersOfOneSprite;
            bool armed = (_armedSprites & (1 << sprite)) != 0;
            switch (offset & 6)
            {
                case 0:
                    // Moves the sprite at once, also in the middle of a line.
                    if (armed) Disarm(sprite);
                    _spritePosition[sprite] = value;
                    if (armed) Arm(sprite);
                    break;
                case 2:
                    Disarm(sprite);
                    _spriteControl[sprite] = value;
                    // The attach bit counts in the odd sprite only.
                    if ((sprite & 1) != 0) SetAttached(sprite >> 1, (value & 0x80) != 0);
                    return;
                case 4:
                    _spriteDataA[sprite] = SpriteBits(value);
                    // A sprite that would be switched on and met at the same time stays off (not in the
                    // Commodore manuals).
                    if (!armed && StartOf(sprite) != ((_lastDot + 2) & _startMask)) Arm(sprite);
                    break;
                default:
                    _spriteDataB[sprite] = SpriteBits(value);
                    break;
            }
            if (armed && StartOf(sprite) == (_lastDot & _startMask)) LoadSprites(1 << sprite);
        }

        private bool ReadSpriteRegister(int offset, bool peek, out ushort value)
        {
            value = 0;
            if (offset != AmigaRegister.CLXDAT) return false;
            value = (ushort)(_collisions | UnusedCollisionBit);
            if (!peek) _collisions = 0;
            return true;
        }

        // What the chip holds for a register of a sprite. Of a wide data word it is the first 16 dots.
        private ushort PeekSpriteRegister(int offset)
        {
            int sprite = (offset - AmigaRegister.SPR0POS) / RegistersOfOneSprite;
            switch (offset & 7)
            {
                case 0: return _spritePosition[sprite];
                case 2: return _spriteControl[sprite];
                case 4: return (ushort)(_spriteDataA[sprite] >> 48);
                case 6: return (ushort)(_spriteDataB[sprite] >> 48);
                default: return 0;
            }
        }

        // A word written to a data register that is wider than it comes on all parts of the data bus.
        private ulong SpriteBits(ushort value) => _spriteWidth == 16 ? (ulong)value << 48 : value * 0x0001_0001_0001_0001UL;

        // A line of a sprite that came in one wide fetch.
        private protected void WriteWideSpriteData(int offset, ulong data)
        {
            int sprite = (offset - AmigaRegister.SPR0POS) / RegistersOfOneSprite;
            if ((offset & 2) != 0)
            {
                _spriteDataB[sprite] = data;
                return;
            }
            _spriteDataA[sprite] = data;
            if ((_armedSprites & (1 << sprite)) == 0) Arm(sprite);
        }

        private void Arm(int sprite)
        {
            _armedSprites |= 1 << sprite;
            _spriteStarts[StartOf(sprite)] |= (byte)(1 << sprite);
            _spritesBusy = true;
        }

        private void Disarm(int sprite)
        {
            _armedSprites &= ~(1 << sprite);
            _spriteStarts[StartOf(sprite)] &= (byte)~(1 << sprite);
        }

        private void SetAttached(int pair, bool on)
        {
            if (on) _attachedPairs |= 1 << pair;
            else _attachedPairs &= ~(1 << pair);
        }

        // Low resolution dots: bits 8 to 1 are in SPRxPOS, bit 0 is in SPRxCTL.
        private int StartOf(int sprite) => (((_spritePosition[sprite] & 0xFF) << 1) | (_spriteControl[sprite] & 1)) & _startMask;

        // SSCAN2 of the advanced chip set takes the highest bit of a sprite's start for something else.
        private protected void CompareHighestStartBit(bool compare)
        {
            int mask = compare ? AllStartBits : AllStartBits >> 1;
            if (mask == _startMask) return;
            int armed = _armedSprites;
            for (int sprite = 0; sprite < SpriteCount; sprite++)
            {
                if ((armed & (1 << sprite)) != 0) Disarm(sprite);
            }
            _startMask = mask;
            for (int sprite = 0; sprite < SpriteCount; sprite++)
            {
                if ((armed & (1 << sprite)) != 0) Arm(sprite);
            }
        }

        // The place in the ring, counted from the start of its low resolution dot, at which the sprite begins.
        private protected virtual int FinePlace(int sprite, int control) => 0;

        // The dots of all sprites at this place.
        private protected int NextSpriteDots()
        {
            int dots = _spriteDots[_spriteDotIndex];
            _spriteDots[_spriteDotIndex] = 0;
            _spriteDotIndex = (_spriteDotIndex + 1) & _spriteRingMask;
            if (_spriteDotsLeft > 0) _spriteDotsLeft--;
            else if (_armedSprites == 0) _spritesBusy = false;
            return dots;
        }

        // Puts the dots of each starting sprite in the ring, over what is left of an earlier start. The
        // first comes one low resolution dot after the counter meets the sprite's position: with $80 it lies
        // on the first dot of a window that starts at $81 (not in the Commodore manuals).
        private protected void LoadSprites(int starting)
        {
            for (int work = starting; work != 0; work &= work - 1)
            {
                int sprite = BitOperations.TrailingZeroCount(work);
                int place = sprite * 2;
                int keep = ~(3 << place);
                ulong low = _spriteDataA[sprite];
                ulong high = _spriteDataB[sprite];
                int first = FinePlace(sprite, _spriteControl[sprite]);
                int repeat = sprite >= _firstWideSprite ? 2 : _spriteRepeat;
                if (first != 0 && _finePlaceHidesFirstDot)
                {
                    low &= ulong.MaxValue >> 1;
                    high &= ulong.MaxValue >> 1;
                }
                int index = _spriteDotIndex + first;
                for (int dot = 0; dot < _spriteWidth; dot += _spriteStep)
                {
                    int two = (int)(low >> 63) | ((int)(high >> 63) << 1);
                    low <<= 1;
                    high <<= 1;
                    if (_spriteStep == 2)
                    {
                        // Two dots for one place: the left one is shown unless it is transparent.
                        if (two == 0) two = (int)(low >> 63) | ((int)(high >> 63) << 1);
                        low <<= 1;
                        high <<= 1;
                    }
                    for (int again = 0; again < repeat; again++, index++)
                    {
                        int at = index & _spriteRingMask;
                        _spriteDots[at] = (ushort)((_spriteDots[at] & keep) | (two << place));
                    }
                }
                // One more than the sprite has, so that the dot after the last one is seen to be empty.
                _spriteDotsLeft = Math.Max(_spriteDotsLeft, first + (_spriteWidth * repeat / _spriteStep) + 1);
            }
        }

        // The sprites whose counter is met at this dot start.
        private protected void StartSprites(int dot)
        {
            int starting = _spriteStarts[dot & _startMask];
            if (starting != 0) LoadSprites(starting);
        }

        // The colour number (1 to 15) of the sprite in front and which kind of sprite it is, or 0 when no
        // sprite is in front of the planes. Place: how many sprite pairs are in front of the planes here.
        private protected int FrontSprite(int place, int sprites)
        {
            // Only the pairs before the playfield's place are seen; from 4 on that is all of them.
            int seen = place >= 4 ? sprites : sprites & ((1 << (place * 4)) - 1);
            if (seen == 0) return 0;

            int pair = BitOperations.TrailingZeroCount(seen) >> 2;
            int dots = (seen >> (pair * 4)) & 15;
            if ((_attachedPairs & (1 << pair)) != 0) return FromOddSprite | FromAttachedPair | dots;
            int even = dots & 3;
            return even != 0 ? FromEvenSprite | (pair * 4) | even : FromOddSprite | (pair * 4) | (dots >> 2);
        }

        // ENSP (bits 15 to 12) lets the odd sprite of a pair count, ENBP (11 to 6) says which planes count
        // and MVBP (5 to 0) which value they must have.
        private void SetCollisionControl(ushort value)
        {
            _collisionPlanes = (value >> 6) & 63;
            _collisionMatch = value & 63;
            _collisionSprites = 0x3333;
            for (int pair = 0; pair < 4; pair++)
            {
                if ((value & (0x1000 << pair)) != 0) _collisionSprites |= 0xC << (pair * 4);
            }
        }

        private protected void CollidePlanes(int first, int second)
        {
            if (((first ^ _collisionMatch) & _collisionPlanes) == 0 || ((second ^ _collisionMatch) & _collisionPlanes) == 0) _collisions |= PlanesCollided;
        }

        // With one playfield the odd planes count only where the even ones match too (not in the Commodore
        // manuals).
        private protected void CollideSprites(int pixel, int sprites, bool twoPlayfields)
        {
            int dots = sprites & _collisionSprites;
            if (dots == 0) return;
            int pairs = ((dots & 0x000F) != 0 ? 1 : 0) | ((dots & 0x00F0) != 0 ? 2 : 0) | ((dots & 0x0F00) != 0 ? 4 : 0) | ((dots & 0xF000) != 0 ? 8 : 0);
            int wrong = (pixel ^ _collisionMatch) & _collisionPlanes;
            bool even = (wrong & EvenPlanes) == 0;
            bool odd = (wrong & OddPlanes) == 0 && (even || twoPlayfields);
            _collisions |= s_pairCollisions[pairs] | (even ? pairs << 5 : 0) | (odd ? pairs << 1 : 0);
        }
    }
}
