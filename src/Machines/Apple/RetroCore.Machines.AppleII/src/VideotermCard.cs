//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;
using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Motorola.Video.MC6845;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The Videoterm of Videx: 80 columns of text for a ][ or ][+ from a 6845, 2 KB of its own RAM and a character ROM.
    /// It has its own video plug.
    /// </summary>
    /// <remarks>
    /// <para>Sources: "Videoterm Display Board", drawing V8010 of Videx, 10 August 1980, and the "Videoterm Installation
    /// and Operation Manual", chapter 5.</para>
    /// <para><b>Addresses.</b> Any reference to the sixteen addresses of the card reaches the 6845, with A0 choosing its
    /// register file. The same reference puts A3 and A2 in the latch that picks 512 of the 2,048 bytes of RAM for
    /// <c>$CC00-$CDFF</c>, and A1 in the one that makes a character eight dots wide instead of nine. The ROM of 1 KB is at
    /// <c>$C800-$CBFF</c>, and its last page is the card's page <c>$Cn00</c>.</para>
    /// <para><b>Dots.</b> A character code has the line in the lower four address bits of the character ROM. Bit 7 of
    /// the code picks the second ROM. The shift register sends bit 7 of the ROM first, and its serial input is on bit 0,
    /// so the ninth dot is the eighth once more. The cursor turns the dots over.</para>
    /// </remarks>
    [Chip(61,
        Name = "Videoterm",
        Description = "80-column text card for the Apple II: a 6845, 2 KB of RAM and a character ROM.",
        Manufacturer = "Videx",
        PartNumber = "V8010",
        Year = 1980)]
    [ChipIndirectRegisterMap(typeof(VideotermCardRegister))]
    public sealed class VideotermCard : IAppleIICard, IDisplayChip, ISchedulableDevice, IIndirectRegisterFile, IChipHost
    {
        /// <summary>The size of the ROM.</summary>
        public const int RomSize = 0x400;

        /// <summary>The size of a character ROM.</summary>
        public const int CharacterRomSize = 0x800;

        // The picture: 80 characters of 9 dots, and 24 rows of 9 lines, or 18 of 12.
        private const int ScreenWidth = 720;
        private const int ScreenHeight = 216;

        private const int WideCell = 9;
        private const int NarrowCell = 8;
        private const double CrystalHz = 17_430_000;
        private const double CharacterHz = CrystalHz / WideCell;

        // What ROM 2.4 sets: 123 characters a line and 315 lines.
        private const double PictureHz = CharacterHz / (123 * 315);

        private const int RamSize = 0x800;
        private const int RamWindow = 0x400;        // $CC00 in $C800-$CFFF
        private const int RamWindowSize = 0x200;
        private const int SlotPageInRom = 0x300;
        private const uint Black = 0xFF000000;

        private readonly MC6845CRTC _crtc = new MC6845CRTC(0, 2, CrtcVariant.HD6845, "Videoterm 6845");
        private readonly byte[] _ram = new byte[RamSize];
        private readonly byte[] _characters;
        private readonly byte[]? _moreCharacters;
        private readonly uint[] _picture = new uint[ScreenWidth * ScreenHeight];
        private DisplayCapabilities _capabilities;
        private DisplayStatistics _statistics;
        private AppleIISlot? _slot;
        private int _window;                        // the 512 bytes at $CC00
        private bool _narrow;                       // 8 dots a character
        private int _clocks;
        private int _x;
        private int _y;
        private bool _lineHadDots;
        private bool _hasNewFrame;

        /// <summary>Makes the card.</summary>
        /// <param name="rom">Its ROM.</param>
        /// <param name="characters">The character ROM.</param>
        /// <param name="moreCharacters">The second character ROM, for codes from $80; null for an empty socket.</param>
        /// <exception cref="ArgumentException">A ROM has the wrong size.</exception>
        public VideotermCard(byte[] rom, byte[] characters, byte[]? moreCharacters)
        {
            if (rom.Length != RomSize) throw new ArgumentException("The ROM of the Videoterm has 1,024 bytes.", nameof(rom));
            if (characters.Length != CharacterRomSize) throw new ArgumentException("A character ROM of the Videoterm has 2,048 bytes.", nameof(characters));
            if (moreCharacters != null && moreCharacters.Length != CharacterRomSize)
            {
                throw new ArgumentException("A character ROM of the Videoterm has 2,048 bytes.", nameof(moreCharacters));
            }
            ExpansionRom = rom;
            SlotRom = rom.AsSpan(SlotPageInRom).ToArray();
            _characters = characters;
            _moreCharacters = moreCharacters;
            _crtc.OnHSync += EndLine;
            _crtc.OnVSync += EndPicture;
            _capabilities = new DisplayCapabilities
            {
                Width = ScreenWidth,
                Height = ScreenHeight,
                XFactor = 1,
                YFactor = 2,
                ScaleFactor = 1,
                RefreshRate = PictureHz,
                ColorDepth = 1,
                DisplayName = "Videoterm",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = "80x24 text",
                RenderingMode = DisplayRenderingMode.Frame,
                CrystalHz = (long)CrystalHz,
            };
            _statistics.VideoMode = _capabilities.VideoMode;
            Array.Fill(_picture, Black);
        }

        /// <inheritdoc cref="IAppleIICard.Name"/>
        public string Name => "Videoterm";

        /// <inheritdoc/>
        public string ChipType => "Video";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public byte[]? SlotRom { get; }

        /// <inheritdoc/>
        public byte[]? ExpansionRom { get; }

        /// <summary>The colour of a lit dot on the monitor.</summary>
        internal uint LitDot { get; set; } = AppleIIMonitor.WhiteDot;

        /// <inheritdoc/>
        public void PlugIn(AppleIISlot slot)
        {
            _slot = slot;
            slot.Schedule(this, CharacterHz, Name);
        }

        /// <inheritdoc/>
        public void PullOut()
        {
            _slot?.Unschedule(this);
            _slot = null;
        }

        /// <inheritdoc/>
        public byte ReadIo(byte reg, byte openBus)
        {
            Latch(reg);
            return _crtc.ReadByte(reg & 1u);
        }

        /// <inheritdoc/>
        public byte PeekIo(byte reg) => _crtc.PeekByte(reg & 1u);

        /// <summary>
        /// Gives what the last access to the card's addresses left in its two latches.
        /// </summary>
        /// <param name="channel">
        /// Not used, there is one set.
        /// </param>
        /// <param name="registerIndex">
        /// A <see cref="VideotermCardRegister"/>.
        /// </param>
        /// <returns>
        /// The latches on the address lines that set them.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex)
            => registerIndex == (int)VideotermCardRegister.AddressLatch
                ? (byte)(((_window / RamWindowSize) << 2) | (_narrow ? (int)VideotermLatchBits.NarrowCharacters : 0))
                : (byte)0;

        /// <summary>
        /// The 6845 of the card.
        /// </summary>
        public IReadOnlyList<object> ChipsOnBoard => new object[] { _crtc };

        /// <inheritdoc/>
        public void WriteIo(byte reg, byte value)
        {
            Latch(reg);
            _crtc.WriteByte(reg & 1u, value);
        }

        private void Latch(byte reg)
        {
            _window = (reg >> 2) * RamWindowSize;
            _narrow = (reg & 0x02) != 0;
        }

        /// <inheritdoc/>
        public byte ReadExpansion(int offset, byte openBus)
        {
            if (offset < RomSize) return ExpansionRom![offset];
            offset -= RamWindow;
            return offset < RamWindowSize ? _ram[_window + offset] : openBus;
        }

        /// <inheritdoc/>
        public void WriteExpansion(int offset, byte value)
        {
            offset -= RamWindow;
            if (offset >= 0 && offset < RamWindowSize) _ram[_window + offset] = value;
        }

        /// <summary>The RESET line goes to the 6845.</summary>
        public void Reset() => _crtc.Reset();

        /// <summary>One character of nine dots. Characters of eight dots go by faster: nine in the time of eight.</summary>
        /// <param name="tick">The time.</param>
        public void Clock(in SchedulerTick tick)
        {
            DrawCharacter();
            if (!_narrow || ++_clocks < NarrowCell) return;
            _clocks = 0;
            DrawCharacter();
        }

        private void DrawCharacter()
        {
            // The chip opens the display in the last clock of the line before, and has the first address one clock later.
            bool isOpen = _crtc.DisplayEnabled;
            _crtc.Tick();
            if (!isOpen || !_crtc.DisplayEnabled) return;

            _lineHadDots = true;
            byte code = _ram[_crtc.MemoryAddress & (RamSize - 1)];
            byte[]? rom = code < 0x80 ? _characters : _moreCharacters;
            // Nothing drives the bus of an empty socket, and an open input is a 1.
            int dots = rom == null ? 0xFF : rom[((code & 0x7F) << 4) + (_crtc.RowAddress & 0x0F)];
            dots = (dots << 1) | (dots & 1);
            if (_crtc.CursorActive) dots ^= 0x1FF;

            int width = _narrow ? NarrowCell : WideCell;
            if (_y >= ScreenHeight || _x + width > ScreenWidth) return;
            int at = (_y * ScreenWidth) + _x;
            for (int i = 0; i < width; i++) _picture[at + i] = (dots & (0x100 >> i)) != 0 ? LitDot : Black;
            _x += width;
        }

        private void EndLine(bool level)
        {
            if (!level) return;
            if (_lineHadDots)
            {
                if (_y < ScreenHeight) _picture.AsSpan((_y * ScreenWidth) + _x, ScreenWidth - _x).Fill(Black);
                _y++;
            }
            _x = 0;
            _lineHadDots = false;
        }

        private void EndPicture(bool level)
        {
            if (!level) return;
            if (_y < ScreenHeight) _picture.AsSpan(_y * ScreenWidth).Fill(Black);
            _y = 0;
            _hasNewFrame = true;
            _statistics.FrameCount++;
            _statistics.CurrentFPS = PictureHz;
        }

        /// <summary>Reads the text on the screen for a debugger.</summary>
        /// <returns>The rows; empty before the 6845 is set.</returns>
        internal string[] ReadTextScreen()
        {
            int columns = _crtc.HorizontalDisplayed;
            string[] rows = new string[_crtc.VerticalDisplayed];
            Span<char> line = stackalloc char[columns];
            for (int row = 0; row < rows.Length; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    int address = _crtc.DisplayStartAddress + (row * columns) + column;
                    int code = _ram[address & (RamSize - 1)] & 0x7F;
                    line[column] = code < ' ' || code == 0x7F ? ' ' : (char)code;
                }
                rows[row] = new string(line);
            }
            return rows;
        }

        /// <inheritdoc/>
        public DisplayCapabilities Capabilities => _capabilities;

        /// <inheritdoc/>
        public DisplayStatistics GetDisplayStatistics() => _statistics;

        /// <summary>Whether a picture was finished since the last question.</summary>
        public bool HasNewFrame
        {
            get
            {
                bool isNew = _hasNewFrame;
                _hasNewFrame = false;
                return isNew;
            }
        }

        /// <inheritdoc/>
        public uint[]? GetDisplayBuffer()
        {
            _hasNewFrame = false;
            return _picture;
        }

        /// <inheritdoc/>
        public void SetActive(bool active) => _capabilities.IsActive = active;
    }
}
