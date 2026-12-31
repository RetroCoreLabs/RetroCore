//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Commodore.Agnus;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Denise
{
    /// <summary>
    /// Denise 8373, the picture chip of the enhanced chip set (Amiga 3000, 500 Plus and 600): Denise 8362 with dots of 35 ns,
    /// a black border, a window that can begin and end anywhere on the line, and an identity.
    /// </summary>
    /// <remarks>
    /// Not built: the genlock bits. Sources: Amiga Hardware Reference Manual, appendix C; what that leaves open is in
    /// "Not in the Commodore documents" of the Amiga hardware pages about Denise.
    /// </remarks>
    [Chip(7093790,
        Name = "Denise 8373",
        Description = "Amiga video, enhanced chip set",
        Manufacturer = "Commodore",
        PartNumber = "8373",
        Year = 1990)]
    [ChipIndirectRegisterMap(typeof(EnhancedDeniseRegister), RegisterWidthBytes = 2)]
    public sealed class Denise8373 : TwelveBitDenise
    {
        // The manual gives the low byte. The high byte has no driver and reads as 1s.
        private const ushort Identity = 0xFFFC;

        private const int SuperHighResolution = 0x0040;
        private const int BorderBitsOn = 0x0001;
        private const int HalfBrightOff = 0x0200;
        private const int BlackBorder = 0x20;
        private const int BlankFromRegisters = 0x01;

        // Only these take part in super high resolution, and have the finer place on the line.
        private const int FineSprites = 4;
        private const int FineSpriteDots = 0x00FF;

        private ushort _control3;

        /// <summary>
        /// Creates the chip.
        /// </summary>
        /// <param name="beam">
        /// The beam position from Agnus.
        /// </param>
        public Denise8373(AmigaBeam beam) : base("Denise 8373", beam, halfSpriteDots: true)
        {
            Reset();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _control3 = 0;
            _superHigh = false;
            base.Reset();
            ShapeSprites();
        }

        private protected override bool IsSuperHigh => _superHigh;

        private protected override bool HasOwnBlank => HasBorderBit(BlankFromRegisters);

        private protected override bool HasBlackBorder => HasBorderBit(BlackBorder);

        private protected override bool HasHalfBright => (_control2 & HalfBrightOff) == 0;

        // The bits of BPLCON3 only count with bit 0 of BPLCON0.
        private bool HasBorderBit(int bit) => (_control0 & BorderBitsOn) != 0 && (_control3 & bit) != 0;

        /// <inheritdoc/>
        public override bool ReadRegister(int offset, bool peek, out ushort value)
        {
            if (offset != AmigaRegister.LISAID) return base.ReadRegister(offset, peek, out value);
            value = Identity;
            return true;
        }

        private protected override ushort PeekWriteOnly(int offset) =>
            offset == AmigaRegister.BPLCON3 && !IsLate(offset) ? _control3 : base.PeekWriteOnly(offset);

        private protected override bool IsOwnRegister(int offset) =>
            offset is AmigaRegister.BPLCON3 or AmigaRegister.DIWHIGH or AmigaRegister.HBSTRT or AmigaRegister.HBSTOP;

        private protected override void WriteControl(int offset, ushort value)
        {
            switch (offset)
            {
                case AmigaRegister.BPLCON0:
                    _superHigh = (value & SuperHighResolution) != 0;
                    base.WriteControl(offset, value);
                    ShapeSprites();
                    if (_superHigh) WidenRow();
                    ChooseBorder();
                    break;
                case AmigaRegister.BPLCON3:
                    _control3 = value;
                    ChooseBorder();
                    break;
                case AmigaRegister.HBSTRT:
                case AmigaRegister.HBSTOP:
                    SetBlank(offset, value);
                    break;
                // Each of the two takes back what DIWHIGH said about both ends (manual, appendix C, "Display Window
                // Specification").
                case AmigaRegister.DIWSTRT:
                    base.WriteControl(offset, value);
                    _windowStop |= 0x100;
                    break;
                case AmigaRegister.DIWSTOP:
                    base.WriteControl(offset, value);
                    _windowStart &= 0xFF;
                    break;
                case AmigaRegister.DIWHIGH:
                    _windowStart = (_windowStart & 0xFF) | ((value & 0x20) << 3);
                    _windowStop = (_windowStop & 0xFF) | ((value & 0x2000) >> 5);
                    break;
                default:
                    base.WriteControl(offset, value);
                    break;
            }
        }

        // The ring has a place for each 70 ns. A sprite dot is 140 ns wide, and in super high resolution 70 ns for the
        // sprites that are seen there.
        private void ShapeSprites()
        {
            _spriteRepeat = _superHigh ? 1 : 2;
            _firstWideSprite = FineSprites;
            _finePlaceHidesFirstDot = !_superHigh;
        }

        // SPRxCTL bit 4: 70 ns to the right.
        private protected override int FinePlace(int sprite, int control) => sprite < FineSprites ? (control >> 4) & 1 : 0;

        // Two dots that are 70 ns apart are looked up together: the number of the later one times 4 plus that of the
        // earlier one is a colour register. Of each part of that colour the upper two bits are for the earlier dot and the
        // lower two for the later one. The manual gives the table to load, not which dots make a pair.
        private protected override void PaintSuperHigh(int target, long made)
        {
            if ((made & WindowDot) == 0 && HasBlackBorder)
            {
                PutDot(target, Black, Black);
                PutDot(target + 1, Black, Black);
                return;
            }
            int early = (int)(made >> EarlySprites) & 0xFFFF;
            int late = (int)(made >> LateSprites) & 0xFFFF;
            int dots = (int)made & 0xFF;
            // Under a sprite dot the planes count as 0, and under one in the second half in the whole 140 ns.
            int planes = late != 0 ? 0 : early != 0 ? dots & 0xF0 : dots;
            int even = ColorRegister((planes & 3) | ((planes >> 2) & 0x0C));
            int odd = ColorRegister(((planes >> 2) & 3) | ((planes >> 4) & 0x0C));
            uint first = Upper(even);
            uint second = Upper(odd);
            uint third = Upper(even << 2);
            uint fourth = Upper(odd << 2);
            if ((early | late) != 0)
            {
                int one = SpriteAt(dots & 3, early);
                int two = SpriteAt((dots >> 2) & 3, early);
                int three = SpriteAt((dots >> 4) & 3, late);
                int four = SpriteAt((dots >> 6) & 3, late);
                int color = ColorRegister(FirstSpriteColor | EarlyNumber(one != 0 ? one : two) | (LateNumber(three != 0 ? three : four) << 2));
                if (one != 0) first = Upper(color);
                if (two != 0) second = Upper(color);
                if (three != 0) third = Upper(color << 2);
                if (four != 0) fourth = Upper(color << 2);
            }
            PutDot(target, first, second);
            PutDot(target + 1, third, fourth);
        }

        // The upper two bits of each part of a colour, as 8 bits.
        private static uint Upper(int color)
        {
            uint parts = (uint)(((color & 0xC00) << 8) | ((color & 0x0C0) << 4) | (color & 0x00C));
            return Black | (parts << 4) | (parts << 2) | parts | (parts >> 2);
        }

        // Nonzero when a sprite is seen at a dot with this number from the planes.
        private int SpriteAt(int number, int sprites) => FrontSprite(PlaceOfPlanes(number), sprites & FineSpriteDots);

        // All sprites have the same four colours here. Of an attached pair the number of the even sprite counts, or that of
        // the odd one where the even one is empty; in the first half the two are put on top of each other.
        private static int LateNumber(int front)
        {
            int even = front & 3;
            return even != 0 || (front & FromAttachedPair) == 0 ? even : (front >> 2) & 3;
        }

        private static int EarlyNumber(int front) =>
            (front & FromAttachedPair) != 0 ? (front | (front >> 2)) & 3 : front & 3;
    }
}
