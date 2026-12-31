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
    public abstract partial class DeniseBase : DisplayChipBase, IAmigaRegisterTarget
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
        private protected const int FirstClock = 0x36;
        private const int LastClock = AmigaBeam.LineClocks + 0x0E;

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
        private protected readonly uint[] _drawing = new uint[PictureWidth * PictureHeight];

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
            _control0 = 0;
            _control1 = 0;
            _control2 = 0;
            _windowOpen = false;
            _lineHasData = false;
            _row = -1;
            _late = false;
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
            if (clock == FirstClock) StartRow();
            if (clock == LastClock - AmigaBeam.LineClocks + 1)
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
        private protected static int DotOf(int clock)
        {
            int dot = (clock << 1) - DotOffset;
            return clock < CounterRestartsAt ? dot + (AmigaBeam.LineClocks * 2) : dot;
        }

        // Its place in the picture, or -1 when it is not on the screen.
        private protected int TargetOf(int clock)
        {
            if (_row < 0) return -1;
            if (clock >= FirstClock) return (_row * PictureWidth) + ((clock - FirstClock) << 2);
            return clock <= LastClock - AmigaBeam.LineClocks ? (_row * PictureWidth) + ((clock + AmigaBeam.LineClocks - FirstClock) << 2) : -1;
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
                case AmigaRegister.CLXCON: SetCollisionControl(_lateValue); break;
                case >= AmigaRegister.SPR0POS and <= AmigaRegister.SPR7DATB: WriteSpriteRegister(_lateRegister, _lateValue); break;
                default: WriteControl(_lateRegister, _lateValue); break;
            }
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
            _fillsTwoRows = !_beam.Interlace;
            RowStarts(_row);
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
                Array.Copy(_drawing, _row * PictureWidth, _drawing, (_row + 1) * PictureWidth, PictureWidth);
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
