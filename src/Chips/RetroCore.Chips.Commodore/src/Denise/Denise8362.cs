//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Commodore.Agnus;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Denise
{
    /// <summary>
    /// Denise 8362, the picture chip of the original chip set: turns bitplane words into dots and dots
    /// into colours, lays the eight sprites over or under them and notes what touches what.
    /// </summary>
    /// <remarks>
    /// One <see cref="Tick"/> is one colour clock: two low resolution or four high resolution dots.
    /// Sources: Amiga Hardware Reference Manual, chapters 3, 4 and 7 and appendix A.
    /// </remarks>
    [Chip(7093790,
        Name = "Denise 8362",
        Description = "Amiga video, original chip set",
        Manufacturer = "Commodore",
        PartNumber = "8362",
        Year = 1985)]
    [ChipIndirectRegisterMap(typeof(DeniseRegister), RegisterWidthBytes = 2)]
    public sealed class Denise8362 : DeniseBase
    {
        // See _dotsBefore.
        private const int WindowDot = 1 << 28;

        // BPLCON0 and BPLCON2 decide how the number of a dot becomes a colour.
        private enum ColorMode
        {
            Palette,
            PlaneFiveWins,
            HoldAndModify,
            DualPlayfield
        }

        // Eight bits of a plane with three empty bits before each.
        private static readonly uint[] s_spread = MakeSpread();

        private readonly ushort[] _colors = new ushort[32];
        private readonly uint[] _palette = new uint[64];
        private readonly ushort[] _data = new ushort[6];
        private readonly ushort[] _waiting = new ushort[6];

        // Sprites have colours 16 to 31, four for each pair.
        private const int FirstSpriteColor = 16;

        private ColorMode _colorMode;

        // The shift registers of planes 1, 3, 5 and of 2, 4, 6: four bits for each dot, the next dot in the
        // highest four, the lowest plane in bit 0. Six registers in two words are shifted in two steps
        // instead of twelve, for each dot of the picture.
        private ulong _oddDots;
        private ulong _evenDots;
        private int _windowStart;
        private int _windowStop;
        private bool _oddWaiting;
        private bool _evenWaiting;
        private uint _heldColor;

        // What the two dots of this clock were made of: plane numbers in bits 0 to 5 and 6 to 11, sprite
        // dots in bits 12 to 27, bit 28 for a dot of the window. And the held colour before them.
        private int _dotsBefore;
        private int _dotsLast;
        private uint _heldBefore;

        /// <summary>
        /// Creates the chip.
        /// </summary>
        /// <param name="beam">
        /// The beam position from Agnus.
        /// </param>
        public Denise8362(AmigaBeam beam) : base("Denise 8362", beam, spriteRing: 32)
        {
            Reset();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            base.Reset();
            ChooseColorMode();
            _oddWaiting = false;
            _evenWaiting = false;
            _oddDots = 0;
            _evenDots = 0;
            // The colour registers hold no known value after power-on; black is as good as any.
            Array.Clear(_colors);
            for (int i = 0; i < _palette.Length; i++) _palette[i] = 0xFF000000;
            _heldColor = 0xFF000000;
        }

        /// <summary>
        /// One colour clock of picture.
        /// </summary>
        public override void Tick()
        {
            int clock = BeginClock();
            int dot = DotOf(clock);
            int target = TargetOf(clock);
            _heldBefore = _heldColor;
            _dotsBefore = DrawDot(dot, target);
            EndDot(dot);
            _lastDot = dot + 1;
            _dotsLast = DrawDot(_lastDot, target < 0 ? -1 : target + 2);
            EndDot(_lastDot);
        }

        private protected override void WriteColor(int index, ushort value)
        {
            SetColor(index, value);
            // The processor writes after this chip's Tick, the copper before it. Both have the same slot.
            if (_lastDot == DotOf(_beam.Horizontal) + 1) PaintAgain();
        }

        private protected override void WritePlaneWord(int plane, ushort value)
        {
            if (plane < _data.Length) _data[plane] = value;
        }

        private protected override void StartDots(ushort plane1)
        {
            _data[0] = plane1;
            for (int plane = 0; plane < _data.Length; plane++) _waiting[plane] = plane < _planesOnLine ? _data[plane] : (ushort)0;
            _oddWaiting = true;
            _evenWaiting = true;
        }

        private protected override void WriteControl(int offset, ushort value)
        {
            switch (offset)
            {
                case AmigaRegister.BPLCON0:
                    _control0 = value;
                    // Seven planes: Agnus fetches four, Denise shows six. More than four in high resolution: none
                    // (neither is in the Commodore manuals).
                    int planes = (value >> 12) & 7;
                    SetPlaneCount((value & 0x8000) != 0 && planes > 4 ? 0 : planes);
                    ChooseColorMode();
                    break;
                case AmigaRegister.BPLCON1: _control1 = value; break;
                case AmigaRegister.BPLCON2:
                    _control2 = value;
                    ChooseColorMode();
                    break;
                // The ninth bit of the column is 0 for the start and 1 for the stop.
                case AmigaRegister.DIWSTRT: _windowStart = value & 0xFF; break;
                case AmigaRegister.DIWSTOP: _windowStop = (value & 0xFF) | 0x100; break;
            }
        }

        // The two dots of this clock once more, with a colour that came after they were drawn.
        private void PaintAgain()
        {
            int target = TargetOf(_beam.Horizontal);
            if (target < 0) return;
            _heldColor = _heldBefore;
            if (_lastDot - 1 == _windowStart) _heldColor = _palette[0];
            Paint(target, _dotsBefore);
            if (_lastDot == _windowStart) _heldColor = _palette[0];
            Paint(target + 2, _dotsLast);
        }

        internal override int ColorRegister(int index) => _colors[index];

        private protected override ushort PeekColor(int register) => (ushort)_colors[register];

        private protected override ushort PeekPlaneWord(int plane) => plane < _data.Length ? _data[plane] : (ushort)0;

        private static uint ToRgb(int color)
        {
            uint red = (uint)((color >> 8) & 15) * 0x11;
            uint green = (uint)((color >> 4) & 15) * 0x11;
            uint blue = (uint)(color & 15) * 0x11;
            return 0xFF000000 | (red << 16) | (green << 8) | blue;
        }

        private static uint[] MakeSpread()
        {
            uint[] table = new uint[256];
            for (int value = 0; value < table.Length; value++)
            {
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((value & (1 << bit)) != 0) table[value] |= 1u << (bit * 4);
                }
            }
            return table;
        }

        private static ulong Spread(ushort word) => ((ulong)s_spread[word >> 8] << 32) | s_spread[word & 0xFF];

        // Entries 32 to 63 are the same colours at half brightness, for the half-bright mode.
        private void SetColor(int index, ushort value)
        {
            _colors[index] = (ushort)(value & 0xFFF);
            _palette[index] = ToRgb(value);
            _palette[index + 32] = ToRgb((value >> 1) & 0x777);
        }

        // What the dot counter meets at a dot is seen from the next dot on.
        private void EndDot(int dot)
        {
            if (_oddWaiting || _evenWaiting)
            {
                _lineHasData = true;
                LoadShifters(dot);
            }
            if (_spritesBusy) StartSprites(dot);
        }

        // The scroll value of BPLCON1 is compared with the low bits of the dot counter; the words wait
        // for that dot. In high resolution words come every 8 dots, so three bits count.
        private void LoadShifters(int dot)
        {
            int mask = (_control0 & 0x8000) != 0 ? 7 : 15;
            int phase = dot & mask;
            if (_oddWaiting && phase == (_control1 & mask))
            {
                _oddWaiting = false;
                _oddDots = Spread(_waiting[0]) | (Spread(_waiting[2]) << 1) | (Spread(_waiting[4]) << 2);
            }
            if (_evenWaiting && phase == ((_control1 >> 4) & mask))
            {
                _evenWaiting = false;
                _evenDots = Spread(_waiting[1]) | (Spread(_waiting[3]) << 1) | (Spread(_waiting[5]) << 2);
            }
        }

        // One low resolution dot, which is two dots of the buffer. Gives back what it was made of.
        private int DrawDot(int dot, int target)
        {
            int sprites = _spritesBusy ? NextSpriteDots() : 0;

            // The window is a switch; start and stop turn it on and off when the counter meets them.
            if (dot == _windowStart)
            {
                // A sprite dot just left of the window is compared once with planes that are all 0 (not in the
                // Commodore manuals).
                if (_spritesBusy && !_windowOpen && _spriteDotsBefore != 0) CollideSprites(0, _spriteDotsBefore, _colorMode == ColorMode.DualPlayfield);
                _windowOpen = true;
                _heldColor = _palette[0];
            }
            if (dot == _windowStop) _windowOpen = false;

            bool high = (_control0 & 0x8000) != 0;
            int first = NextPixel();
            int second = high ? NextPixel() : first;
            if (_spritesBusy) _spriteDotsBefore = target < 0 ? 0 : sprites;
            if (target < 0) return 0;
            bool window = _windowOpen && _lineHasData;
            int made = window ? first | (second << 6) | (sprites << 12) | WindowDot : 0;
            Paint(target, made);
            if (!window) return made;
            // Once the bit is set it stays until the register is read, so there is nothing more to find.
            if ((_collisions & PlanesCollided) == 0) CollidePlanes(first, second);
            // In high resolution only the first of the two dots is looked at (not in the Commodore manuals).
            if (sprites != 0) CollideSprites(first, sprites, _colorMode == ColorMode.DualPlayfield);
            return made;
        }

        private void Paint(int target, int made)
        {
            if ((made & WindowDot) == 0)
            {
                _drawing[target] = _palette[0];
                _drawing[target + 1] = _palette[0];
                return;
            }
            int first = made & 63;
            int second = (made >> 6) & 63;
            _drawing[target] = ColorOf(first);
            _drawing[target + 1] = (_control0 & 0x8000) != 0 ? ColorOf(second) : _drawing[target];
            int sprites = (made >> 12) & 0xFFFF;
            if (sprites != 0) DrawSprites(target, first, second, sprites);
        }

        private int NextPixel()
        {
            int odd = (int)(_oddDots >> 60);
            int even = (int)(_evenDots >> 60);
            _oddDots <<= 4;
            _evenDots <<= 4;
            // Plane 1 is bit 0 of the dot's number, plane 6 is bit 5.
            return (odd & 1) | ((even & 1) << 1) | ((odd & 2) << 1) | ((even & 2) << 2) | ((odd & 4) << 2) | ((even & 4) << 3);
        }

        // Five or more planes with playfield 2 at a place the manual does not allow (5 to 7): a dot of
        // plane 5 hides the other planes (not in the Commodore manuals).
        private void ChooseColorMode()
        {
            int planes = (_control0 >> 12) & 7;
            if ((_control0 & 0x0400) != 0) _colorMode = ColorMode.DualPlayfield;
            else if ((_control0 & 0x0800) != 0 && planes >= 5) _colorMode = ColorMode.HoldAndModify;
            else if (planes >= 5 && PlaceOfPlayfield2 >= 5) _colorMode = ColorMode.PlaneFiveWins;
            else _colorMode = ColorMode.Palette;
        }

        private uint ColorOf(int pixel)
        {
            switch (_colorMode)
            {
                case ColorMode.Palette: return _palette[pixel];
                case ColorMode.PlaneFiveWins: return _palette[(pixel & 16) != 0 ? 16 : pixel];
                case ColorMode.HoldAndModify: return HoldAndModify(pixel);
                default: return DualPlayfield(pixel);
            }
        }

        // Odd planes make playfield 1 (colours 0-7), even planes playfield 2 (colours 8-15). Colour 0
        // of the one in front lets the other through. A playfield whose own place in BPLCON2 is 5 to 7
        // shows the background colour instead of its own, but still covers the other one (not in the
        // Commodore manuals).
        private uint DualPlayfield(int pixel)
        {
            int one = (pixel & 1) | ((pixel >> 1) & 2) | ((pixel >> 2) & 4);
            int two = ((pixel >> 1) & 1) | ((pixel >> 2) & 2) | ((pixel >> 3) & 4);
            bool twoInFront = (_control2 & 0x40) != 0;
            if (two != 0 && (twoInFront || one == 0)) return _palette[PlaceOfPlayfield2 >= 5 ? 0 : 8 + two];
            return _palette[PlaceOfPlayfield1 >= 5 ? 0 : one];
        }

        // Planes 5 and 6 say: take a colour register, or keep the dot before and change blue, red or
        // green to the value of planes 1 to 4.
        private uint HoldAndModify(int pixel)
        {
            uint value = (uint)(pixel & 15) * 0x11;
            switch (pixel >> 4)
            {
                case 0: _heldColor = _palette[pixel & 15]; break;
                case 1: _heldColor = (_heldColor & 0xFFFFFF00) | value; break;
                case 2: _heldColor = (_heldColor & 0xFF00FFFF) | (value << 16); break;
                default: _heldColor = (_heldColor & 0xFFFF00FF) | (value << 8); break;
            }
            return _heldColor;
        }

        // One low resolution dot of sprites over the one or two dots of the planes. The colour kept for
        // hold-and-modify is that of the planes, so it is not touched here.
        private void DrawSprites(int target, int first, int second, int sprites)
        {
            int front = FrontSprite(PlaceOfPlanes(first), sprites);
            if (front != 0) _drawing[target] = _palette[FirstSpriteColor + (front & SpriteColorBits)];
            if (second != first) front = FrontSprite(PlaceOfPlanes(second), sprites);
            if (front != 0) _drawing[target + 1] = _palette[FirstSpriteColor + (front & SpriteColorBits)];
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
    }
}
