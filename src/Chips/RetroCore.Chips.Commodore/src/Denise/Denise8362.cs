//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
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
    /// The picture buffer holds high resolution dots and both lines of an interlaced picture; a
    /// picture without interlace has each line twice. Sources: Amiga Hardware Reference Manual, chapters
    /// 3, 4 and 7 and appendix A.
    /// </remarks>
    [Chip(7093790,
        Name = "Denise 8362",
        Description = "Amiga video, original chip set",
        Manufacturer = "Commodore",
        PartNumber = "8362",
        Year = 1985)]
    public sealed partial class Denise8362 : DisplayChipBase, IAmigaRegisterTarget
    {
        /// <summary>
        /// Width of the picture in high resolution dots, border included.
        /// </summary>
        public const int PictureWidth = (LastClock - FirstClock + 1) * 4;

        /// <summary>
        /// Height of the picture in lines, both halves of an interlaced picture.
        /// </summary>
        public const int PictureHeight = (AmigaBeam.ShortFrameLines - FirstPictureLine) * 2;

        /// <summary>
        /// The first line shown: the one after the vertical blank.
        /// </summary>
        public const int FirstPictureLine = AmigaBeam.LastBlankLine + 1;

        // The horizontal blank covers counts $0F to $35 (manual, chapter 2). A line on the screen runs
        // from the end of one blank to the start of the next, so it goes on into the next count from 0.
        private const int FirstClock = 0x36;
        private const int LastClock = AmigaBeam.LineClocks + 0x0E;

        // In count H the dots 2H - 8 and 2H - 7 are drawn. A colour written in H is seen from the first of
        // them on; the other registers work one colour clock later (see _late), from dot 2H - 6 on. A plane
        // word is loaded at the end of a dot, so the word whose last plane arrives in slot $43 begins at
        // dot $81, the normal window start, as the manual's "Telling the System How to Fetch and Display
        // Data" asks for. The other numbers are not in the Commodore manuals.
        private const int DotOffset = 8;

        // The dot counter goes from 455 to 2, not to 0, after the strobe of the new line (not in the
        // Commodore manuals). So a window or a sprite at 0 or 1 never starts.
        private const int CounterRestartsAt = 5;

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

        private readonly AmigaBeam _beam;
        private readonly uint[] _drawing = new uint[PictureWidth * PictureHeight];
        private readonly ushort[] _colors = new ushort[32];
        private readonly uint[] _palette = new uint[64];
        private readonly ushort[] _data = new ushort[6];
        private readonly ushort[] _waiting = new ushort[6];

        private ushort _control0;
        private ushort _control1;
        private ushort _control2;
        private ColorMode _colorMode;

        // The shift registers of planes 1, 3, 5 and of 2, 4, 6: four bits for each dot, the next dot in the
        // highest four, the lowest plane in bit 0. Six registers in two words are shifted in two steps
        // instead of twelve, for each dot of the picture.
        private ulong _oddDots;
        private ulong _evenDots;
        private int _windowStart;
        private int _windowStop;
        private bool _windowOpen;
        private bool _lineHasData;
        private bool _oddWaiting;
        private bool _evenWaiting;
        private int _row;
        private uint _heldColor;

        // The last dot drawn, as the dot counter counts.
        private int _lastDot;

        // What the two dots of this clock were made of: plane numbers in bits 0 to 5 and 6 to 11, sprite
        // dots in bits 12 to 27, bit 28 for a dot of the window. And the held colour before them.
        private int _dotsBefore;
        private int _dotsLast;
        private uint _heldBefore;

        // The one register write that still has to take effect, and the count in which it came. A slot
        // carries one word, so there is never more than one.
        private bool _late;
        private int _lateClock;
        private int _lateRegister;
        private ushort _lateValue;

        /// <summary>
        /// Creates the chip.
        /// </summary>
        /// <param name="beam">
        /// The beam position from Agnus.
        /// </param>
        public Denise8362(AmigaBeam beam) : base(0xDFF000, 0x200, "Denise 8362")
        {
            _beam = beam ?? throw new ArgumentNullException(nameof(beam));
            Framebuffer = new uint[PictureWidth * PictureHeight];
            _capabilities = new DisplayCapabilities
            {
                Width = PictureWidth,
                Height = PictureHeight,
                XFactor = 1,
                YFactor = 1,
                ScaleFactor = 1,
                RefreshRate = 50,
                ColorDepth = 32,
                DisplayName = "Amiga",
                Type = DisplayType.Primary,
                IsActive = true,
                VideoMode = "PAL",
                RenderingMode = DisplayRenderingMode.Pixel
            };
            Reset();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _control0 = 0;
            _control1 = 0;
            _control2 = 0;
            ChooseColorMode();
            _windowOpen = false;
            _lineHasData = false;
            _oddWaiting = false;
            _evenWaiting = false;
            _row = -1;
            _oddDots = 0;
            _evenDots = 0;
            _late = false;
            _lastDot = 0;
            // The colour registers hold no known value after power-on; black is as good as any.
            Array.Clear(_colors);
            for (int i = 0; i < _palette.Length; i++) _palette[i] = 0xFF000000;
            ResetSprites();
            ResetPorts();
            _heldColor = 0xFF000000;
        }

        /// <summary>
        /// Not used: the registers are reached through <see cref="AmigaRegisterBus"/>.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <returns>
        /// Always <c>$FF</c>.
        /// </returns>
        public override byte Read(uint address) => 0xFF;

        /// <summary>
        /// Not used: the registers are reached through <see cref="AmigaRegisterBus"/>.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public override void Write(uint address, byte value)
        {
        }

        /// <inheritdoc/>
        public void WriteRegister(int offset, ushort value)
        {
            if (offset >= AmigaRegister.COLOR00 && offset <= AmigaRegister.COLOR31)
            {
                SetColor((offset - AmigaRegister.COLOR00) >> 1, value);
                // The processor writes after this chip's Tick, the copper before it. Both have the same slot.
                if (_lastDot == DotOf(_beam.Horizontal) + 1) PaintAgain();
                return;
            }
            // The write of an earlier slot comes first.
            if (_late) TakeEffect();
            if (offset > AmigaRegister.BPL1DAT && offset <= AmigaRegister.BPL6DAT)
            {
                // Seen only when the word of plane 1 comes, so there is nothing to wait for.
                _data[(offset - AmigaRegister.BPL1DAT) >> 1] = value;
                return;
            }
            switch (offset)
            {
                case AmigaRegister.BPL1DAT:
                case AmigaRegister.BPLCON0:
                case AmigaRegister.BPLCON1:
                case AmigaRegister.BPLCON2:
                case AmigaRegister.DIWSTRT:
                case AmigaRegister.DIWSTOP:
                case AmigaRegister.CLXCON:
                case >= AmigaRegister.SPR0POS and <= AmigaRegister.SPR7DATB:
                    _late = true;
                    _lateClock = _beam.Horizontal;
                    _lateRegister = offset;
                    _lateValue = value;
                    break;
                case AmigaRegister.CLXDAT:
                    // Using the address is enough: a write clears it as a read does (not in the Commodore manuals).
                    _collisions = 0;
                    break;
                default:
                    WritePortRegister(offset, value);
                    break;
            }
        }

        /// <inheritdoc/>
        public bool ReadRegister(int offset, bool peek, out ushort value)
        {
            return ReadPortRegister(offset, out value) || ReadSpriteRegister(offset, peek, out value);
        }

        /// <summary>
        /// One colour clock of picture.
        /// </summary>
        public override void Tick()
        {
            int clock = _beam.Horizontal;
            if (_late && clock != _lateClock) TakeEffect();
            if (clock == FirstClock) StartRow();
            if (clock == LastClock - AmigaBeam.LineClocks + 1)
            {
                // In the blank Denise forgets that there were plane words (not in the Commodore manuals).
                _lineHasData = false;
                // The right edge of the last line is drawn in the first clocks of line 0.
                FinishRow();
                if (_beam.Line == 0) FinishPicture();
            }

            int dot = DotOf(clock);
            int target = TargetOf(clock);
            _heldBefore = _heldColor;
            _dotsBefore = DrawDot(dot, target);
            EndDot(dot);
            _lastDot = dot + 1;
            _dotsLast = DrawDot(_lastDot, target < 0 ? -1 : target + 2);
            EndDot(_lastDot);
        }

        // The first of the two dots of a count.
        private static int DotOf(int clock)
        {
            int dot = (clock << 1) - DotOffset;
            return clock < CounterRestartsAt ? dot + (AmigaBeam.LineClocks * 2) : dot;
        }

        // Its place in the picture, or -1 when it is not on the screen.
        private int TargetOf(int clock)
        {
            if (_row < 0) return -1;
            if (clock >= FirstClock) return (_row * PictureWidth) + ((clock - FirstClock) << 2);
            return clock <= LastClock - AmigaBeam.LineClocks ? (_row * PictureWidth) + ((clock + AmigaBeam.LineClocks - FirstClock) << 2) : -1;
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

        // The 12 bits of a colour register; programs cannot read them back.
        internal int ColorRegister(int index) => _colors[index];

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

        // The waiting register write takes effect.
        private void TakeEffect()
        {
            _late = false;
            ushort value = _lateValue;
            switch (_lateRegister)
            {
                case AmigaRegister.BPL1DAT:
                    _data[0] = value;
                    // Plane 1 always comes last: its word starts all six.
                    StartDots();
                    break;
                case AmigaRegister.BPLCON0:
                    _control0 = value;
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
                case AmigaRegister.CLXCON: SetCollisionControl(value); break;
                default: WriteSpriteRegister(_lateRegister, value); break;
            }
        }

        private void StartDots()
        {
            Array.Copy(_data, _waiting, _data.Length);
            _oddWaiting = true;
            _evenWaiting = true;
        }

        // What the dot counter meets at a dot is seen from the next dot on.
        private void EndDot(int dot)
        {
            if (_oddWaiting || _evenWaiting)
            {
                _lineHasData = true;
                LoadShifters(dot);
            }
            if (_spritesBusy && _spriteStarts[dot] != 0) LoadSprites(_spriteStarts[dot]);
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
                if (_spritesBusy && !_windowOpen) CollideAtWindowStart();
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
            if (sprites != 0) CollideSprites(first, sprites);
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

        private void StartRow()
        {
            int line = _beam.Line - FirstPictureLine;
            if (line < 0 || _beam.Line >= AmigaBeam.ShortFrameLines)
            {
                _row = -1;
                return;
            }
            // The long picture holds the upper line of each pair.
            _row = (line << 1) + (_beam.Interlace && !_beam.LongFrame ? 1 : 0);
        }

        private void FinishRow()
        {
            if (_row < 0) return;
            if (!_beam.Interlace) Array.Copy(_drawing, _row * PictureWidth, _drawing, (_row + 1) * PictureWidth, PictureWidth);
            _row = -1;
        }

        private void FinishPicture()
        {
            Array.Copy(_drawing, Framebuffer!, _drawing.Length);
            HasFrame();
            VSync();
            RecordFrameRendered();
        }
    }
}
