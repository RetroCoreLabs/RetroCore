//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Commodore.Agnus;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Denise
{
    /// <summary>
    /// Lisa 391227, the picture chip of the advanced chip set (Amiga 1200, 4000, CD32): up to eight
    /// bitplanes and 256 colours of 24 bits, hold-and-modify with eight planes, dots of 140, 70 and 35 ns,
    /// and sprites of 16, 32 or 64 dots.
    /// </summary>
    /// <remarks>
    /// One <see cref="Tick"/> is one colour clock, drawn as four dots of 70 ns, or as eight of 35 ns on a line
    /// in super high resolution. A picture with such a line is twice as wide. Not built: BYPASS, the genlock bits and the bits that double the lines.
    /// Sources: AA chip set specification; Amiga Hardware Reference Manual, chapters 3, 4 and 7.
    /// </remarks>
    [Chip(3546895,
        Name = "Lisa 391227",
        Description = "Amiga picture and sprites, advanced chip set",
        Manufacturer = "Commodore",
        PartNumber = "391227",
        Year = 1992)]
    [ChipIndirectRegisterMap(typeof(LisaRegister), RegisterWidthBytes = 2)]
    public sealed class Lisa : FineDotDenise
    {
        private const int Planes = 8;
        private const int ColorCount = 256;

        // What LISAID gives on its low byte; the high byte is 0.
        private const int Identity = 0x00F8;

        private const int BlackBorder = 0x20;
        private const int LowColorHalf = 0x200;
        private const int SpritesInBorder = 0x02;
        private const int HighResolution = 0x8000;
        private const int SuperHighResolution = 0x0040;
        private const int BorderBitsOn = 0x0001;
        private const int BlankFromRegisters = 0x0001;
        private const int SpriteLinesTwice = 0x8000;
        private const uint Black = 0xFF000000;

        // A drawn dot: colour number in bits 0 to 7, that of the second 35 ns dot in bits 8 to 15, sprite dots
        // in bits 16 to 31, and these two.
        private const ulong WindowDot = 1UL << 32;
        private const ulong WindowStarts = 1UL << 33;

        // PF2OF, BPLCON3 bits 12 to 10: what is added to the colour numbers of playfield 2.
        private static readonly byte[] s_playfield2Offsets = { 0, 2, 4, 8, 16, 32, 64, 128 };

        // Eight dots of a plane, one for each byte; the left one is in the lowest byte.
        private static readonly ulong[] s_spread = MakeSpread();

        private enum ColorMode
        {
            Table,
            HoldAndModify6,
            HoldAndModify8
        }

        // Steps of 35 ns after which the widest word (65 dots of 140 ns, 260 steps) is out in every resolution.
        // The count stops here: a program can leave the planes off for minutes, and the number would overflow.
        private const int PastEveryWord = 512;

        // The dots of the odd or of the even planes on their way out. A load replaces them all at once.
        private sealed class Shifter
        {
            // The first plane (0 or 1) of the group.
            public readonly int FirstPlane;

            // One place in front, for a load that begins in the middle of a 70 ns dot, and room for one step
            // of eight behind the widest word.
            public readonly byte[] Dots = new byte[1 + 64 + 8];

            // Where the next dot is, in steps of 35 ns, and the number of dots.
            public int Place;
            public int End;

            // Words are waiting for the scroll position.
            public bool Waiting;

            // The scroll position is met and these are the words that it found: 70 ns dots until the load, or -1. HalfLater: 35 ns more.
            public int LoadIn = -1;
            public bool HalfLater;
            public readonly ulong[] Words = new ulong[Planes / 2];

            public Shifter(int firstPlane)
            {
                FirstPlane = firstPlane;
            }
        }

        private readonly Shifter _odd = new Shifter(0);
        private readonly Shifter _even = new Shifter(1);
        private readonly ulong[] _data = new ulong[Planes];
        private readonly ulong[] _waiting = new ulong[Planes];

        // The colours, and from 256 on the same at half brightness.
        private readonly uint[] _palette = new uint[ColorCount * 2];

        // For each number that the planes give: the colour, and how many sprite pairs are in front of it.
        private readonly ushort[] _colorOf = new ushort[ColorCount];
        private readonly byte[] _placeOf = new byte[ColorCount];
        private int _tablesFor = -1;

        private readonly ulong[] _made = new ulong[4];

        private ushort _control3;
        private ushort _control4;
        private ushort _fetchMode;
        private ColorMode _colorMode;
        private int _wordDots;

        // 2 for low, 1 for high, 0 for super high resolution: a dot is 35 ns shifted left by this.
        private int _dotShift;

        // The window in dots of 70 ns.
        private int _windowStart;
        private int _windowStop;
        private int _windowStartLow;
        private int _windowStopLow;

        private bool _plane1IsWide;
        private bool _loading;
        private uint _heldColor;
        private uint _heldBefore;

        // A colour that is seen from the second 70 ns dot of the next clock on.
        private bool _colorWaits;
        private int _waitingIndex;
        private uint _waitingColor;

        /// <summary>
        /// Creates the chip.
        /// </summary>
        /// <param name="beam">
        /// The beam position from Alice.
        /// </param>
        public Lisa(AmigaBeam beam) : base("Lisa 391227", beam, spriteRing: 256)
        {
            Reset();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            base.Reset();
            _control3 = 0x0C00;
            _control4 = 0x0011;
            _fetchMode = 0;
            _windowStartLow = 0;
            _windowStopLow = 0;
            _windowStart = 0;
            _windowStop = 0;
            _plane1IsWide = false;
            _loading = false;
            Clear(_odd);
            Clear(_even);
            Array.Clear(_data);
            Array.Clear(_made);
            _colorWaits = false;
            // The colour registers hold no known value after power-on; black is as good as any.
            Array.Fill(_palette, Black);
            _heldColor = Black;
            ControlChanged();
        }

        private protected override bool IsSuperHigh => _dotShift == 0;

        // EXTBLKEN. BPLCON3 only counts with ECSENA of BPLCON0.
        private protected override bool HasOwnBlank => (_control0 & BorderBitsOn) != 0 && (_control3 & BlankFromRegisters) != 0;

        /// <summary>
        /// One colour clock of picture.
        /// </summary>
        public override void Tick()
        {
            int clock = BeginClock();
            int dot = DotOf(clock);
            int target = TargetOf(clock);
            _lastDot = dot + 1;
            MakeDot(dot, 0, target >= 0);
            MakeDot(dot + 1, 2, target >= 0);
            if (target < 0)
            {
                if (_colorWaits) TakeWaitingColor();
                _heldColor = _palette[0];
                return;
            }
            Paint(target, _made[0]);
            _heldBefore = _heldColor;
            if (_colorWaits) TakeWaitingColor();
            PaintRest(target);
        }

        /// <summary>
        /// Takes a fetch of 32 or 64 bits from Alice.
        /// </summary>
        /// <param name="offset">
        /// Offset of the data register from <c>$DFF000</c>.
        /// </param>
        /// <param name="data">
        /// The fetched bits, the first one in bit 63.
        /// </param>
        public void WriteWide(int offset, ulong data)
        {
            FinishLateWrite();
            if (offset >= AmigaRegister.SPR0POS)
            {
                WriteWideSpriteData(offset, data);
                return;
            }
            _data[(offset - AmigaRegister.BPL1DAT) >> 1] = data;
            if (offset != AmigaRegister.BPL1DAT) return;
            _plane1IsWide = true;
            WriteLate(offset, 0);
        }

        /// <inheritdoc/>
        public override bool ReadRegister(int offset, bool peek, out ushort value)
        {
            if (offset == AmigaRegister.LISAID)
            {
                value = Identity;
                return true;
            }
            // RDRAM, bit 8 of BPLCON2: the colour registers can be read.
            if (offset >= AmigaRegister.COLOR00 && offset <= AmigaRegister.COLOR31 && (_control2 & 0x100) != 0)
            {
                value = (ushort)TwelveBits(ColorIndex((offset - AmigaRegister.COLOR00) >> 1), low: (_control3 & LowColorHalf) != 0);
                return true;
            }
            return base.ReadRegister(offset, peek, out value);
        }

        internal override int ColorRegister(int index) => TwelveBits(index, low: false);

        private protected override ushort PeekWriteOnly(int offset)
        {
            // A wide fetch is in the holding register at once; the late write that goes with it carries no word.
            if (offset == AmigaRegister.BPL1DAT && _plane1IsWide) return PeekPlaneWord(0);
            if (IsLate(offset)) return base.PeekWriteOnly(offset);
            switch (offset)
            {
                case AmigaRegister.BPLCON3: return _control3;
                case AmigaRegister.BPLCON4: return _control4;
                case AmigaRegister.FMODE: return _fetchMode;
                default: return base.PeekWriteOnly(offset);
            }
        }

        // The colour that a program wrote last is not in the table yet for one dot.
        private protected override ushort PeekColor(int register)
        {
            int index = ColorIndex(register);
            uint color = _colorWaits && _waitingIndex == index ? _waitingColor : _palette[index];
            return (ushort)HalvesOf((int)color, low: (_control3 & LowColorHalf) != 0);
        }

        private protected override ushort PeekPlaneWord(int plane) => (ushort)(_data[plane] >> 48);

        // The high or the low halves of the three parts of a colour.
        private int TwelveBits(int index, bool low) => HalvesOf((int)_palette[index], low);

        private static int HalvesOf(int color, bool low)
        {
            color >>= low ? 0 : 4;
            return ((color >> 8) & 0xF00) | ((color >> 4) & 0x0F0) | (color & 0x00F);
        }

        // BANK, bits 15 to 13 of BPLCON3, picks 32 of the 256 colours.
        private int ColorIndex(int register) => ((_control3 >> 13) << 5) | register;

        private static void Clear(Shifter shifter)
        {
            Array.Clear(shifter.Dots);
            shifter.Place = 0;
            shifter.End = 0;
            shifter.Waiting = false;
            shifter.LoadIn = -1;
        }

        private static ulong[] MakeSpread()
        {
            ulong[] table = new ulong[256];
            for (int value = 0; value < table.Length; value++)
            {
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((value & (0x80 >> bit)) != 0) table[value] |= 1UL << (bit * 8);
                }
            }
            return table;
        }

        // LOCT, bit 9 of BPLCON3: 0 writes the high half of each colour part and copies it to the low half,
        // 1 writes the low half alone.
        private protected override void WriteColor(int index, ushort value)
        {
            FinishLateWrite();
            if (_colorWaits) TakeWaitingColor();
            int at = ColorIndex(index);
            uint parts = (uint)(((value & 0xF00) << 8) | ((value & 0x0F0) << 4) | (value & 0x00F));
            uint color = (_control3 & LowColorHalf) == 0
                ? Black | (parts << 4) | parts
                : (_palette[at] & 0xFFF0F0F0) | parts;

            // A colour is seen one 70 ns dot later than on the older chips (not in the Commodore documents).
            // The processor writes after this chip's Tick, the copper before it. Both have the same slot.
            if (_lastDot != DotOf(_beam.Horizontal) + 1)
            {
                _colorWaits = true;
                _waitingIndex = at;
                _waitingColor = color;
                return;
            }
            SetColor(at, color);
            int target = TargetOf(_beam.Horizontal);
            if (target < 0) return;
            _heldColor = _heldBefore;
            PaintRest(target);
        }

        private void TakeWaitingColor()
        {
            _colorWaits = false;
            SetColor(_waitingIndex, _waitingColor);
        }

        private void SetColor(int index, uint color)
        {
            _palette[index] = color;
            _palette[index + ColorCount] = Black | ((color >> 1) & 0x7F7F7F);
        }

        // A word on a data register that is wider comes on all parts of the data bus.
        private static ulong OnAllLines(ushort value) => value * 0x0001_0001_0001_0001UL;

        private protected override void WritePlaneWord(int plane, ushort value) => _data[plane] = OnAllLines(value);

        private protected override void StartDots(ushort plane1)
        {
            if (!_plane1IsWide) _data[0] = OnAllLines(plane1);
            _plane1IsWide = false;
            Array.Copy(_data, _waiting, Planes);
            _odd.Waiting = true;
            _even.Waiting = true;
        }

        private protected override bool IsOwnRegister(int offset)
        {
            return offset is AmigaRegister.BPLCON3 or AmigaRegister.BPLCON4 or AmigaRegister.CLXCON2 or AmigaRegister.DIWHIGH or AmigaRegister.FMODE
                or AmigaRegister.HBSTRT or AmigaRegister.HBSTOP;
        }

        private protected override void WriteControl(int offset, ushort value)
        {
            switch (offset)
            {
                case AmigaRegister.BPLCON0: _control0 = value; break;
                case AmigaRegister.BPLCON1: _control1 = value; return;
                case AmigaRegister.BPLCON2: _control2 = value; break;
                case AmigaRegister.BPLCON3: _control3 = value; break;
                case AmigaRegister.BPLCON4: _control4 = value; break;
                case AmigaRegister.FMODE:
                    _fetchMode = value;
                    CompareHighestStartBit((value & SpriteLinesTwice) == 0);
                    break;
                case AmigaRegister.HBSTRT:
                case AmigaRegister.HBSTOP:
                    SetBlank(offset, value);
                    return;
                case AmigaRegister.CLXCON2:
                    // Planes 8 and 7: bits 7 and 6 say which count, bits 1 and 0 which value they must have.
                    _collisionPlanes = (_collisionPlanes & 0x3F) | (value & 0xC0);
                    _collisionMatch = (_collisionMatch & 0x3F) | ((value & 3) << 6);
                    return;
                case AmigaRegister.DIWSTRT:
                    _windowStartLow = value & 0xFF;
                    WindowFromLowParts();
                    return;
                case AmigaRegister.DIWSTOP:
                    _windowStopLow = value & 0xFF;
                    WindowFromLowParts();
                    return;
                case AmigaRegister.DIWHIGH:
                    // The ninth bits and the 70 ns steps. The 35 ns steps are left out.
                    _windowStart = ((_windowStartLow | ((value & 0x20) << 3)) << 1) | ((value >> 4) & 1);
                    _windowStop = ((_windowStopLow | ((value & 0x2000) >> 5)) << 1) | ((value >> 12) & 1);
                    return;
            }
            ControlChanged();
        }

        // Without DIWHIGH the ninth bit of the column is 0 for the start and 1 for the stop.
        private void WindowFromLowParts()
        {
            _windowStart = _windowStartLow << 1;
            _windowStop = (_windowStopLow | 0x100) << 1;
        }

        private void ControlChanged()
        {
            int shift = (_control0 & SuperHighResolution) != 0 ? 0 : (_control0 & HighResolution) != 0 ? 1 : 2;
            if (shift != _dotShift)
            {
                // The dots that are on their way go on with the new width.
                _odd.Place = (_odd.Place >> _dotShift) << shift;
                _even.Place = (_even.Place >> _dotShift) << shift;
                _dotShift = shift;
                if (shift == 0) WidenRow();
            }
            int width = _fetchMode & 3;
            _wordDots = width == 0 ? 16 : width == 3 ? 64 : 32;

            // More planes than the width of a fetch leaves room for: none is shown (not in the Commodore documents).
            int planes = (_control0 & 0x10) != 0 ? 8 : (_control0 >> 12) & 7;
            int most = shift == 2 ? 8 : shift == 1 ? (width == 0 ? 4 : 8) : width == 0 ? 2 : width == 3 ? 8 : 4;
            SetPlaneCount(planes > most ? 0 : planes);
            ShapeSprites();
            ChooseColors(planes);
        }

        // SPR32 and SPAGEM of FMODE give the width of a sprite in dots, SPRES (bits 7 and 6 of BPLCON3) the
        // width of a dot. The ring has one place for each 70 ns.
        private void ShapeSprites()
        {
            int width = (_fetchMode >> 2) & 3;
            _spriteWidth = width == 0 ? 16 : width == 3 ? 64 : 32;
            int size = (_control3 >> 6) & 3;
            if (size == 0) size = _dotShift == 0 ? 2 : 1;
            _spriteRepeat = size == 1 ? 2 : 1;
            _spriteStep = size == 3 ? 2 : 1;
        }

        // SPRxCTL bit 4: half a low resolution dot to the right. Bit 3, the 35 ns step, is left out.
        private protected override int FinePlace(int sprite, int control) => (control >> 4) & 1;

        // The tables are made only when something in them changes: programs write BPLCON3 for every bank of
        // colours that they load.
        private void ChooseColors(int planes)
        {
            bool twoPlayfields = (_control0 & 0x0400) != 0;
            _colorMode = twoPlayfields || (_control0 & 0x0800) == 0 ? ColorMode.Table : planes >= 7 ? ColorMode.HoldAndModify8 : ColorMode.HoldAndModify6;
            // Half-bright works in every resolution (the AA specification gives two answers). KILLEHB switches it off.
            bool halfBright = planes == 6 && !twoPlayfields && _colorMode == ColorMode.Table && (_control2 & 0x200) == 0;
            int mask = _control4 >> 8;

            int key = (twoPlayfields ? 1 : 0) | (halfBright ? 2 : 0) | ((_control2 & 0x7F) << 2) | (((_control3 >> 10) & 7) << 9) | (mask << 12);
            if (key == _tablesFor) return;
            _tablesFor = key;

            int offset = s_playfield2Offsets[(_control3 >> 10) & 7];
            bool twoInFront = (_control2 & 0x40) != 0;
            for (int number = 0; number < ColorCount; number++)
            {
                // Sprites are in front of a dot that no plane has.
                int place = number == 0 ? 4 : PlaceOfPlayfield2;
                int color = number;
                if (twoPlayfields)
                {
                    int one = EverySecondBit(number);
                    int two = EverySecondBit(number >> 1);
                    bool showTwo = two != 0 && (twoInFront || one == 0);
                    color = showTwo ? two + offset : one;
                    if (number != 0 && !showTwo) place = PlaceOfPlayfield1;
                }
                color = (color ^ mask) & 0xFF;
                if (halfBright && (color & 0x20) != 0) color = ColorCount + (color & 0x1F);
                _colorOf[number] = (ushort)color;
                _placeOf[number] = (byte)place;
            }
        }

        private static int EverySecondBit(int number)
        {
            return (number & 1) | ((number >> 1) & 2) | ((number >> 2) & 4) | ((number >> 3) & 8);
        }

        // One low resolution dot, which is two dots of the picture.
        private void MakeDot(int dot, int at, bool shown)
        {
            int place = dot << 1;
            _made[at] = MakeHalf(place, shown);
            _made[at + 1] = MakeHalf(place + 1, shown);

            // What the dot counter meets at a dot is seen from the next dot on.
            if (_odd.Waiting || _even.Waiting)
            {
                _lineHasData = true;
                // Bits 9, 8 and 13, 12 of BPLCON1 are the 35 ns steps, bits 11, 10 and 15, 14 the steps above 15.
                CompareScroll(_odd, dot, (_control1 & 15) | ((_control1 >> 6) & 0x30), (_control1 >> 8) & 3);
                CompareScroll(_even, dot, ((_control1 >> 4) & 15) | ((_control1 >> 10) & 0x30), (_control1 >> 12) & 3);
            }
            if (_spritesBusy) StartSprites(dot);
        }

        // Words come every 16, 32 or 64 dots of the planes, so only so many bits of the counter are compared.
        private void CompareScroll(Shifter shifter, int dot, int scroll, int fine)
        {
            int mask = (_wordDots - 1) >> (2 - _dotShift);
            if (!shifter.Waiting || ((dot ^ scroll) & mask) != 0) return;
            shifter.Waiting = false;
            for (int i = 0; i < shifter.Words.Length; i++) shifter.Words[i] = _waiting[shifter.FirstPlane + (i * 2)];
            shifter.LoadIn = fine >> 1;
            // The step of 35 ns is left out where the dots are wider than that.
            shifter.HalfLater = _dotShift == 0 && (fine & 1) != 0;
            _loading = true;
        }

        private void LoadWhenDue(Shifter shifter)
        {
            if (shifter.LoadIn < 0) return;
            shifter.LoadIn--;
            if (shifter.LoadIn >= 0)
            {
                _loading = true;
                return;
            }

            int first = 0;
            if (shifter.HalfLater)
            {
                // The old dot stays for the first 35 ns.
                shifter.Dots[0] = (byte)DotAt(shifter, 0);
                first = 1;
            }
            for (int at = 0; at < _wordDots; at += 8)
            {
                ulong dots = 0;
                for (int plane = shifter.FirstPlane; plane < _planesOnLine; plane += 2)
                {
                    dots |= s_spread[(byte)(shifter.Words[plane >> 1] >> (56 - at))] << plane;
                }
                BinaryPrimitives.WriteUInt64LittleEndian(shifter.Dots.AsSpan(first + at), dots);
            }
            shifter.Place = 0;
            shifter.End = first + _wordDots;
        }

        // The dot that is seen so many steps of 35 ns from now; after the last one come zeros.
        private int DotAt(Shifter shifter, int steps)
        {
            int at = (shifter.Place + steps) >> _dotShift;
            return at < shifter.End ? shifter.Dots[at] : 0;
        }

        private ulong MakeHalf(int place, bool shown)
        {
            int sprites = _spritesBusy ? NextSpriteDots() : 0;

            // The window is a switch; start and stop turn it on and off when the counter meets them.
            ulong made = 0;
            if (place == _windowStart)
            {
                _windowOpen = true;
                made = WindowStarts;
            }
            if (place == _windowStop) _windowOpen = false;

            if (_loading)
            {
                _loading = false;
                LoadWhenDue(_odd);
                LoadWhenDue(_even);
            }
            int first = DotAt(_odd, 0) | DotAt(_even, 0);
            int second = _dotShift == 0 ? DotAt(_odd, 1) | DotAt(_even, 1) : first;
            if (_odd.Place < PastEveryWord) _odd.Place += 2;
            if (_even.Place < PastEveryWord) _even.Place += 2;
            if (!shown) return made;

            made |= (uint)sprites << 16;
            if (!_windowOpen || !_lineHasData) return made;
            // Once the bit is set it stays until the register is read, so there is nothing more to find.
            if ((_collisions & PlanesCollided) == 0) CollidePlanes(first, second);
            if (sprites != 0) CollideSprites(first, sprites, (_control0 & 0x0400) != 0);
            return made | WindowDot | (uint)(first | (second << 8));
        }

        // The second to fourth dot of a clock.
        private void PaintRest(int target)
        {
            Paint(target + 1, _made[1]);
            Paint(target + 2, _made[2]);
            Paint(target + 3, _made[3]);
        }

        private void Paint(int target, ulong made)
        {
            if ((made & WindowStarts) != 0) _heldColor = _palette[0];
            int sprites = (int)((made >> 16) & 0xFFFF);
            if ((made & WindowDot) == 0)
            {
                uint border = BorderColor(sprites);
                PutDot(target, border, border);
                return;
            }
            int first = (int)(made & 0xFF);
            uint color = ColorOf(first, sprites);
            PutDot(target, color, _dotShift == 0 ? ColorOf((int)((made >> 8) & 0xFF), sprites) : color);
        }

        // BRDSPRT shows sprites in the border, BRDRBLNK makes it black. Both only with ECSENA of BPLCON0.
        private uint BorderColor(int sprites)
        {
            if ((_control0 & BorderBitsOn) == 0) return _palette[0];
            if (sprites != 0 && (_control3 & SpritesInBorder) != 0) return _palette[SpriteColor(FrontSprite(4, sprites))];
            return (_control3 & BlackBorder) != 0 ? Black : _palette[0];
        }

        // The colour kept for hold-and-modify is that of the planes, also under a sprite.
        private uint ColorOf(int number, int sprites)
        {
            uint color = _colorMode == ColorMode.Table ? _palette[_colorOf[number]] : HoldAndModify(number);
            if (sprites == 0) return color;
            int front = FrontSprite(_placeOf[number], sprites);
            return front == 0 ? color : _palette[SpriteColor(front)];
        }

        // BPLCON4: bits 7 to 4 are the high half of the number for even sprites, bits 3 to 0 for odd sprites and
        // attached pairs.
        private int SpriteColor(int front)
        {
            int high = (front & FromEvenSprite) != 0 ? _control4 & 0xF0 : (_control4 & 0x0F) << 4;
            return high | (front & SpriteColorBits);
        }

        // Two planes say: take a colour from the table, or keep the dot before and change blue, red or green. With
        // eight planes these are planes 1 and 2, and the other six give the high bits of the part, whose low two
        // bits stay. With six planes they are 5 and 6, and the other four give both halves of the part. BPLAM
        // does not touch the value (not in the Commodore documents).
        private uint HoldAndModify(int number)
        {
            int color = number ^ (_control4 >> 8);
            int part;
            uint value;
            uint kept = 0;
            if (_colorMode == ColorMode.HoldAndModify8)
            {
                part = color & 3;
                color >>= 2;
                value = (uint)(number & 0xFC);
                kept = 3;
            }
            else
            {
                part = (color >> 4) & 3;
                color &= 15;
                value = (uint)(number & 15) * 0x11;
            }
            int place = part == 1 ? 0 : part == 2 ? 16 : 8;
            _heldColor = part == 0 ? _palette[color] : (_heldColor & ~((0xFF ^ kept) << place)) | (value << place);
            return _heldColor;
        }
    }
}
