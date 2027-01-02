//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.Intrinsics;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sinclair
{
    /// <summary>
    /// The ULA of the ZX Spectrum: picture, border, interrupt, and port $FE with keyboard, tape and loudspeaker.
    /// </summary>
    /// <remarks>
    /// <para><b>A line, step by step</b></para>
    /// <see cref="Tick"/> is one T-state. Each T-state of a line has its step in a table (<see cref="UlaStep"/>), made once
    /// by <see cref="BuildPictureLine"/> and <see cref="BuildBorderLine"/>. In a picture line the ULA works in groups of 8
    /// T-states: bitmap byte, attribute byte, bitmap byte, attribute byte, then four T-states without a fetch. Two
    /// T-states after its fetch started a cell goes to the output, and the next one 4 T-states later. So memory, attribute
    /// and FLASH count at the moment of the fetch or the output, not at the end of the frame.
    /// Sources: Sinclair Wiki, "Floating bus", https://sinclair.wiki.zxnet.co.uk/wiki/Floating_bus (order and times of the
    /// fetches); C. Smith, "Video Fetch Redesign", zxdesign.info, videoFetchRedesign.shtml, read in the Internet Archive
    /// (bytes to the output after 2 T-states).
    /// <para><b>The border</b></para>
    /// The border colour goes through the same output every 4 T-states, so it can only change at a border between two
    /// groups of 8 pixels. Source: comp.sys.sinclair FAQ, "48K Spectrum",
    /// https://worldofspectrum.org/faq/reference/48kreference.htm.
    /// <para><b>When a write counts</b></para>
    /// A write that comes between two calls of <see cref="Tick"/> happens inside the T-state of the first call. What goes to
    /// the output at the start of a T-state was there before it.
    /// <para><b>The finished picture</b></para>
    /// The beam draws in one picture while the other one, the last finished frame, is what
    /// <see cref="GetDisplayBuffer"/> gives. They change places at the end of a frame, with the interrupt.
    /// <para><b>Not modelled</b></para>
    /// The wait of the processor in contended memory is not done here: <see cref="UlaContention"/> calculates it, and
    /// the machine makes the processor wait. Not modelled at all: the disturbed
    /// picture ("snow") when the refresh address of the processor is in the picture memory, the machines that do
    /// everything one T-state later, and a fault of the real chip: FLASH of a cell also reaches the right-hand edge of the
    /// cell before it (Sinclair Wiki, "ZX Spectrum ULA", https://sinclair.wiki.zxnet.co.uk/wiki/ZX_Spectrum_ULA).
    /// </remarks>
    [Chip(50,
        Name = "ULA",
        Manufacturer = "Ferranti / Sinclair Research",
        PartNumber = "ULA 5C/6C",
        Year = 1982,
        Description = "ZX Spectrum Uncommitted Logic Array — 256x192 attribute-cell video, 50 Hz IM 1 interrupt, port $FE keyboard / border / beeper multiplexer.")]
    [ChipRegisterMap(typeof(UlaRegister), OnPorts = true)]
    [ChipIndirectRegisterMap(typeof(UlaWrittenRegister), RegionName = "Written")]
    public sealed class Ula : DisplayChipBase, IIODevice, IIndirectRegisterFile
    {
        /// <summary>
        /// Reads the keyboard for the processor; this may move on typed text that waits. Null reads as no key down.
        /// </summary>
        public UlaKeyboardScanHandler? OnKeyboardScan;

        /// <summary>
        /// Reads the keyboard for a debug tool and changes nothing. Null uses <see cref="OnKeyboardScan"/>.
        /// </summary>
        public UlaKeyboardScanHandler? OnKeyboardPeek;

        private readonly UlaTiming _timing;
        private readonly int _tStatesPerLine;
        private readonly int _border;
        private readonly int _width;
        private readonly int _height;
        private readonly int _firstVisibleLine;

        // The steps of the three kinds of line, one entry for each T-state.
        private readonly UlaStep[] _pictureLine;
        private readonly UlaStep[] _borderLine;
        private readonly UlaStep[] _unseenLine;

        // The chip's own 16 KB: $4000-$7FFF on a 48K, bank 5 on a 128K.
        private readonly byte[] _ram;

        // The memory the picture comes from now: the chip's own, or bank 7 of a 128K.
        private byte[] _screenSource;
        private int _screenSourceOffset;

        // The picture the beam draws in. The finished one is _displayBuffer of the base class.
        private uint[] _beamPicture;

        // Where the beam is: the T-state that the next Tick does, and its line.
        private int _lineTState;
        private int _line;
        private UlaStep[] _lineSteps;

        // Place in the picture of the first pixel of this line, and in the picture memory of its two rows of bytes.
        private int _rowStart;
        private int _bitmapRow;
        private int _attributeRow;

        // The cell that is fetched next and the cell that is shown next, 0 to 31.
        private int _fetchCell;
        private int _showCell;

        // The two bytes fetched last.
        private byte _bitmapLatch;
        private byte _attributeLatch;

        // The frame as the processor sees it: T-state 0 is the first one with INT low.
        private int _frameTState;
        private int _nextFrameEvent;
        private bool _interruptActive;

        private int _flashFramesLeft;
        private bool _flashState;

        // Port $FE.
        private int _borderColour;
        private bool _micBit;
        private bool _earBit;
        private bool _earInput;

        // The gate array of the +2A and the +3: nothing of the picture memory on the data bus, and bit 6 of port $FE
        // from the tape alone.
        private readonly bool _gateArray;

        /// <summary>
        /// What a read of the bus gives when nothing drives it.
        /// </summary>
        private const byte IdleBus = 0xFF;

        /// <summary>
        /// All five keys of a row up.
        /// </summary>
        private const byte NoKeys = 0x1F;

        private const int PixelsPerCell = 8;
        private const int TStatesPerCell = PixelsPerCell / UlaTiming.PixelsPerTState;
        private const int TStatesPerFetchGroup = TStatesPerCell * 2;
        private const uint ScreenBankBytes = 0x4000;

        /// <summary>
        /// Reads the keyboard for the ULA.
        /// </summary>
        /// <param name="rowSelect">
        /// The high byte of the port address: a bit that is 0 selects a half row of five keys.
        /// </param>
        /// <returns>
        /// The keys in bits 0 to 4, 0 for a key that is down; several selected half rows are ANDed.
        /// </returns>
        public delegate byte UlaKeyboardScanHandler(byte rowSelect);

        /// <summary>
        /// Called when the INT line changes.
        /// </summary>
        public delegate void UlaInterruptHandler();

        /// <summary>
        /// Called when a write to port $FE changes one of the two sound bits.
        /// </summary>
        /// <param name="earBit">
        /// Bit 4 of the port, the loudspeaker.
        /// </param>
        /// <param name="micBit">
        /// Bit 3 of the port, the tape output.
        /// </param>
        public delegate void UlaBeeperHandler(bool earBit, bool micBit);

        /// <summary>
        /// Raised once in each frame, when the ULA pulls the INT line of the Z80 low.
        /// </summary>
        public event UlaInterruptHandler? OnInterruptRaised;

        /// <summary>
        /// Raised <see cref="UlaConstants.InterruptTStates"/> T-states after <see cref="OnInterruptRaised"/>, when the ULA
        /// lets go of the INT line. The Z80 has no memory for the request, so one that ends while interrupts are off is
        /// lost.
        /// </summary>
        public event UlaInterruptHandler? OnInterruptEnded;

        /// <summary>
        /// Raised when the loudspeaker bit or the tape output bit changes.
        /// </summary>
        public event UlaBeeperHandler? OnBeeperBitsChanged;

        /// <summary>
        /// Makes a ULA with 16 KB of picture memory of its own.
        /// </summary>
        /// <param name="variant">
        /// Which ULA: it sets the lengths of lines and frames.
        /// </param>
        /// <param name="screenBankBase">
        /// Bus address of the 16 KB.
        /// </param>
        /// <param name="border">
        /// Border to show on every side, in pixels, 0 to <see cref="UlaConstants.MaximumBorder"/>.
        /// </param>
        /// <param name="name">
        /// Name of this chip in debug output.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="border"/> is negative or wider than the border the chip makes.
        /// </exception>
        public Ula(UlaVariant variant, uint screenBankBase = 0x4000, int border = UlaConstants.DefaultBorder, string name = "ULA")
            : base(screenBankBase, ScreenBankBytes, name)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(border);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(border, UlaConstants.MaximumBorder);

            _timing = UlaTiming.For(variant);
            _gateArray = variant == UlaVariant.GateArray40077;
            _tStatesPerLine = _timing.TStatesPerLine;
            _border = border;
            _width = UlaConstants.ScreenWidth + (border * 2);
            _height = UlaConstants.ScreenHeight + (border * 2);
            _firstVisibleLine = _timing.FirstPictureLine - border;

            _ram = new byte[ScreenBankBytes];
            _screenSource = _ram;
            _displayBuffer = new uint[_width * _height];
            _beamPicture = new uint[_width * _height];

            _pictureLine = BuildPictureLine();
            _borderLine = BuildBorderLine();
            _unseenLine = new UlaStep[_tStatesPerLine];
            _lineSteps = _unseenLine;
            StartFirstFrame();

            _capabilities = new DisplayCapabilities
            {
                Width = _width,
                Height = _height,
                XFactor = 0,
                YFactor = 0,
                ScaleFactor = 1,
                RefreshRate = 50.0,
                ColorDepth = UlaPalette.ColourCount,
                DisplayName = "ZX Spectrum ULA",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = "256x192 attribute colour",
                RenderingMode = DisplayRenderingMode.Frame,
                // The chip has this one mode and no other.
                SupportedVideoModes = new[] { "256x192 — 32x24 attribute cells, 2-of-16 colours per cell + BRIGHT + FLASH" },
                // 48K: 14 MHz, a quarter of it for the processor. 128K: 17.73 MHz, a fifth of it for the processor.
                // The crystal of the +2A and the +3 was not read from their circuit diagram, so none is stated (0).
                CrystalHz = variant == UlaVariant.Ula128K ? 17_734_475 : variant == UlaVariant.Ula48K ? 14_000_000 : 0
            };
        }

        /// <summary>
        /// Border colour that the ULA holds now, 0 to 7.
        /// </summary>
        public int BorderColour => _borderColour;

        /// <summary>
        /// True while cells with FLASH show INK and PAPER exchanged.
        /// </summary>
        public bool FlashState => _flashState;

        /// <summary>
        /// Loudspeaker bit last written to port $FE (bit 4).
        /// </summary>
        public bool EarBit => _earBit;

        /// <summary>
        /// Tape output bit last written to port $FE (bit 3).
        /// </summary>
        public bool MicBit => _micBit;

        /// <summary>
        /// The chip's own 16 KB. A 128K uses the array as its bank 5.
        /// </summary>
        public byte[] ScreenRam => _ram;

        /// <summary>
        /// The picture memory shown now: 6144 bytes of bitmap, then 768 attribute bytes, from bank 5 or from bank 7 while
        /// a 128K shows its second screen. A look at it changes nothing.
        /// </summary>
        public ReadOnlySpan<byte> DisplayedScreen => new ReadOnlySpan<byte>(_screenSource, _screenSourceOffset, UlaConstants.DisplayBytes);

        /// <summary>
        /// T-states in a frame: 69888 on the 48K, 70908 on the 128K.
        /// </summary>
        public int TStatesPerFrame => _timing.TStatesPerFrame;

        /// <summary>
        /// T-state of the frame that the next <see cref="Tick"/> does; 0 is the first one with INT low.
        /// </summary>
        public int FrameTState => _frameTState;

        /// <summary>
        /// What the picture memory puts on the data bus in the T-state that the last <see cref="Tick"/> did, or $FF when
        /// the ULA fetched nothing.
        /// </summary>
        /// <remarks>
        /// A program reads it from a port that no device answers. The Z80 takes the byte in the last T-state of the port
        /// cycle, so the machine asks when that T-state has been done.
        /// Source: Sinclair Wiki, "Floating bus", https://sinclair.wiki.zxnet.co.uk/wiki/Floating_bus.
        /// The gate array of the +2A and the +3 always gives $FF: "reading from a non-existing port (eg 0xff) will
        /// always return 255, and not give any screen/attribute bytes as it does on the 48K/128K/+2" (comp.sys.sinclair
        /// FAQ, "128K ZX Spectrum Reference", section "ZX Spectrum +2A / +3").
        /// </remarks>
        public byte FloatingBus
        {
            get
            {
                if (_gateArray) return IdleBus;
                // The last T-state of a line has no fetch, so the line before this one does not matter.
                if (_lineTState == 0) return IdleBus;
                UlaStep last = _lineSteps[_lineTState - 1];
                if ((last & UlaStep.FetchBitmap) != 0) return _bitmapLatch;
                return (last & UlaStep.FetchAttribute) != 0 ? _attributeLatch : IdleBus;
            }
        }

        /// <inheritdoc/>
        public uint StartPort => 0x0000;

        /// <inheritdoc/>
        public uint EndPort => 0xFFFF;

        /// <summary>
        /// Sets the level that the tape player puts on the EAR input.
        /// </summary>
        /// <param name="level">
        /// True for a high level.
        /// </param>
        public void SetEarInput(bool level) => _earInput = level;

        /// <summary>
        /// Sets the border colour without a write to port $FE, so the sound bits stay as they are. Used when a snapshot is
        /// loaded.
        /// </summary>
        /// <param name="colour">
        /// Border colour, 0 to 7.
        /// </param>
        public void SetBorderColour(int colour) => _borderColour = colour & (int)UlaPortWriteBits.Border;

        /// <summary>
        /// Selects the memory the picture comes from: the screen switch of the 128K. It counts from the next fetch on, also
        /// in the middle of a picture.
        /// </summary>
        /// <param name="ram">
        /// The bank.
        /// </param>
        /// <param name="offset">
        /// Where the bitmap starts in it.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="ram"/> is null.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Bitmap and attributes do not fit in the bank from <paramref name="offset"/> on.
        /// </exception>
        public void SetScreenSource(byte[] ram, int offset)
        {
            ArgumentNullException.ThrowIfNull(ram);
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, ram.Length - UlaConstants.DisplayBytes);
            _screenSource = ram;
            _screenSourceOffset = offset;
        }

        /// <summary>
        /// Puts the chip in its start state: memory, port and picture cleared, and a new frame begun at T-state 0.
        /// </summary>
        /// <remarks>
        /// The first frame has no interrupt at its start; the first one comes after a whole frame.
        /// </remarks>
        public override void Reset()
        {
            _ram.AsSpan().Clear();
            _borderColour = 0;
            _micBit = false;
            _earBit = false;
            _earInput = false;
            if (_interruptActive)
            {
                _interruptActive = false;
                OnInterruptEnded?.Invoke();
            }
            StartFirstFrame();
            ResetVideoChip();
        }

        /// <summary>
        /// Reads a byte of the chip's own 16 KB.
        /// </summary>
        /// <param name="address">
        /// Bus address.
        /// </param>
        /// <returns>
        /// The byte, or $FF outside the 16 KB.
        /// </returns>
        public override byte Read(uint address)
        {
            uint offset = address - _startAddress;
            return offset < (uint)_ram.Length ? _ram[offset] : IdleBus;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => Read(address);

        /// <summary>
        /// Writes a byte of the chip's own 16 KB; an address outside them does nothing.
        /// </summary>
        /// <param name="address">
        /// Bus address.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public override void Write(uint address, byte value)
        {
            uint offset = address - _startAddress;
            if (offset < (uint)_ram.Length) _ram[offset] = value;
        }

        /// <summary>
        /// Gives the last finished frame.
        /// </summary>
        /// <returns>
        /// The picture, one ARGB value for each pixel. It is black until the first frame is finished. The array is used
        /// again for the frame after the next one.
        /// </returns>
        public override uint[]? GetDisplayBuffer() => _displayBuffer;

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick)
        {
            for (long i = tick.Clocks; i > 0; i--)
            {
                Tick();
            }
        }

        /// <summary>
        /// Does one T-state: the step of this place in the line, then the beam moves on, then the events of the frame.
        /// </summary>
        public override void Tick()
        {
            UlaStep step = _lineSteps[_lineTState];
            if (step != UlaStep.Nothing) DoStep(step);

            if (++_lineTState == _tStatesPerLine) StartNextLine();
            if (++_frameTState == _nextFrameEvent) DoFrameEvent();
        }

        /// <summary>
        /// Says whether the ULA answers a port: every even one.
        /// </summary>
        /// <param name="port">
        /// Port address.
        /// </param>
        /// <returns>
        /// True when address line A0 is 0.
        /// </returns>
        public bool IsMappedPort(uint port) => (port & 0x0001) == 0;

        /// <summary>
        /// Reads port $FE: the keys of the selected half rows in bits 0 to 4, the tape input in bit 6, and 1 in bits 5 and 7.
        /// </summary>
        /// <param name="port">
        /// Port address; its high byte selects the half rows.
        /// </param>
        /// <returns>
        /// The value of the port.
        /// </returns>
        public byte ReadPort(uint port) => ReadPort(port, OnKeyboardScan);

        /// <summary>
        /// Gives what a read of port $FE would give and changes nothing.
        /// </summary>
        /// <param name="port">
        /// Port address; its high byte selects the half rows.
        /// </param>
        /// <returns>
        /// The value of the port.
        /// </returns>
        public byte PeekPort(uint port) => ReadPort(port, OnKeyboardPeek ?? OnKeyboardScan);

        /// <summary>
        /// Writes port $FE: border colour in bits 0 to 2, tape output in bit 3, loudspeaker in bit 4.
        /// </summary>
        /// <param name="port">
        /// Port address.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        public void WritePort(uint port, byte value)
        {
            _borderColour = value & (int)UlaPortWriteBits.Border;

            bool mic = (value & (int)UlaPortWriteBits.Mic) != 0;
            bool ear = (value & (int)UlaPortWriteBits.Ear) != 0;
            if (mic != _micBit || ear != _earBit)
            {
                _micBit = mic;
                _earBit = ear;
                OnBeeperBitsChanged?.Invoke(ear, mic);
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// What was last written to port $FE; a read of the port gives the keyboard and the tape instead.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0 || registerIndex != (int)UlaWrittenRegister.PortFE) return 0;
            return (byte)(_borderColour | (_micBit ? (int)UlaPortWriteBits.Mic : 0) | (_earBit ? (int)UlaPortWriteBits.Ear : 0));
        }

        // ---- The steps of a line ----

        /// <summary>
        /// Makes the table of a line with picture: border, 16 groups of two cells, border, and nothing while the beam goes
        /// back.
        /// </summary>
        /// <returns>
        /// One entry for each T-state of the line.
        /// </returns>
        private UlaStep[] BuildPictureLine()
        {
            UlaStep[] steps = new UlaStep[_tStatesPerLine];
            const int PictureEnd = UlaTiming.LeftBorderTStates + UlaTiming.PictureTStates;
            AddBorder(steps, 0, UlaTiming.LeftBorderTStates);
            AddBorder(steps, PictureEnd, PictureEnd + UlaTiming.RightBorderTStates);

            for (int t = UlaTiming.FirstFetchInLine; t < PictureEnd - 2; t += TStatesPerFetchGroup)
            {
                steps[t] |= UlaStep.FetchBitmap;
                steps[t + 1] |= UlaStep.FetchAttribute;
                steps[t + 2] |= UlaStep.ShowCell | UlaStep.FetchBitmap;
                steps[t + 3] |= UlaStep.FetchAttribute;
                steps[t + 2 + TStatesPerCell] |= UlaStep.ShowCell;
            }
            return steps;
        }

        /// <summary>
        /// Makes the table of a line above or below the picture: border from side to side.
        /// </summary>
        /// <returns>
        /// One entry for each T-state of the line.
        /// </returns>
        private UlaStep[] BuildBorderLine()
        {
            UlaStep[] steps = new UlaStep[_tStatesPerLine];
            AddBorder(steps, 0, UlaTiming.LeftBorderTStates + UlaTiming.PictureTStates + UlaTiming.RightBorderTStates);
            return steps;
        }

        /// <summary>
        /// Puts a border output in every fourth T-state, but only where the picture that is shown has some of its 8 pixels.
        /// </summary>
        /// <param name="steps">
        /// The table of the line that is filled in.
        /// </param>
        /// <param name="from">
        /// The first T-state of the border part.
        /// </param>
        /// <param name="to">
        /// The T-state after its last one.
        /// </param>
        private void AddBorder(UlaStep[] steps, int from, int to)
        {
            for (int t = from; t < to; t += TStatesPerCell)
            {
                int x = PixelOf(t);
                if (x + PixelsPerCell > 0 && x < _width) steps[t] |= UlaStep.ShowBorder;
            }
        }

        /// <summary>
        /// Place in a row of the picture of the pixel that the beam shows at the start of a T-state.
        /// </summary>
        /// <param name="lineTState">
        /// The T-state, counted from the start of the line.
        /// </param>
        /// <returns>
        /// The pixel; outside the picture it is negative or beyond its width.
        /// </returns>
        private int PixelOf(int lineTState) => _border + ((lineTState - UlaTiming.LeftBorderTStates) * UlaTiming.PixelsPerTState);

        private void DoStep(UlaStep step)
        {
            switch (step)
            {
                case UlaStep.FetchBitmap:
                    FetchBitmap();
                    break;
                case UlaStep.FetchAttribute:
                    FetchAttribute();
                    break;
                case UlaStep.ShowCell:
                    ShowCell();
                    break;
                case UlaStep.ShowCell | UlaStep.FetchBitmap:
                    ShowCell();
                    FetchBitmap();
                    break;
                case UlaStep.ShowBorder:
                    ShowBorder();
                    break;
            }
        }

        private void FetchBitmap()
        {
            _bitmapLatch = _screenSource[_screenSourceOffset + _bitmapRow + _fetchCell];
        }

        private void FetchAttribute()
        {
            _attributeLatch = _screenSource[_screenSourceOffset + _attributeRow + _fetchCell];
            _fetchCell++;
        }

        /// <summary>
        /// Draws the 8 pixels of the cell fetched last. They are drawn together because nothing can change them any more:
        /// both bytes are at the output for the whole 4 T-states.
        /// </summary>
        private void ShowCell()
        {
            int attribute = _attributeLatch;
            int bright = (attribute & 0x40) >> 3;
            uint ink = UlaPalette.ArgbByIndex(bright | (attribute & 7));
            uint paper = UlaPalette.ArgbByIndex(bright | ((attribute >> 3) & 7));

            // FLASH turns the pixels over. C. Smith, "The Spectrum FLASH Mode", zxdesign.info, flash.shtml: pixel XOR
            // (FLASH bit AND frame counter).
            uint pixels = _bitmapLatch;
            if (_flashState && (attribute & 0x80) != 0) pixels ^= 0xFF;

            // All 8 pixels at once: each one looks at its own bit, the leftmost at bit 7.
            Vector256<uint> bits = Vector256.Create(128u, 64u, 32u, 16u, 8u, 4u, 2u, 1u);
            Vector256<uint> inkPixels = Vector256.Equals(Vector256.Create(pixels) & bits, bits);
            Vector256<uint> cell = Vector256.ConditionalSelect(inkPixels, Vector256.Create(ink), Vector256.Create(paper));
            cell.CopyTo(_beamPicture, _rowStart + _border + (_showCell * PixelsPerCell));
            _showCell++;
        }

        /// <summary>
        /// Draws 8 pixels of border, or the part of them that is inside the picture that is shown.
        /// </summary>
        private void ShowBorder()
        {
            int from = PixelOf(_lineTState);
            int to = Math.Min(from + PixelsPerCell, _width);
            from = Math.Max(from, 0);
            _beamPicture.AsSpan(_rowStart + from, to - from).Fill(UlaPalette.ArgbByIndex(_borderColour));
        }

        // ---- The lines of a frame ----

        private void StartNextLine()
        {
            _lineTState = 0;
            _line = _line + 1 == _timing.LinesPerFrame ? 0 : _line + 1;
            StartLine();
        }

        /// <summary>
        /// Chooses what kind of line this is: picture, border, or one that is not shown.
        /// </summary>
        /// <remarks>
        /// The lines that are not shown are border lines outside the picture that the host gets, and the lines in which
        /// the beam goes back to the top.
        /// </remarks>
        private void StartLine()
        {
            int row = _line - _firstVisibleLine;
            if ((uint)row >= (uint)_height)
            {
                _lineSteps = _unseenLine;
                return;
            }

            _rowStart = row * _width;
            int y = _line - _timing.FirstPictureLine;
            if ((uint)y >= UlaConstants.ScreenHeight)
            {
                _lineSteps = _borderLine;
                return;
            }

            _lineSteps = _pictureLine;
            _bitmapRow = UlaConstants.RowOffset(y);
            _attributeRow = UlaConstants.AttributeOffset + ((y >> 3) * UlaConstants.CellsWide);
            _fetchCell = 0;
            _showCell = 0;
        }

        // ---- The frame ----

        private void StartFirstFrame()
        {
            _displayBuffer.AsSpan().Fill(UlaPalette.ArgbByIndex(0));
            _beamPicture.AsSpan().Fill(UlaPalette.ArgbByIndex(0));
            _bitmapLatch = 0;
            _attributeLatch = 0;
            _flashFramesLeft = UlaConstants.FlashPeriodFrames;
            _flashState = false;
            _frameTState = 0;
            _nextFrameEvent = _timing.TStatesPerFrame;
            _line = 0;
            _lineTState = _timing.InterruptInLine;
            StartLine();
        }

        /// <summary>
        /// The end of the interrupt, or the end of the frame.
        /// </summary>
        private void DoFrameEvent()
        {
            if (_interruptActive)
            {
                _interruptActive = false;
                _nextFrameEvent = _timing.TStatesPerFrame;
                OnInterruptEnded?.Invoke();
                return;
            }

            _frameTState = 0;
            _nextFrameEvent = UlaConstants.InterruptTStates;
            if (--_flashFramesLeft == 0)
            {
                _flashFramesLeft = UlaConstants.FlashPeriodFrames;
                _flashState = !_flashState;
            }

            uint[] finished = _beamPicture;
            _beamPicture = _displayBuffer!;
            _displayBuffer = finished;

            _interruptActive = true;
            OnInterruptRaised?.Invoke();
            VSync(true);
            HasFrame(true);
            RecordFrameRendered();
        }

        // ---- Port $FE ----

        /// <summary>
        /// Makes the value of port $FE.
        /// </summary>
        /// <remarks>
        /// Bit 6 is the level on the pin that the tape input shares with the loudspeaker bit: with no signal from the tape
        /// it follows bit 4 of the last write, as on an Issue 3 machine. Source: comp.sys.sinclair FAQ, "Port 0xfe",
        /// https://worldofspectrum.org/faq/reference/48kreference.htm. That a high level from either side gives 1 while a
        /// tape plays is an assumption; the page does not say it. An Issue 2 machine, where bit 3 counts too, is not
        /// modelled, nor the short time that the level needs to fall.
        /// With the gate array of the +2A and the +3 the bit comes from the tape alone: it "does not show the same
        /// dependence on what was written to Port 0xfe as it does on the other machines, and always returns 0 if there
        /// is no signal" (the FAQ page of the 128K, section "ZX Spectrum +2A / +3").
        /// </remarks>
        /// <param name="port">
        /// The port address; its high byte selects the rows of the keyboard.
        /// </param>
        /// <param name="keyboard">
        /// Gives the keys of the selected rows, or null when no keyboard is connected.
        /// </param>
        /// <returns>
        /// The byte the processor reads.
        /// </returns>
        private byte ReadPort(uint port, UlaKeyboardScanHandler? keyboard)
        {
            int value = keyboard != null ? keyboard((byte)(port >> 8)) & NoKeys : NoKeys;
            if (_earInput || (_earBit && !_gateArray)) value |= (int)UlaReadBits.EarIn;
            return (byte)(value | (int)UlaReadBits.Unused5 | (int)UlaReadBits.Unused7);
        }
    }
}
