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
    /// What every picture chip of the Amiga has: the rows of the picture in step with the beam, the moment
    /// at which a register write is seen, the sprites with their collisions, and the counters of the
    /// control ports. How plane words become dots and colours is up to each chip.
    /// </summary>
    /// <remarks>
    /// One tick is one colour clock: two low resolution dots. The picture buffer holds high resolution dots
    /// and both lines of an interlaced picture; a picture without interlace has each line twice. A chip with
    /// smaller dots can give out a wider picture. Sources:
    /// Amiga Hardware Reference Manual, chapters 3, 4 and 7 and appendix A.
    /// </remarks>
    public abstract partial class DeniseBase : DisplayChipBase, IAmigaRegisterTarget, IIndirectRegisterFile
    {
        /// <summary>
        /// Width of a PAL picture in high resolution dots, border included.
        /// </summary>
        public const int PictureWidth = (LastClock - FirstClock + 1) * 4;

        /// <summary>
        /// Height of a PAL picture in lines, both halves of an interlaced picture.
        /// </summary>
        public const int PictureHeight = (AmigaBeam.ShortFrameLines - FirstPictureLine) * 2;

        /// <summary>
        /// The first line shown of a PAL picture: the one after the vertical blank.
        /// </summary>
        public const int FirstPictureLine = AmigaBeam.LastBlankLine + 1;

        // The horizontal blank covers counts $0F to $35 (manual, chapter 2). A line on the screen runs
        // from the end of one blank to the start of the next, so it goes on into the next count from 0.
        internal const int FirstClock = 0x36;
        private const int LastClock = AmigaBeam.LineClocks + 0x0E;
        internal const int BlankClock = 0x0F;

        // In count H the dots 2H - 8 and 2H - 7 are drawn. A colour written in H is seen from the first of
        // them on; the other registers work one colour clock later (see _late), from dot 2H - 6 on. A plane
        // word is loaded at the end of a dot, so the word whose last plane arrives in slot $43 begins at
        // dot $81, the normal window start, as the manual's "Telling the System How to Fetch and Display
        // Data" asks for. The other numbers are not in the Commodore manuals.
        private protected const int DotOffset = 8;

        // The dot counter goes from 455 to 2, not to 0, after the strobe of the new line (not in the
        // Commodore manuals). So a window or a sprite at 0 or 1 never starts.
        private const int CounterRestartsAt = 5;

        private protected readonly AmigaBeam _beam;
        private protected uint[] _drawing = new uint[PictureWidth * PictureHeight];

        private protected ushort _control0;
        private protected ushort _control1;
        private protected ushort _control2;
        private protected bool _windowOpen;
        private protected bool _lineHasData;

        // The last dot drawn, as the dot counter counts.
        private protected int _lastDot;

        // The planes shown: as many as the highest count BPLCON0 has asked for on this line. A plane that was
        // switched off in the middle of a line still shifts its dots out, but the words that older lines
        // left in the data registers of unused planes are not seen (not in the Commodore manuals).
        private protected int _planesOnLine;

        // Where the picture lies in the lines and counts of the beam.
        private protected PictureShape _shape = PictureShape.Pal;

        private int _planeCount;
        private int _row;

        // The line fills two rows. Decided where the line starts, as the row is: a program can switch interlace
        // in the middle of a line, and the second row of the last line would be behind the end of the picture.
        private bool _fillsTwoRows;

        // The one register write that still has to take effect, and the count in which it came. A slot
        // carries one word, so there is never more than one.
        private bool _late;
        private int _lateClock;
        private int _lateRegister;
        private ushort _lateValue;

        // Registers that the chip takes apart when it is written, kept whole for the tools that look at it.
        private ushort _windowStartWord;
        private ushort _windowStopWord;
        private ushort _windowHighWord;
        private ushort _collisionWord;
        private ushort _collisionWord2;

        /// <summary>
        /// Creates the chip.
        /// </summary>
        /// <param name="name">
        /// The chip's name.
        /// </param>
        /// <param name="beam">
        /// The beam position from Agnus.
        /// </param>
        /// <param name="spriteRing">
        /// How many sprite dots to come are kept: a power of two, twice the widest sprite.
        /// </param>
        private protected DeniseBase(string name, AmigaBeam beam, int spriteRing) : base(0xDFF000, 0x200, name)
        {
            _beam = beam ?? throw new ArgumentNullException(nameof(beam));
            _spriteDots = new ushort[spriteRing];
            _spriteRingMask = spriteRing - 1;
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
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _shape = PictureShape.Pal;
            if (_drawing.Length != PictureWidth * PictureHeight) _drawing = new uint[PictureWidth * PictureHeight];
            _control0 = 0;
            _control1 = 0;
            _control2 = 0;
            _windowOpen = false;
            _lineHasData = false;
            _row = -1;
            _late = false;
            _windowStartWord = 0;
            _windowStopWord = 0;
            _windowHighWord = 0;
            _collisionWord = 0;
            _collisionWord2 = 0;
            _planeCount = 0;
            _planesOnLine = 0;
            _lastDot = 0;
            ResetSprites();
            ResetPorts();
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

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => Read(address);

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
                WriteColor((offset - AmigaRegister.COLOR00) >> 1, value);
                return;
            }
            FinishLateWrite();
            if (offset > AmigaRegister.BPL1DAT && offset <= AmigaRegister.BPL8DAT)
            {
                // Seen only when the word of plane 1 comes, so there is nothing to wait for.
                WritePlaneWord((offset - AmigaRegister.BPL1DAT) >> 1, value);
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
                    WriteLate(offset, value);
                    break;
                case AmigaRegister.CLXDAT:
                    // Using the address is enough: a write clears it as a read does (not in the Commodore manuals).
                    _collisions = 0;
                    break;
                default:
                    if (IsOwnRegister(offset)) WriteLate(offset, value);
                    else WritePortRegister(offset, value);
                    break;
            }
        }

        /// <inheritdoc/>
        public virtual bool ReadRegister(int offset, bool peek, out ushort value)
        {
            return ReadPortRegister(offset, out value) || ReadSpriteRegister(offset, peek, out value);
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <inheritdoc/>
        /// <remarks>
        /// The number is the register's offset from <c>$DFF000</c>. Most of these registers can only be written; the
        /// value is the word written last, also in the clock before it takes effect.
        /// </remarks>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
        {
            if (channel != 0) return 0;
            return ReadRegister(registerIndex, peek: true, out ushort value) ? value : PeekWriteOnly(registerIndex);
        }

        // What the chip holds for a register that no program can read, 0 when it has no such register.
        private protected virtual ushort PeekWriteOnly(int offset)
        {
            if (offset >= AmigaRegister.COLOR00 && offset <= AmigaRegister.COLOR31) return PeekColor((offset - AmigaRegister.COLOR00) >> 1);
            if (IsLate(offset)) return _lateValue;
            if (offset >= AmigaRegister.BPL1DAT && offset <= AmigaRegister.BPL8DAT) return PeekPlaneWord((offset - AmigaRegister.BPL1DAT) >> 1);
            if (offset >= AmigaRegister.SPR0POS && offset <= AmigaRegister.SPR7DATB) return PeekSpriteRegister(offset);
            switch (offset)
            {
                case AmigaRegister.BPLCON0: return _control0;
                case AmigaRegister.BPLCON1: return _control1;
                case AmigaRegister.BPLCON2: return _control2;
                case AmigaRegister.DIWSTRT: return _windowStartWord;
                case AmigaRegister.DIWSTOP: return _windowStopWord;
                case AmigaRegister.DIWHIGH: return _windowHighWord;
                case AmigaRegister.CLXCON: return _collisionWord;
                case AmigaRegister.CLXCON2: return _collisionWord2;
                default: return 0;
            }
        }

        // A write to this register has come and not taken effect yet.
        private protected bool IsLate(int offset) => _late && _lateRegister == offset;

        // The word that a colour register shows, or would show if it could be read.
        private protected abstract ushort PeekColor(int register);

        // The first 16 dots of the holding register of a plane.
        private protected abstract ushort PeekPlaneWord(int plane);

        // The 12 bits that a program writes to a colour register.
        internal abstract int ColorRegister(int index);

        // A colour register. It is seen sooner than the other registers.
        private protected abstract void WriteColor(int index, ushort value);

        // The holding register of a plane other than plane 1.
        private protected abstract void WritePlaneWord(int plane, ushort value);

        // The word of plane 1 comes last and starts all planes.
        private protected abstract void StartDots(ushort plane1);

        // BPLCON0 to 2, DIWSTRT, DIWSTOP or one of the chip's own registers takes effect.
        private protected abstract void WriteControl(int offset, ushort value);

        // Registers that only this kind of chip has.
        private protected virtual bool IsOwnRegister(int offset) => false;

        // What every clock begins with: a late register write, and the start and end of a row. Returns the
        // count of the beam.
        private protected int BeginClock()
        {
            int clock = _beam.Horizontal;
            if (_late && clock != _lateClock) TakeEffect();
            if (clock == AmigaBeam.LineStepsAt && _beam.Line == _beam.BlankStopLine + 1) MeasurePicture();
            if (clock == _shape.FirstClock) StartRow();
            if (clock == _shape.EndClock)
            {
                // In the blank Denise forgets that there were plane words (not in the Commodore manuals).
                _lineHasData = false;
                _planesOnLine = _planeCount;
                // The right edge of the last line is drawn in the first clocks of line 0.
                FinishRow();
                if (_beam.Line == 0) FinishPicture();
            }
            return clock;
        }

        // BPLCON0 has asked for this many planes.
        private protected void SetPlaneCount(int count)
        {
            _planeCount = count;
            _planesOnLine = Math.Max(_planesOnLine, count);
        }

        // The first of the two dots of a count.
        private protected int DotOf(int clock)
        {
            int dot = (clock << 1) - DotOffset;
            return clock < CounterRestartsAt ? dot + (_beam.ClocksOfLineBefore * 2) : dot;
        }

        // Its place in the picture, or -1 when it is not on the screen.
        private protected int TargetOf(int clock)
        {
            if (_row < 0) return -1;
            int column = clock - _shape.FirstClock;
            // The row ends in the first counts of the next line.
            if (column < 0) column += _beam.ClocksOfLineBefore;
            // The clock that a long line has more is not shown.
            return column < _shape.Clocks ? (_row * _shape.Width) + (column << 2) : -1;
        }

        // The write takes effect in the next clock.
        private protected void WriteLate(int offset, ushort value)
        {
            _late = true;
            _lateClock = _beam.Horizontal;
            _lateRegister = offset;
            _lateValue = value;
        }

        // The write of an earlier slot comes before anything that is written now.
        private protected void FinishLateWrite()
        {
            if (_late) TakeEffect();
        }

        // The waiting register write takes effect.
        private void TakeEffect()
        {
            _late = false;
            switch (_lateRegister)
            {
                case AmigaRegister.BPL1DAT: StartDots(_lateValue); break;
                case AmigaRegister.CLXCON:
                    _collisionWord = _lateValue;
                    SetCollisionControl(_lateValue);
                    break;
                case >= AmigaRegister.SPR0POS and <= AmigaRegister.SPR7DATB: WriteSpriteRegister(_lateRegister, _lateValue); break;
                default:
                    KeepWord(_lateRegister, _lateValue);
                    WriteControl(_lateRegister, _lateValue);
                    break;
            }
        }

        private void KeepWord(int offset, ushort value)
        {
            switch (offset)
            {
                case AmigaRegister.DIWSTRT: _windowStartWord = value; break;
                case AmigaRegister.DIWSTOP: _windowStopWord = value; break;
                case AmigaRegister.DIWHIGH: _windowHighWord = value; break;
                case AmigaRegister.CLXCON2: _collisionWord2 = value; break;
            }
        }

        private void StartRow()
        {
            int line = _beam.Line - _shape.FirstLine;
            if (line < 0 || line >= _shape.Lines)
            {
                _row = -1;
                return;
            }
            if (_shape.RowsOfLine == 1)
            {
                _row = line;
                _fillsTwoRows = false;
            }
            else
            {
                // The long picture holds the upper line of each pair.
                _row = (line << 1) + (_beam.Interlace && !_beam.LongFrame ? 1 : 0);
                _fillsTwoRows = !_beam.Interlace;
            }
            RowStarts(_row);
        }

        // The first count of a row, and the first count after it.
        private protected virtual int RowStartClock => FirstClock;

        private protected virtual int RowEndClock => BlankClock;

        // The lengths can be changed at any time, so they are looked at before the first line of each picture. The
        // blank before it has no row that is being drawn.
        private void MeasurePicture()
        {
            PictureShape shape = PictureShape.Measure(_beam, RowStartClock, RowEndClock);
            // Values that show nothing are met while a program sets one register after the other. The picture
            // before stays.
            if (shape == _shape || shape.Clocks == 0) return;
            _shape = shape;
            _row = -1;
            if (_drawing.Length != shape.Width * shape.Height) _drawing = new uint[shape.Width * shape.Height];
            else Array.Clear(_drawing);
            PictureChanged();
        }

        // The picture has another size. For a chip that keeps more of it than _drawing holds.
        private protected virtual void PictureChanged()
        {
        }

        // Tells the host the size of the picture that it gets.
        private protected void TellSize(bool halfDots)
        {
            (int x, int y) = _shape.DotFactors(halfDots);
            _capabilities.Width = halfDots ? _shape.Width * 2 : _shape.Width;
            _capabilities.Height = _shape.Height;
            _capabilities.XFactor = x;
            _capabilities.YFactor = y;
        }

        // For a chip that has more to keep of a row than _drawing holds.
        private protected virtual void RowStarts(int row)
        {
        }

        private protected virtual void RowIsDoubled(int row)
        {
        }

        // Makes the picture that the host gets.
        private protected virtual void HandOver() => Array.Copy(_drawing, Framebuffer!, _drawing.Length);

        private void FinishRow()
        {
            if (_row < 0) return;
            if (_fillsTwoRows)
            {
                Array.Copy(_drawing, _row * _shape.Width, _drawing, (_row + 1) * _shape.Width, _shape.Width);
                RowIsDoubled(_row);
            }
            _row = -1;
        }

        private void FinishPicture()
        {
            HandOver();
            HasFrame();
            VSync();
            RecordFrameRendered();
        }
    }
}
