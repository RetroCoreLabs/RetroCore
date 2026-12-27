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
    public sealed partial class Denise8362
    {
        private const int SpriteCount = 8;
        private const int SpriteWidth = 16;
        private const int RegistersOfOneSprite = 8;

        // Sprites have colours 16 to 31, four for each pair.
        private const int FirstSpriteColor = 16;

        // The planes of playfield 1 (1, 3, 5) and playfield 2 (2, 4, 6) in a dot's number.
        private const int OddPlanes = 0x15;
        private const int EvenPlanes = 0x2A;

        // CLXDAT bit 0, and the bit that no overlap uses and that reads as 1 (not in the Commodore manuals).
        private const int PlanesCollided = 0x0001;
        private const int UnusedCollisionBit = 0x8000;

        // CLXDAT bits 9 to 14 for each set of sprite pairs that have a dot in the same place. Bit n of the
        // index is pair n.
        private static readonly ushort[] s_pairCollisions = MakePairCollisions();

        private readonly ushort[] _spritePosition = new ushort[SpriteCount];
        private readonly ushort[] _spriteControl = new ushort[SpriteCount];
        private readonly ushort[] _spriteDataA = new ushort[SpriteCount];
        private readonly ushort[] _spriteDataB = new ushort[SpriteCount];

        // The armed sprites that start at each dot number, one bit each.
        private readonly byte[] _spriteStarts = new byte[512];

        // The sprite dots still to come: a ring, so that a sprite may run on over the end of the line. Two
        // bits for each sprite, sprite 0 lowest.
        private readonly ushort[] _spriteDots = new ushort[32];

        private int _spriteDotIndex;
        private int _spriteDotsLeft;
        private int _spriteDotsBefore;
        private int _armedSprites;
        private int _attachedPairs;

        // False while no sprite is armed and none is being shown, which is nearly always: one question for
        // each dot is then all that sprites cost.
        private bool _spritesBusy;

        private int _collisions;
        private int _collisionPlanes;
        private int _collisionMatch;
        private int _collisionSprites;

        private int PlaceOfPlayfield1 => _control2 & 7;

        private int PlaceOfPlayfield2 => (_control2 >> 3) & 7;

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
                    _spriteDataA[sprite] = value;
                    // A sprite that would be switched on and met at the same time stays off (not in the
                    // Commodore manuals).
                    if (!armed && StartOf(sprite) != _lastDot + 2) Arm(sprite);
                    break;
                default:
                    _spriteDataB[sprite] = value;
                    break;
            }
            if (armed && StartOf(sprite) == _lastDot) LoadSprites(1 << sprite);
        }

        private bool ReadSpriteRegister(int offset, bool peek, out ushort value)
        {
            value = 0;
            if (offset != AmigaRegister.CLXDAT) return false;
            value = (ushort)(_collisions | UnusedCollisionBit);
            if (!peek) _collisions = 0;
            return true;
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
        private int StartOf(int sprite) => ((_spritePosition[sprite] & 0xFF) << 1) | (_spriteControl[sprite] & 1);

        // The dots of all sprites at this place.
        private int NextSpriteDots()
        {
            int dots = _spriteDots[_spriteDotIndex];
            _spriteDots[_spriteDotIndex] = 0;
            _spriteDotIndex = (_spriteDotIndex + 1) & 31;
            if (_spriteDotsLeft > 0) _spriteDotsLeft--;
            else if (_armedSprites == 0) _spritesBusy = false;
            return dots;
        }

        // Puts sixteen dots of each starting sprite in the ring, over what is left of an earlier start. The
        // first comes one low resolution dot after the counter meets the sprite's position: with $80 it lies
        // on the first dot of a window that starts at $81 (not in the Commodore manuals).
        private void LoadSprites(int starting)
        {
            for (int work = starting; work != 0; work &= work - 1)
            {
                int sprite = BitOperations.TrailingZeroCount(work);
                int place = sprite * 2;
                int keep = ~(3 << place);
                int low = _spriteDataA[sprite];
                int high = _spriteDataB[sprite] << 1;
                for (int i = 0; i < SpriteWidth; i++)
                {
                    int two = ((low >> (15 - i)) & 1) | ((high >> (15 - i)) & 2);
                    int index = (_spriteDotIndex + i) & 31;
                    _spriteDots[index] = (ushort)((_spriteDots[index] & keep) | (two << place));
                }
            }
            // One more than the sprite has, so that the dot after the last one is seen to be empty.
            _spriteDotsLeft = SpriteWidth + 1;
        }

        // One low resolution dot of sprites over the one or two dots of the planes. The colour kept for
        // hold-and-modify is that of the planes, so it is not touched here.
        private void DrawSprites(int target, int first, int second, int sprites)
        {
            int color = SpriteColor(first, sprites);
            if (color != 0) _drawing[target] = _palette[color];
            if (second != first) color = SpriteColor(second, sprites);
            if (color != 0) _drawing[target + 1] = _palette[color];
        }

        // The colour register of the sprite in front, or 0 when no sprite is in front of the planes.
        private int SpriteColor(int pixel, int sprites)
        {
            int place = PlaceOfPlanes(pixel);
            // Only the pairs before the playfield's place are seen; from 4 on that is all of them.
            int seen = place >= 4 ? sprites : sprites & ((1 << (place * 4)) - 1);
            if (seen == 0) return 0;

            int pair = BitOperations.TrailingZeroCount(seen) >> 2;
            int dots = (seen >> (pair * 4)) & 15;
            if ((_attachedPairs & (1 << pair)) != 0) return FirstSpriteColor + dots;
            int even = dots & 3;
            return FirstSpriteColor + (pair * 4) + (even != 0 ? even : dots >> 2);
        }

        // How many sprite pairs are in front of the planes at this dot. One playfield uses the place of
        // playfield 2; with two, the one that is seen there counts.
        private int PlaceOfPlanes(int pixel)
        {
            if (pixel == 0) return 4;
            if (_colorMode != ColorMode.DualPlayfield) return PlaceOfPlayfield2;
            bool twoInFront = (_control2 & 0x40) != 0;
            bool two = (pixel & EvenPlanes) != 0 && (twoInFront || (pixel & OddPlanes) == 0);
            return two ? PlaceOfPlayfield2 : PlaceOfPlayfield1;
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

        private void CollidePlanes(int first, int second)
        {
            if (((first ^ _collisionMatch) & _collisionPlanes) == 0 || ((second ^ _collisionMatch) & _collisionPlanes) == 0) _collisions |= PlanesCollided;
        }

        private void CollideSprites(int pixel, int sprites)
        {
            int dots = sprites & _collisionSprites;
            if (dots == 0) return;
            int pairs = ((dots & 0x000F) != 0 ? 1 : 0) | ((dots & 0x00F0) != 0 ? 2 : 0) | ((dots & 0x0F00) != 0 ? 4 : 0) | ((dots & 0xF000) != 0 ? 8 : 0);
            int wrong = (pixel ^ _collisionMatch) & _collisionPlanes;
            bool even = (wrong & EvenPlanes) == 0;
            // With one playfield the odd planes count only where the even ones match too (not in the
            // Commodore manuals).
            bool odd = (wrong & OddPlanes) == 0 && (even || _colorMode == ColorMode.DualPlayfield);
            _collisions |= s_pairCollisions[pairs] | (even ? pairs << 5 : 0) | (odd ? pairs << 1 : 0);
        }

        // A sprite dot just left of the window is compared once with planes that are all 0 (not in the
        // Commodore manuals).
        private void CollideAtWindowStart()
        {
            if (_spriteDotsBefore != 0) CollideSprites(0, _spriteDotsBefore);
        }
    }
}
