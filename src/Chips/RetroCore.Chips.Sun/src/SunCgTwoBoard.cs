//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The Sun colour board "cg2" (cgtwo): 1152 x 900 or 1024 x 1024 pixels of 8 bits, a colour map
    /// of 256 colours, and eight RasterOp chips, one for each bit plane.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    ///  - Sun-3 Color Graphics Board hardware manual, 800-1377-02 (February 1986). The page is named
    ///    at each rule below as "manual p".
    ///  - SunOS <c>sun/cg2reg.h</c> 1.11 and <c>pixrect/memreg.h</c> 1.16: register layout.
    ///  - Sun-3 Architecture Manual 2.0, colour map: the vertical retrace lasts 600 microseconds.
    /// <para><b>Address map</b></para>
    /// Offsets in the 4 MB window:
    ///  - <c>0x000000</c> word mode: eight bit planes of 128 KB, a pixel a bit.
    ///  - <c>0x100000</c> pixel mode: a pixel a byte.
    ///  - <c>0x200000</c> the same memory through the RasterOp chips.
    ///  - <c>0x300000</c> registers of the RasterOp chips, 4 KB each; number 8 is all of them.
    ///  - <c>0x309000</c> to <c>0x30F000</c> the registers of the board.
    ///  - <c>0x310000</c> the colour map the CPU sees.
    ///  - <c>0x320000</c> the DMA window.
    /// <para><b>Time</b></para>
    /// One clock of the class is one scan line, see <see cref="LineHz"/>. The retrace bit, the
    /// interrupt, the frame counter, the copy of the colour map and the change to the other picture
    /// all come from the line counter.
    /// <para><b>Two pictures</b></para>
    /// The board has memory for two pictures, A and B. A program that does not know of them
    /// writes both at once, so they stay equal; the class makes the second one at the moment a
    /// write goes to one of them only.
    /// </remarks>
    [Chip(66,
        Name = "CGTWO",
        Description = "Color Frame Buffer, 8-bit indexed color, 1152×900 @ 66 Hz, 256-entry RGB colormap",
        Manufacturer = "Sun Microsystems",
        PartNumber = "501-1101",
        Year = 1985)]
    [ChipRegisterMap(typeof(SunCgTwoRegister), RegionName = "Board", RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipIndirectRegisterMap(typeof(SunCgTwoRasterRegister), RegionName = "Raster chip registers", ChannelCount = 9, RegisterWidthBytes = 2)]
    public sealed class SunCgTwoBoard : ChipBase, IDisplayChip, IMemoryDevice, IIndirectRegisterFile
    {
        private uint _baseAddress;
        private readonly int _width;
        private readonly int _height;
        private readonly DisplayCapabilities _capabilities;

        // The pictures, a byte a pixel, pixel 0 at the upper left. B is null while it equals A.
        private readonly byte[] _pictureA = new byte[PixelCount];
        private byte[]? _pictureB;
        private bool _onePicture;

        private readonly RasterOpChip[] _chips = new RasterOpChip[PlaneCount];

        private byte _control;
        private bool _interruptPending;
        private byte _planeMask;
        private ushort _doubleBuffer;
        private byte _interruptVector;
        private byte _frameNumber;

        // The DMA window: the registers, and the address counter with its place in the window.
        private ushort _dmaOrigin;
        private byte _dmaWidth;
        private uint _dmaGroup;
        private int _dmaColumn;

        // The colour map the CPU reads and writes (red, green, blue), and the one the screen uses.
        private readonly byte[] _hostMap = new byte[3 * ColourCount];
        private readonly byte[] _screenMap = new byte[3 * ColourCount];
        private readonly uint[] _palette = new uint[ColourCount];

        // Scan line of the beam; lines from the height on are the vertical retrace.
        private int _line;
        private bool _showB;
        private bool _waitSawRetraceStart;

        private readonly uint[] _screen;
        private bool _screenIsOld = true;
        private bool _hasNewFrame;
        private long _frameCount;

        // The address counter of the memory has 20 bits: 1 M pixels.
        private const int PixelCount = 1 << 20;
        private const int PlaneCount = 8;
        private const int ColourCount = 256;
        private const uint WindowSize = 0x40_0000;

        private const uint RegionWords = 0;
        private const uint RegionPixels = 1;
        private const uint RegionRaster = 2;

        // Pages of 4 KB in the register part, from 0x300000.
        private const uint PageAllChips = 0x08;
        private const uint PageStatus = 0x09;
        private const uint PagePlaneMask = 0x0A;
        private const uint PageDoubleBuffer = 0x0B;
        private const uint PageDmaOrigin = 0x0C;
        private const uint PageDmaWidth = 0x0D;
        private const uint PageFrameCount = 0x0E;
        private const uint PageVector = 0x0F;
        private const uint PageColourMap = 0x10;
        private const uint PageDmaWindow = 0x20;

        // In a chip's page: the second copy of the registers, where a byte write loads every other
        // bit of a source register (cg2reg.h, "prime").
        private const uint PrimeCopy = 0x800;

        // Status register (manual table 3-5; cg2reg.h struct cg2statusreg).
        private const byte ControlVideo = (byte)SunCgTwoStatusBits.VideoEnable;
        private const byte ControlUpdate = (byte)SunCgTwoStatusBits.UpdateColours;
        private const byte ControlInterrupt = (byte)SunCgTwoStatusBits.InterruptEnable;
        private const byte ControlWritable = 0x3F;
        private const int RasterModeShift = 3;

        // Double buffer register (manual table 3-6; cg2reg.h struct dblbufreg).
        private const ushort BufferUpdate = (ushort)SunCgTwoBufferBits.UpdateColours;
        private const ushort BufferWait = (ushort)SunCgTwoBufferBits.Wait;
        private const ushort BufferFastRead = (ushort)SunCgTwoBufferBits.FastRead;
        private const ushort BufferReadMap = (ushort)SunCgTwoBufferBits.ReadColours;
        private const ushort BufferNoWriteA = (ushort)SunCgTwoBufferBits.NoWriteA;
        private const ushort BufferNoWriteB = (ushort)SunCgTwoBufferBits.NoWriteB;
        private const ushort BufferReadB = (ushort)SunCgTwoBufferBits.ReadB;
        private const ushort BufferShowB = (ushort)SunCgTwoBufferBits.ShowB;
        private const ushort BufferWritable = 0xFF00;

        // RasterOp mode, one bit for each of the eight modes (manual p27, table of the modes).
        // Reads load the destination registers in modes 0, 1, 4 and 5, the source registers in 4 and 6.
        // Writes load the destination registers in modes 2, 3, 6 and 7, the source registers in
        // all but 4 and 6.
        private const int ReadLoadsDestination = 0b0011_0011;
        private const int ReadLoadsSource = 0b0101_0000;
        private const int WriteLoadsDestination = 0b1100_1100;
        private const int WriteLoadsSource = 0b1010_1111;

        // Modes with bit 0 set address pixels, the others words; 5 and 7 write 8 or 16 pixels at once.
        private const int ModePixels = 1;
        private const int ModeParallelPixels = 5;

        private const uint Opaque = 0xFF00_0000;
        private const double RefreshRate = 66.0;

        // The retrace time over the time the lines of a frame are shown: 600 microseconds of the
        // 1/66 second of a frame, over the rest of it.
        private const double RetraceOverVisible = 0.0006 * RefreshRate / (1 - 0.0006 * RefreshRate);

        /// <summary>
        /// Receives the interrupt line of the board.
        /// </summary>
        /// <param name="state">
        /// True while the board asks for an interrupt.
        /// </param>
        public delegate void BoolOutput(bool state);

        /// <summary>
        /// Receives the vertical sync of the board.
        /// </summary>
        /// <param name="isActive">
        /// Always true: it is called once a frame, as the retrace starts.
        /// </param>
        public delegate void SyncSignalHandler(bool isActive);

        /// <summary>
        /// The interrupt line changed. The board interrupts at level 4 (cg2reg.h, CG2_INT_PRI).
        /// </summary>
        public event BoolOutput? OnIRQ;

        /// <summary>
        /// The vertical retrace starts.
        /// </summary>
        public event SyncSignalHandler? OnVsync;

        /// <summary>
        /// Creates the board at address 0, in the state after a reset.
        /// </summary>
        /// <param name="screenWidth">
        /// Pixels in a line: 1152, or 1024 with the resolution jumper in the other place.
        /// </param>
        /// <param name="screenHeight">
        /// Lines: 900 or 1024.
        /// </param>
        /// <param name="name">
        /// The name shown for the board.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="screenWidth"/> times <paramref name="screenHeight"/> is more than the
        /// memory of the board holds, or one of them is not above 0.
        /// </exception>
        public SunCgTwoBoard(int screenWidth = 1152, int screenHeight = 900, string name = "CGTWO")
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(screenWidth);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(screenHeight);
            ArgumentOutOfRangeException.ThrowIfGreaterThan((long)screenWidth * screenHeight, PixelCount, nameof(screenHeight));

            Name = name;
            _width = screenWidth;
            _height = screenHeight;
            _screen = new uint[screenWidth * screenHeight];
            LinesPerFrame = screenHeight + (int)Math.Round(screenHeight * RetraceOverVisible);
            LineHz = LinesPerFrame * RefreshRate;
            _capabilities = new DisplayCapabilities
            {
                Width = screenWidth,
                Height = screenHeight,
                ScaleFactor = 1,
                RefreshRate = RefreshRate,
                ColorDepth = ColourCount,
                DisplayName = "Sun CGTWO (501-1101)",
                Type = DisplayType.Secondary,
                IsActive = true,
                Priority = 90,
                VideoMode = $"Color {screenWidth}×{screenHeight} @ 66 Hz, 8-bit indexed (256 colors)",
                RenderingMode = DisplayRenderingMode.Frame,
            };
            ClearRegisters();
        }

        /// <summary>
        /// The scan lines of a frame, the ones of the vertical retrace included.
        /// </summary>
        /// <remarks>
        /// 937 for 900 visible lines: 37 lines are the 600 microseconds of the retrace.
        /// </remarks>
        public int LinesPerFrame { get; }

        /// <summary>
        /// The line rate in Hz: the rate to register the board with at a scheduler.
        /// </summary>
        /// <remarks>
        /// 61.8 kHz for 1152 x 900. It follows from 66 frames a second and the 600 microseconds of
        /// retrace, and fits the pixel clock of 92.94 MHz (manual p38): 1503 pixel times a line, 1152
        /// of them visible.
        /// </remarks>
        public double LineHz { get; }

        /// <summary>
        /// The status register as the CPU would read it.
        /// </summary>
        public ushort Csr
        {
            get
            {
                int status = _control;
                if (_interruptPending) status |= (int)SunCgTwoStatusBits.Interrupt;
                if (_line >= _height) status |= (int)SunCgTwoStatusBits.Retrace;
                if (_width == 1024) status |= (int)SunCgTwoStatusBits.Resolution;
                return (ushort)status;
            }
        }

        /// <summary>
        /// The per-plane mask register: a 1 lets the plane be used.
        /// </summary>
        public byte PlaneMask => _planeMask;

        /// <summary>
        /// The interrupt vector register. It has eight bits.
        /// </summary>
        public ushort InterruptVector => _interruptVector;

        /// <summary>
        /// True while the picture is shown.
        /// </summary>
        public bool IsVideoEnabled => (_control & ControlVideo) != 0;

        /// <inheritdoc/>
        public uint StartAddress => _baseAddress;

        /// <inheritdoc/>
        public uint EndAddress => _baseAddress + WindowSize - 1;

        /// <inheritdoc/>
        public uint Size => WindowSize;

        /// <summary>
        /// The space number a bus with several address spaces files the board under.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public DisplayCapabilities Capabilities => _capabilities;

        /// <summary>
        /// True when a frame ended since the last look. A look clears it.
        /// </summary>
        public bool HasNewFrame
        {
            get
            {
                bool had = _hasNewFrame;
                _hasNewFrame = false;
                return had;
            }
        }

        /// <summary>
        /// Puts the board at an address.
        /// </summary>
        /// <param name="baseAddress">
        /// The address of the first byte of its 4 MB.
        /// </param>
        public void SetBaseAddress(uint baseAddress)
        {
            _baseAddress = baseAddress;
            OnAddressesChanged();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _baseAddress < WindowSize;

        /// <summary>
        /// The low byte of a register of a RasterOp chip.
        /// </summary>
        /// <param name="channel">
        /// The chip, 0 to 7. 8 stands for all chips, which reads as chip 0.
        /// </param>
        /// <param name="registerIndex">
        /// The register, see <see cref="SunCgTwoRasterRegister"/>.
        /// </param>
        /// <returns>
        /// The low byte of the register.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <summary>
        /// A register of a RasterOp chip.
        /// </summary>
        /// <param name="channel">
        /// The chip, 0 to 7. 8 stands for all chips, which reads as chip 0.
        /// </param>
        /// <param name="registerIndex">
        /// The register, see <see cref="SunCgTwoRasterRegister"/>.
        /// </param>
        /// <returns>
        /// The register.
        /// </returns>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
            => _chips[(uint)channel < PlaneCount ? channel : 0].Read((uint)registerIndex);

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint offset = address - _baseAddress;
            if (offset >> 20 == RegionPixels && _onePicture) return (byte)(_pictureA[offset & 0xFFFFF] & _planeMask);
            return SelectByte(ReadCycle(offset, false, true), offset);
        }

        /// <summary>
        /// Reads a byte without the effects a read of the CPU has: RasterOp chips loaded, the DMA
        /// window moved on.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public override byte PeekByte(uint address)
        {
            uint offset = address - _baseAddress;
            return SelectByte(ReadCycle(offset, false, false), offset);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _baseAddress;
            if (offset >> 20 == RegionPixels) StorePixel(offset & 0xFFFFF, value);
            else WriteCycle(offset, value, false);
        }

        /// <summary>
        /// Reads a word in one bus cycle.
        /// </summary>
        /// <param name="address">
        /// The address. An odd one takes two byte cycles.
        /// </param>
        /// <param name="bigEndian">
        /// False swaps the two bytes.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        public ushort Read16(uint address, bool bigEndian)
        {
            ushort value = (address & 1) == 0
                ? ReadCycle(address - _baseAddress, true, true)
                : (ushort)((ReadByte(address) << 8) | ReadByte(address + 1));
            return bigEndian ? value : BinaryPrimitives.ReverseEndianness(value);
        }

        /// <summary>
        /// Writes a word in one bus cycle.
        /// </summary>
        /// <param name="address">
        /// The address. An odd one takes two byte cycles.
        /// </param>
        /// <param name="value">
        /// The word.
        /// </param>
        /// <param name="bigEndian">
        /// False swaps the two bytes.
        /// </param>
        public void Write16(uint address, ushort value, bool bigEndian)
        {
            if (!bigEndian) value = BinaryPrimitives.ReverseEndianness(value);
            if ((address & 1) == 0)
            {
                WriteCycle(address - _baseAddress, value, true);
                return;
            }
            WriteByte(address, (byte)(value >> 8));
            WriteByte(address + 1, (byte)value);
        }

        /// <summary>
        /// Reads a long word: two word cycles.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <param name="bigEndian">
        /// False swaps the bytes.
        /// </param>
        /// <returns>
        /// The long word.
        /// </returns>
        public uint Read32(uint address, bool bigEndian)
        {
            uint value = (uint)Read16(address, true) << 16;
            value |= Read16(SecondCycle(address), true);
            return bigEndian ? value : BinaryPrimitives.ReverseEndianness(value);
        }

        /// <summary>
        /// Writes a long word: two word cycles.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <param name="value">
        /// The long word.
        /// </param>
        /// <param name="bigEndian">
        /// False swaps the bytes.
        /// </param>
        public void Write32(uint address, uint value, bool bigEndian)
        {
            if (!bigEndian) value = BinaryPrimitives.ReverseEndianness(value);
            uint offset = address - _baseAddress;
            if (_onePicture && offset - (RegionPixels << 20) <= PixelCount - 4)
            {
                // Four pixels, the same as the two cycles below give.
                _screenIsOld = true;
                Span<byte> pixels = _pictureA.AsSpan((int)(offset & 0xFFFFF), 4);
                uint mask = _planeMask * 0x0101_0101u;
                uint old = BinaryPrimitives.ReadUInt32BigEndian(pixels);
                BinaryPrimitives.WriteUInt32BigEndian(pixels, (old & ~mask) | (value & mask));
                return;
            }
            Write16(address, (ushort)(value >> 16), true);
            Write16(SecondCycle(address), (ushort)value, true);
        }

        /// <inheritdoc/>
        public DisplayStatistics GetDisplayStatistics()
        {
            return new DisplayStatistics
            {
                FrameCount = _frameCount,
                CurrentFPS = RefreshRate,
                VideoMode = _capabilities.VideoMode,
            };
        }

        /// <inheritdoc/>
        public ReadOnlySpan<uint> GetDisplayBufferSpan()
        {
            DrawScreen();
            return _screen;
        }

        /// <summary>
        /// Does nothing: whether the picture is drawn is up to the host, and the board counts its
        /// lines either way.
        /// </summary>
        /// <param name="active">
        /// Not used.
        /// </param>
        public void SetActive(bool active)
        {
        }

        /// <summary>
        /// The picture on the screen, 0xFFrrggbb a pixel, line by line from the top.
        /// </summary>
        /// <returns>
        /// The picture. The same array each time.
        /// </returns>
        public uint[] GetDisplayBuffer()
        {
            DrawScreen();
            return _screen;
        }

        /// <summary>
        /// Runs a whole frame.
        /// </summary>
        public override void Tick() => RunLines(LinesPerFrame);

        /// <summary>
        /// Runs scan lines.
        /// </summary>
        /// <param name="tick">
        /// The tick of the scheduler; its clocks are scan lines.
        /// </param>
        public override void Clock(in SchedulerTick tick) => RunLines(tick.Clocks);

        /// <summary>
        /// Resets the board and clears its memory.
        /// </summary>
        /// <remarks>
        /// The status register is cleared by reset, so the screen is dark until a program turns it on
        /// (manual p17). What the memories hold after power on is not said: 0 is a choice.
        /// </remarks>
        public override void Reset()
        {
            _pictureA.AsSpan().Clear();
            _pictureB = null;
            _hostMap.AsSpan().Clear();
            _screenMap.AsSpan().Clear();
            ClearRegisters();
        }

        private void ClearRegisters()
        {
            for (int plane = 0; plane < PlaneCount; plane++) _chips[plane] = default;
            _control = 0;
            _doubleBuffer = 0;
            _dmaOrigin = 0;
            _dmaWidth = 0;
            _dmaGroup = 0;
            _dmaColumn = 0;
            _interruptVector = 0;
            _frameNumber = 0;
            _line = 0;
            _showB = false;
            _waitSawRetraceStart = false;

            // The state of the plane mask after a reset is not said. With all planes on, a program
            // that never sets it works. A choice.
            _planeMask = 0xFF;
            FindOnePicture();
            MakePalette();
            SetInterrupt(false);
        }

        // ── Time ──────────────────────────────────────────────────────────

        private void RunLines(long lines)
        {
            while (lines > 0)
            {
                int next = _line < _height ? _height : LinesPerFrame;
                int distance = next - _line;
                if (lines < distance)
                {
                    _line += (int)lines;
                    return;
                }
                lines -= distance;
                _line = next;
                if (next == _height) StartRetrace();
                else EndRetrace();
            }
        }

        private void StartRetrace()
        {
            _frameNumber++;
            _frameCount++;
            _hasNewFrame = true;

            // "Synchronized to start of vertical retrace" (cg2reg.h, display_b and read_ecmap).
            bool showB = (_doubleBuffer & BufferShowB) != 0;
            if (showB != _showB)
            {
                _showB = showB;
                _screenIsOld = true;
            }
            if (UpdatesMap()) CopyColourMap();

            _waitSawRetraceStart = (_doubleBuffer & BufferWait) != 0;
            OnVsync?.Invoke(true);
            if ((_control & ControlInterrupt) != 0) SetInterrupt(true);
        }

        private void EndRetrace()
        {
            _line = 0;

            // The wait bit falls after a whole retrace (cg2reg.h, wait): one that began with it set.
            if (_waitSawRetraceStart) _doubleBuffer &= unchecked((ushort)~BufferWait);
            _waitSawRetraceStart = false;
        }

        private void SetInterrupt(bool pending)
        {
            if (pending == _interruptPending) return;
            _interruptPending = pending;
            OnIRQ?.Invoke(pending);
        }

        // ── Colour map ────────────────────────────────────────────────────

        // Each of the two registers has a bit that asks for the copy. While one is set the CPU cannot
        // reach the map (manual p35).
        private bool UpdatesMap() => (_control & ControlUpdate) != 0 || (_doubleBuffer & BufferUpdate) != 0;

        private void CopyColourMap()
        {
            if ((_doubleBuffer & BufferReadMap) != 0)
            {
                _screenMap.CopyTo(_hostMap, 0);
                return;
            }
            _hostMap.CopyTo(_screenMap, 0);
            MakePalette();
        }

        private void MakePalette()
        {
            for (int colour = 0; colour < ColourCount; colour++)
            {
                _palette[colour] = Opaque
                    | ((uint)_screenMap[colour] << 16)
                    | ((uint)_screenMap[ColourCount + colour] << 8)
                    | _screenMap[(2 * ColourCount) + colour];
            }
            _screenIsOld = true;
        }

        // Red, green and blue follow each other, 256 words each, the value in the low byte.
        private ushort ReadColourMap(uint offset)
        {
            uint entry = (offset & 0xFFF) >> 1;
            return UpdatesMap() || entry >= (uint)_hostMap.Length ? (ushort)0 : _hostMap[entry];
        }

        private void WriteColourMap(uint offset, byte value)
        {
            uint entry = (offset & 0xFFF) >> 1;
            if (!UpdatesMap() && entry < (uint)_hostMap.Length) _hostMap[entry] = value;
        }

        // ── Bus cycles ────────────────────────────────────────────────────

        // The second half of a long word: in the two modes that write 8 or 16 pixels at once it goes
        // to the same address as the first (manual p26 and p27, modes 6 and 8 of the table).
        private uint SecondCycle(uint address)
        {
            bool same = (address - _baseAddress) >> 20 == RegionRaster
                && (RasterMode() & ModeParallelPixels) == ModeParallelPixels;
            return same ? address : address + 2;
        }

        private static byte SelectByte(ushort word, uint offset) => (offset & 1) != 0 ? (byte)word : (byte)(word >> 8);

        // One read cycle. The word at the even address is put on the data lines; a byte read takes its
        // half of it. "effects" is false for a look that must change nothing.
        private ushort ReadCycle(uint offset, bool word, bool effects)
        {
            switch (offset >> 20)
            {
                case RegionWords:
                    return FastRead() ? (ushort)0 : ReadPlaneWord(offset);
                case RegionPixels:
                    return FastRead() ? (ushort)0 : ReadTwoPixels(offset & 0xFFFFE);
                case RegionRaster:
                    return ReadThroughChips(offset & 0xFFFFF, effects);
                default:
                    return ReadRegister(offset & 0xFFFFF, word, effects);
            }
        }

        // One write cycle: a word, or a byte in the low half of "value".
        private void WriteCycle(uint offset, ushort value, bool word)
        {
            switch (offset >> 20)
            {
                case RegionWords:
                    WritePlane(offset & 0xFFFFF, value, word);
                    break;
                case RegionPixels:
                    WritePixels(offset & 0xFFFFF, value, word);
                    break;
                case RegionRaster:
                    WriteThroughChips(offset & 0xFFFFF, value, word);
                    break;
                default:
                    WriteRegister(offset & 0xFFFFF, value, word);
                    break;
            }
        }

        // ── Registers ─────────────────────────────────────────────────────

        private ushort ReadRegister(uint offset, bool word, bool effects)
        {
            uint page = offset >> 12;
            if (page >= PageDmaWindow) return ReadDmaWindow(offset, word, effects);
            switch (page)
            {
                case < PageAllChips: return _chips[page].Read(offset >> 1);
                case PageAllChips: return _chips[0].Read(offset >> 1);
                case PageStatus: return Csr;
                case PagePlaneMask: return _planeMask;
                case PageDoubleBuffer: return _doubleBuffer;
                case PageDmaOrigin: return _dmaOrigin;
                case PageDmaWidth: return _dmaWidth;
                case PageFrameCount: return _frameNumber;
                case PageVector: return _interruptVector;
                case PageColourMap: return ReadColourMap(offset);
                default: return 0;
            }
        }

        private void WriteRegister(uint offset, ushort value, bool word)
        {
            uint page = offset >> 12;
            if (page >= PageDmaWindow)
            {
                WriteDmaWindow(offset, value, word);
                return;
            }

            // The registers of eight bits hang on the low half of the data lines.
            bool low = word || (offset & 1) != 0;
            switch (page)
            {
                case < PageAllChips:
                    // The mask also keeps the CPU from the registers of a chip (manual p18).
                    if ((_planeMask & (1 << (int)page)) != 0) WriteChip(ref _chips[page], offset, value, word);
                    break;
                case PageAllChips:
                    // To every chip the plane mask enables (manual p31).
                    for (int plane = 0; plane < PlaneCount; plane++)
                    {
                        if ((_planeMask & (1 << plane)) != 0) WriteChip(ref _chips[plane], offset, value, word);
                    }
                    break;
                case PageStatus:
                    if (low) WriteControl((byte)value);
                    break;
                case PagePlaneMask:
                    if (low) _planeMask = (byte)value;
                    break;
                case PageDoubleBuffer:
                    WriteDoubleBuffer(Merge(_doubleBuffer, offset, value, word));
                    break;
                case PageDmaOrigin:
                    // Writing the origin also sets the address counter, bits 19 to 4 (manual p38).
                    _dmaOrigin = Merge(_dmaOrigin, offset, value, word);
                    _dmaGroup = _dmaOrigin;
                    _dmaColumn = 0;
                    break;
                case PageDmaWidth:
                    if (low) _dmaWidth = (byte)value;
                    break;
                case PageVector:
                    if (low) _interruptVector = (byte)value;
                    break;
                case PageColourMap:
                    if (low) WriteColourMap(offset, (byte)value);
                    break;
                default:
                    break; // the frame counter cannot be written
            }
        }

        private static ushort Merge(ushort register, uint offset, ushort value, bool word)
        {
            if (word) return value;
            return (offset & 1) != 0
                ? (ushort)((register & 0xFF00) | (byte)value)
                : (ushort)((register & 0x00FF) | (value << 8));
        }

        private void WriteControl(byte value)
        {
            byte changed = (byte)(_control ^ value);
            _control = (byte)(value & ControlWritable);
            if ((changed & ControlVideo) != 0) _screenIsOld = true;

            // The request stays until its enable bit is turned off (manual p17 and p36).
            if ((_control & ControlInterrupt) == 0) SetInterrupt(false);
        }

        private void WriteDoubleBuffer(ushort value)
        {
            // A 1 in the wait bit sets it; only a retrace clears it.
            _doubleBuffer = (ushort)((value & BufferWritable) | (_doubleBuffer & BufferWait));
            FindOnePicture();
        }

        private static void WriteChip(ref RasterOpChip chip, uint offset, ushort value, bool word)
        {
            uint register = (offset >> 1) & 15;
            bool source = register == (uint)SunCgTwoRasterRegister.SourceLow || register == (uint)SunCgTwoRasterRegister.SourceHigh;
            if (!word)
            {
                ushort old = chip.Read(register);
                if (source && (offset & PrimeCopy) != 0)
                {
                    // The second copy: a byte loads every other bit. The upper byte of a word loads
                    // the odd bits, the lower one the even bits (manual p32, word transfers).
                    uint bits = SpreadToEveryOtherBit((byte)value);
                    value = (offset & 1) == 0
                        ? (ushort)((old & 0x5555u) | (bits << 1))
                        : (ushort)((old & 0xAAAAu) | bits);
                }
                else
                {
                    value = Merge(old, offset, value, false);
                }
            }
            chip.Write(register, value);
        }

        // Bit n of a byte to bit 2n of a word.
        private static uint SpreadToEveryOtherBit(byte value)
        {
            uint bits = value;
            bits = (bits | (bits << 4)) & 0x0F0F;
            bits = (bits | (bits << 2)) & 0x3333;
            return (bits | (bits << 1)) & 0x5555;
        }

        // ── Memory ────────────────────────────────────────────────────────

        private bool FastRead() => (_doubleBuffer & BufferFastRead) != 0;

        private byte[] ReadPicture() => (_doubleBuffer & BufferReadB) != 0 && _pictureB != null ? _pictureB : _pictureA;

        // The word of one plane: pixel 0 is the leftmost bit. The plane mask does not
        // count here: the manual names it for pixel mode and the RasterOp modes only (p18 and p20).
        private ushort ReadPlaneWord(uint offset)
        {
            uint group = (offset & 0x1FFFE) << 3;
            return GatherPlane(ReadPicture(), group, (int)(offset >> 17) & 7);
        }

        private void WritePlane(uint offset, ushort value, bool word)
        {
            uint group = (offset & 0x1FFFE) << 3;
            int plane = (int)(offset >> 17) & 7;
            byte planeBit = (byte)(1 << plane);
            if (word || (offset & 1) == 0)
            {
                ulong pixels = SpreadToPixels(word ? (byte)(value >> 8) : (byte)value) << plane;
                StorePixels(group, pixels, AllPixels * planeBit);
            }
            if (word || (offset & 1) != 0)
            {
                StorePixels(group + 8, SpreadToPixels((byte)value) << plane, AllPixels * planeBit);
            }
        }

        // Pixel mode: a masked plane reads 0 and is not written (manual p18 and p20).
        private ushort ReadTwoPixels(uint pixel)
        {
            byte[] picture = ReadPicture();
            return (ushort)(((picture[pixel] & _planeMask) << 8) | (picture[pixel + 1] & _planeMask));
        }

        private void WritePixels(uint pixel, ushort value, bool word)
        {
            if (word)
            {
                StorePixel(pixel, (byte)(value >> 8));
                pixel++;
            }
            StorePixel(pixel, (byte)value);
        }

        private void StorePixel(uint pixel, byte value)
        {
            byte mask = _planeMask;
            if (_onePicture)
            {
                _screenIsOld = true;
                ref byte old = ref _pictureA[pixel];
                old = (byte)((old & ~mask) | (value & mask));
                return;
            }
            PrepareWrite(out bool writeA, out bool writeB);
            if (writeA) _pictureA[pixel] = (byte)((_pictureA[pixel] & ~mask) | (value & mask));
            if (writeB) _pictureB![pixel] = (byte)((_pictureB[pixel] & ~mask) | (value & mask));
        }

        // Eight pixels that start at a multiple of eight, the left one in bits 63-56. Only the
        // bits set in "mask" are written.
        private void StorePixels(uint pixel, ulong pixels, ulong mask)
        {
            if (_onePicture)
            {
                _screenIsOld = true;
                StorePixels(_pictureA, pixel, pixels, mask);
                return;
            }
            PrepareWrite(out bool writeA, out bool writeB);
            if (writeA) StorePixels(_pictureA, pixel, pixels, mask);
            if (writeB) StorePixels(_pictureB!, pixel, pixels, mask);
        }

        private static void StorePixels(byte[] picture, uint pixel, ulong pixels, ulong mask)
        {
            Span<byte> group = picture.AsSpan((int)pixel, 8);
            ulong old = BinaryPrimitives.ReadUInt64BigEndian(group);
            BinaryPrimitives.WriteUInt64BigEndian(group, (old & ~mask) | (pixels & mask));
        }

        // Which pictures a write goes to. The first write to only one of them makes the second.
        private void PrepareWrite(out bool writeA, out bool writeB)
        {
            _screenIsOld = true;
            int noWrite = _doubleBuffer & (BufferNoWriteA | BufferNoWriteB);
            writeA = (noWrite & BufferNoWriteA) == 0;
            writeB = (noWrite & BufferNoWriteB) == 0;
            if (_pictureB == null)
            {
                if (writeA == writeB) writeB = false;
                else _pictureB = (byte[])_pictureA.Clone();
                FindOnePicture();
            }
        }

        // True while every read and write goes to picture A alone: no second picture was made, and no
        // bit of the double buffer register holds back a read or a write.
        private void FindOnePicture()
            => _onePicture = _pictureB == null
                && (_doubleBuffer & (BufferNoWriteA | BufferNoWriteB | BufferFastRead)) == 0;

        // ── The DMA window ────────────────────────────────────────────────

        // The window gives the pixels of a rectangle one after another (manual p19 and p38): the
        // board counts the address bits above 3, the bus gives bits 3 to 0. After the last of the
        // (width + 1) x 16 pixels of a line the counter goes to the next line.
        private uint DmaPixel(uint offset) => (_dmaGroup << 4) | (offset & 0xE);

        // The counter moves on with the access that reaches the last of its 16 pixels; the manual
        // does not say on which access it does. A choice.
        private void AdvanceDma(uint offset, bool word)
        {
            uint last = (offset & 0xF) + (word ? 1u : 0u);
            if (last != 15) return;
            _dmaColumn++;
            _dmaGroup++;
            if (_dmaColumn > _dmaWidth)
            {
                _dmaGroup += (uint)((_width >> 4) - _dmaColumn);
                _dmaColumn = 0;
            }
            _dmaGroup &= 0xFFFF;
        }

        private ushort ReadDmaWindow(uint offset, bool word, bool effects)
        {
            ushort value = ReadTwoPixels(DmaPixel(offset));
            if (effects) AdvanceDma(offset, word);
            return value;
        }

        private void WriteDmaWindow(uint offset, ushort value, bool word)
        {
            WritePixels(DmaPixel(offset) | (offset & 1), value, word);
            AdvanceDma(offset, word);
        }

        // ── Memory through the RasterOp chips ─────────────────────────────

        private int RasterMode() => (_control >> RasterModeShift) & 7;

        // The memory is 128 bits wide: every access reaches sixteen pixels, a word of each plane.
        private static uint PixelGroup(uint offset, int mode)
            => (mode & ModePixels) != 0 ? offset & 0xFFFF0 : (offset & 0x1FFFE) << 3;

        private ushort ReadThroughChips(uint offset, bool effects)
        {
            int mode = RasterMode();
            if (effects)
            {
                int modeBit = 1 << mode;
                bool destination = (ReadLoadsDestination & modeBit) != 0;
                bool source = (ReadLoadsSource & modeBit) != 0;
                if (destination || source)
                {
                    byte[] picture = ReadPicture();
                    uint group = PixelGroup(offset, mode);
                    ulong left = LoadPixels(picture, group);
                    ulong right = LoadPixels(picture, group + 8);
                    for (int plane = 0; plane < PlaneCount; plane++)
                    {
                        ref RasterOpChip chip = ref _chips[plane];
                        ushort planeWord = GatherPlane(left, right, plane);
                        if (destination) chip.LoadDestination(planeWord);
                        if (source) chip.LoadSource(planeWord);
                    }
                }
            }

            if (FastRead()) return 0;
            return (mode & ModePixels) != 0 ? ReadTwoPixels(offset & 0xFFFFE) : ReadPlaneWord(offset);
        }

        private void WriteThroughChips(uint offset, ushort value, bool word)
        {
            int mode = RasterMode();
            int modeBit = 1 << mode;
            uint group = PixelGroup(offset, mode);

            // A hidden read gives the chips the old pixels first.
            bool destination = (WriteLoadsDestination & modeBit) != 0;
            ulong oldLeft = 0;
            ulong oldRight = 0;
            if (destination)
            {
                byte[] picture = ReadPicture();
                oldLeft = LoadPixels(picture, group);
                oldRight = LoadPixels(picture, group + 8);
            }

            bool source = (WriteLoadsSource & modeBit) != 0;
            bool pixelSource = (mode & ModePixels) != 0;

            // In word modes a byte is on both halves of the data lines. A choice: the 68000 does so,
            // the manual does not speak of it.
            ushort busWord = word ? value : (ushort)((byte)value * 0x0101);

            ulong newLeft = 0;
            ulong newRight = 0;
            for (int plane = 0; plane < PlaneCount; plane++)
            {
                ref RasterOpChip chip = ref _chips[plane];
                if (destination) chip.LoadDestination(GatherPlane(oldLeft, oldRight, plane));
                if (source) chip.LoadSource(pixelSource ? PixelSourceWord(busWord, plane) : busWord);
                ushort output = chip.Output();
                newLeft |= SpreadToPixels((byte)(output >> 8)) << plane;
                newRight |= SpreadToPixels((byte)output) << plane;
            }

            WrittenPixels(offset, word, mode, out ulong writeLeft, out ulong writeRight);
            ulong planes = AllPixels * _planeMask;
            if (writeLeft != 0) StorePixels(group, newLeft, writeLeft & planes);
            if (writeRight != 0) StorePixels(group + 8, newRight, writeRight & planes);
        }

        // What a write of pixels puts in the source register of a plane (manual p22 and p26): with a byte
        // all sixteen bits get the bit of that plane; with a word the bits go D8, D0, D8, D0 and
        // so on for plane 0, D9, D1 and so on for plane 1. A byte is on both halves of the data
        // lines, which gives the first rule from the second.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ushort PixelSourceWord(ushort busWord, int plane)
        {
            uint bits = (uint)busWord >> plane;
            return (ushort)((((bits >> 8) & 1) * 0xAAAA) | ((bits & 1) * 0x5555));
        }

        // Which of the sixteen pixels a write changes, 0xFF for each.
        private static void WrittenPixels(uint offset, bool word, int mode, out ulong left, out ulong right)
        {
            left = 0;
            right = 0;
            if (mode is ModePixels or (ModePixels | 2))
            {
                ulong pixels = (word ? 0xFFFF_0000_0000_0000ul : 0xFF00_0000_0000_0000ul) >> (int)((offset & 7) << 3);
                if ((offset & 8) == 0) left = pixels;
                else right = pixels;
                return;
            }

            // Eight pixels for a byte, sixteen for a word. In the parallel pixel modes the address
            // counts pixels, in the word modes bytes of a plane.
            uint half = (mode & ModePixels) != 0 ? offset & 8 : offset & 1;
            if (word || half == 0) left = ulong.MaxValue;
            if (word || half != 0) right = ulong.MaxValue;
        }

        // ── Bits and pixels ───────────────────────────────────────────────

        private const ulong AllPixels = 0x0101_0101_0101_0101;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong LoadPixels(byte[] picture, uint pixel)
            => BinaryPrimitives.ReadUInt64BigEndian(picture.AsSpan((int)pixel, 8));

        private static ushort GatherPlane(byte[] picture, uint pixel, int plane)
            => GatherPlane(LoadPixels(picture, pixel), LoadPixels(picture, pixel + 8), plane);

        // One bit of each of sixteen pixels as a word, the left pixel in bit 15. The multiply adds
        // bit 8k of the pixels up at bit 56 + k.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ushort GatherPlane(ulong left, ulong right, int plane)
        {
            const ulong Collect = 0x0102_0408_1020_4080;
            ulong upper = (((left >> plane) & AllPixels) * Collect) >> 56;
            ulong lower = (((right >> plane) & AllPixels) * Collect) >> 56;
            return (ushort)((upper << 8) | lower);
        }

        // The other way: eight bits to bit 0 of eight pixels. Byte k of the copy keeps bit k only, and
        // the add carries it into bit 7 of that byte.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong SpreadToPixels(byte bits)
        {
            ulong kept = (bits * AllPixels) & 0x8040_2010_0804_0201;
            return ((kept + 0x7F7F_7F7F_7F7F_7F7F) >> 7) & AllPixels;
        }

        // ── Picture ───────────────────────────────────────────────────────

        private void DrawScreen()
        {
            if (!_screenIsOld) return;
            _screenIsOld = false;
            if (!IsVideoEnabled)
            {
                _screen.AsSpan().Fill(Opaque);
                return;
            }

            byte[] picture = _showB && _pictureB != null ? _pictureB : _pictureA;
            ReadOnlySpan<byte> pixels = picture.AsSpan(0, _screen.Length);
            Span<uint> screen = _screen;
            uint[] palette = _palette;
            for (int i = 0; i < screen.Length && i < pixels.Length; i++) screen[i] = palette[pixels[i]];
        }

        // One RasterOp chip (manual p32 to p35, table 3-4): it makes a word of one plane from a source,
        // a pattern and the old word.
        private struct RasterOpChip
        {
            private ushort _destination;

            // Source 1 is the right word, source 2 the left one.
            private ushort _right;
            private ushort _left;
            private ushort _pattern;
            private ushort _firstMask;
            private ushort _lastMask;
            private ushort _shift;
            private byte _function;
            private byte _width;
            private byte _count;
            private byte _flag;

            // The masks that count for the word being made.
            private ushort _mask;

            private const ushort ShiftDirection = (ushort)SunCgTwoShiftBits.SourceLoad;
            private const ushort ShiftWritable = ShiftDirection | 0x000F;

            public readonly ushort Read(uint register)
            {
                switch ((SunCgTwoRasterRegister)(register & 15))
                {
                    case SunCgTwoRasterRegister.Destination: return _destination;
                    case SunCgTwoRasterRegister.SourceLow: return _right;
                    case SunCgTwoRasterRegister.SourceHigh: return _left;
                    case SunCgTwoRasterRegister.Pattern: return _pattern;
                    case SunCgTwoRasterRegister.FirstMask: return _firstMask;
                    case SunCgTwoRasterRegister.LastMask: return _lastMask;
                    case SunCgTwoRasterRegister.Shift: return _shift;
                    case SunCgTwoRasterRegister.Function: return _function;
                    case SunCgTwoRasterRegister.Width: return _width;
                    case SunCgTwoRasterRegister.Counter: return _count;
                    case SunCgTwoRasterRegister.DecoderOutput: return Output();
                    case SunCgTwoRasterRegister.Flag: return _flag;
                    default: return 0;
                }
            }

            public void Write(uint register, ushort value)
            {
                switch ((SunCgTwoRasterRegister)(register & 15))
                {
                    case SunCgTwoRasterRegister.Destination: _destination = value; break;
                    case SunCgTwoRasterRegister.SourceLow: _right = value; break;
                    case SunCgTwoRasterRegister.SourceHigh: _left = value; break;
                    case SunCgTwoRasterRegister.Pattern: _pattern = value; break;
                    case SunCgTwoRasterRegister.FirstMask: _firstMask = value; SelectMask(); break;
                    case SunCgTwoRasterRegister.LastMask: _lastMask = value; SelectMask(); break;
                    case SunCgTwoRasterRegister.Shift: _shift = (ushort)(value & ShiftWritable); break;
                    case SunCgTwoRasterRegister.Function: _function = (byte)value; break;
                    case SunCgTwoRasterRegister.Width: _width = (byte)value; SelectMask(); break;
                    case SunCgTwoRasterRegister.Counter: _count = (byte)value; SelectMask(); break;
                    case SunCgTwoRasterRegister.LoadDestination: LoadDestination(value); break;
                    case SunCgTwoRasterRegister.LoadSource: LoadSource(value); break;
                    case SunCgTwoRasterRegister.Flag: _flag = (byte)value; break;
                    default: break; // the output cannot be written
                }
            }

            // The old word comes in. It belongs to the word number the counter shows now; then the
            // counter counts down, and from 0 back to the width (manual p34 and p35).
            public void LoadDestination(ushort value)
            {
                _destination = value;
                SelectMask();
                _count = _count == 0 ? _width : (byte)(_count - 1);
            }

            // A source word comes in and pushes the one before it to the other side (manual p34). With
            // direction 1 the words of a line come from left to right, with 0 from right to left.
            public void LoadSource(ushort value)
            {
                if ((_shift & ShiftDirection) != 0)
                {
                    _left = _right;
                    _right = value;
                }
                else
                {
                    _right = _left;
                    _left = value;
                }
            }

            // The first mask counts for the first word of a line, when the counter equals the
            // width, and the second for the last word, when it is 0 (manual p35). Table 3-4 names them the
            // other way round; p35 and memreg.h (mrc_mask1, mrc_mask2) agree and are followed.
            private void SelectMask()
            {
                int mask = 0;
                if (_count == _width) mask |= _firstMask;
                if (_count == 0) mask |= _lastMask;
                _mask = (ushort)mask;
            }

            // The output: a bit of the function register for each bit, picked by pattern, source and
            // old bit; where the mask is 1 the old bit stays (manual p33 and p35).
            public readonly ushort Output()
            {
                uint source = OperandOfSource();
                uint old = _destination;
                uint pattern = _pattern;
                uint function = _function;
                uint withPattern = Combine(function >> 4, source, old);
                uint without = Combine(function, source, old);
                uint result = (withPattern & pattern) | (without & ~pattern);
                return (ushort)((result & ~(uint)_mask) | (old & _mask));
            }

            // The two source words as 32 bits, left then right. Shift 0 to 15 takes the sixteen bits that
            // lie that far from the right end; with direction 1 and shift 0 they are the left word.
            private readonly uint OperandOfSource()
            {
                uint both = ((uint)_left << 16) | _right;
                int shift = _shift & 15;
                if (shift == 0 && (_shift & ShiftDirection) != 0) shift = 16;
                return (both >> shift) & 0xFFFF;
            }

            // Four bits of the function: source and old bit pick one.
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static uint Combine(uint function, uint source, uint old)
            {
                uint result = 0;
                if ((function & 1) != 0) result |= ~source & ~old;
                if ((function & 2) != 0) result |= ~source & old;
                if ((function & 4) != 0) result |= source & ~old;
                if ((function & 8) != 0) result |= source & old;
                return result;
            }
        }
    }
}
