//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The TCX in its 8-bit form, the screen on a SPARCstation 4 board: the FastSbusVideo (FSV)
    /// chip, a Bt458 RAMDAC, an ICS2572 clock chip and one megabyte of video memory.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// No manual was found. The facts come from the driver of the chip in the SPARCstation 4 PROM
    /// (ss4.bin 0x1593C to 0x1994C, FCode); "PROM 0x..." is the place in that file. What the PROM
    /// does not show is under "Assumptions".
    /// <para><b>Windows, by offset in the SBus slot (PROM 0x15A08 to 0x15A47, mapped at 0x19530)</b></para>
    ///  - 0x200000 and 0x240000: the Bt458, a byte in bits 31:24 of each word. The PROM reads the
    ///    address register at the first (0x1842B) and writes it at the second (0x1843F).
    ///  - 0x280000: the ICS2572, bits 27:24 (0x17E2A, 0x17E47).
    ///  - 0x300000 (THC) and 0x700000 (TEC): the same registers (0x16042 to 0x161A0). The PROM
    ///    writes the timing in the TEC and reads it in the THC. The miscellaneous register is at
    ///    +0x98 in the TEC (0x160F8) and at +0x818 in the THC (0x16105).
    ///  - 0x800000: the video memory; 0x900000: a second megabyte, not fitted (0x17A1F).
    ///  - 0x4000000 and 0x6000000: the drawing spaces, 0x800000 bytes each ("reg", 0x19645).
    /// <para><b>Registers</b></para>
    /// The PROM holds a drawing of the bits of each: configuration 0x16669, sensebus 0x1673D,
    /// miscellaneous 0x16811 (bit 10 video on, bit 5 interrupt at vertical blank on, bit 4 that
    /// interrupt), line count 0x16B5C ("RO", read only), strapping 0x16BA6, timing 0x16CBF to
    /// 0x16F0F.
    /// <para><b>The picture</b></para>
    /// 1152x900 at 66 Hz, chosen with the monitor sense 3: the PROM's "pick-resolution" (0x19418)
    /// takes r1152x900x92 (0x190B4) for it, 1504 pixels of 93 MHz a line and 937 lines. One
    /// <see cref="Tick"/> is one frame.
    /// <para><b>Assumptions</b></para>
    ///  - The drawing words. The PROM never draws with them; it only names the first space's
    ///    raster operation ("stip-rop"), its steps of 2^5 pixels ("stipple-align" 5) and the
    ///    2^5 pixels of a copy ("blit-width" 5), all at 0x19645. That a drawing space has eight
    ///    bytes for each pixel, that a doubleword store starts a drawing at the pixel its address
    ///    names, and the fields of the word are taken from the NetBSD driver sys/dev/sbus/tcx.c
    ///    (revision 1.69). Bits 63:60 are the raster operation. <see cref="Stipple"/>: bits 39:32
    ///    the colour, bits 31:0 which of the 32 pixels are drawn, bit 31 the leftmost.
    ///    <see cref="Blit"/>: bits 28:24 the number of pixels less one, bits 23:0 the first pixel
    ///    to copy from.
    ///  - Raster operation 3 is a plain copy (the same driver). The other fifteen are taken to
    ///    be numbered as in X11, where 3 is copy too (<see cref="Combine"/>).
    ///  - The configuration register reads revision 0 and identity 0: the PROM only wants the
    ///    other bits to be 0 (0x173B0), and takes revision 2 for a different chip (0x1641E).
    ///  - The interrupt is cleared by writing its bit, as on the cgsix, or by switching it off.
    ///  - The line counter runs with the machine's time, whatever is written to it.
    ///  - A drawing space reads 0. The missing megabyte reads 0 and takes no writes, so the PROM
    ///    finds one megabyte (0x17A1F). Other offsets in the register window read 0.
    ///  - The monitor is one with sense 3; the board has one megabyte of video memory.
    /// <para><b>Not built</b></para>
    /// The 24-bit form (S24), its cursor, and the "VISCA" line to a monitor, which stays silent.
    /// </remarks>
    [Chip(66,
        Name = "TCX",
        Manufacturer = "Sun Microsystems",
        Description = "Colour frame buffer of the SPARCstation 4, 8-bit indexed, 1152x900: FastSbusVideo chip, Bt458 RAMDAC, ICS2572 clock, SBus",
        PartNumber = "TCX",
        Year = 1994)]
    // The offsets count from StartAddress, which is 0x200000 of the slot.
    [ChipRegisterMap(typeof(SunTcxDacPort), RegionName = "Colour chip")]
    [ChipRegisterMap(typeof(SunTcxClockRegister), BaseOffset = 0x08_0000, RegionName = "Clock chip")]
    [ChipRegisterMap(typeof(SunTcxRegister), BaseOffset = 0x50_0000, RegionName = "Video chip", RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipIndirectRegisterMap(typeof(SunRamdacRegister), RegionName = "Colour chip registers")]
    public sealed class SunTcx : ChipBase, IDisplayChip, IMemoryDevice, IIndirectRegisterFile
    {
        private readonly uint _slotBase;
        private readonly byte[] _vram = new byte[VideoMemoryBytes];
        private readonly VideoMemoryWindow _videoMemory;
        private readonly DrawingSpace _stipple;
        private readonly DrawingSpace _blit;
        private readonly SunBt458 _dac = new SunBt458();
        private readonly SunIcs2572 _clock = new SunIcs2572();
        private readonly uint[] _registers = new uint[RegisterCount];
        private readonly byte[] _blitPixels = new byte[PixelsPerDrawing];
        private readonly uint[] _displayBuffer = new uint[ScreenWidth * ScreenHeight];
        private readonly FrameRateTracker _frameTracker = new FrameRateTracker();
        private DisplayCapabilities _capabilities;
        private DisplayStatistics _stats;
        private bool _hasNewFrame;
        private bool _irq;

        private const int ScreenWidth = 1152;
        private const int ScreenHeight = 900;
        private const int VideoMemoryBytes = 0x0010_0000;
        private const uint PixelMask = VideoMemoryBytes - 1;
        private const int PixelsPerDrawing = 32;
        private const uint Black = 0xFF00_0000u;

        // The register window: from the RAMDAC to the end of the TEC page.
        private const uint WindowOffset = 0x0020_0000u;
        private const uint WindowBytes = 0x0050_1000u;
        private const uint PageMask = ~0xFFFu;
        private const uint DacPage = 0x0020_0000u;
        private const uint DacWritePage = 0x0024_0000u;
        private const uint ClockPage = 0x0028_0000u;
        private const uint ThcPage = 0x0030_0000u;
        private const uint TecPage = 0x0070_0000u;
        private const uint VideoMemoryOffset = 0x0080_0000u;
        private const uint StippleOffset = 0x0400_0000u;
        private const uint BlitOffset = 0x0600_0000u;

        // The registers, by offset in the TEC (PROM 0x16042 to 0x161A0).
        private const uint RegisterBytes = 0x100u;
        private const int RegisterCount = (int)RegisterBytes / 4;
        private const uint ConfigOffset = 0x00u;
        private const uint StrappingOffset = 0x40u;
        private const uint SensebusOffset = 0x80u;
        private const uint MiscOffset = 0x98u;
        private const uint MiscOffsetInThc = 0x818u;
        private const uint LineCountOffset = 0x9Cu;
        private const uint FirstHorizontalOffset = 0xA0u;
        private const uint HorizontalEndOffset = 0xB0u;
        private const uint FirstVerticalOffset = 0xC0u;
        private const uint VerticalEndOffset = 0xCCu;

        // Which bits a write stores, from the PROM's self tests ("test-config" 0x173B0 and on).
        private const uint ConfigStored = 0x0000_8000u;
        private const uint SensebusStored = 0x0F00_0000u;
        private const uint MiscStored = 0x2F00_04E0u;
        private const uint StrappingStored = 0xBC0F_DFFFu;
        private const uint HorizontalStored = 0x1FFu;
        private const uint VerticalStored = 0x7FFu;

        // Monitor sense, bits 30:28 of the sensebus register (PROM 0x17153).
        private const uint MonitorSense = 3u << 28;

        // Bits of the miscellaneous register (PROM 0x16811; 0x17166 sets bit 10 to turn the picture on).
        private const uint MiscVideoEnable = 0x400u;
        private const uint MiscInterruptEnable = 0x20u;
        private const uint MiscInterrupt = 0x10u;

        // The horizontal registers count in units of 4 pixels (PROM "set-resolution", 0x19280).
        private const long PixelsPerCount = 4;
        private const long NanosecondsPerSecond = 1_000_000_000;

        /// <summary>
        /// The frame rate: 93.03 MHz / 1504 / 937.
        /// </summary>
        public const double RefreshHz = 66.0;

        /// <summary>
        /// The state of the interrupt line.
        /// </summary>
        /// <param name="asserted">
        /// True while the chip asks for service.
        /// </param>
        public delegate void InterruptOutput(bool asserted);

        /// <summary>
        /// The machine's emulated time, for the line counter.
        /// </summary>
        /// <returns>
        /// Nanoseconds; never backwards.
        /// </returns>
        public delegate long EmulatedNanosecondsSource();

        /// <summary>
        /// Builds the chip for a slot.
        /// </summary>
        /// <param name="slotBase">
        /// The first physical address of the SBus slot.
        /// </param>
        public SunTcx(uint slotBase)
        {
            Name = "TCX";
            _slotBase = slotBase;
            _videoMemory = new VideoMemoryWindow(this, slotBase + VideoMemoryOffset);
            _stipple = new DrawingSpace("TCX stipple space", slotBase + StippleOffset, Stipple);
            _blit = new DrawingSpace("TCX blit space", slotBase + BlitOffset, Blit);
            _capabilities = new DisplayCapabilities
            {
                Width = ScreenWidth,
                Height = ScreenHeight,
                ScaleFactor = 1,
                RefreshRate = RefreshHz,
                ColorDepth = 8,
                DisplayName = "Sun TCX (SPARCstation 4)",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = "Color 1152x900 @ 66 Hz 8-bit indexed",
                RenderingMode = DisplayRenderingMode.Frame,
                SupportedVideoModes = new[] { "1152x900 @ 66 Hz, 8-bit indexed colour" },
            };
        }

        /// <summary>
        /// The interrupt line changed.
        /// </summary>
        public event InterruptOutput? OnInterrupt;

        /// <summary>
        /// The machine's emulated clock. Without it the line counter stands at 0.
        /// </summary>
        public EmulatedNanosecondsSource? TimeSource { get; set; }

        /// <summary>
        /// The video memory, slot offset 0x800000.
        /// </summary>
        public IMemoryDevice VideoMemory => _videoMemory;

        /// <summary>
        /// The stipple space, slot offset 0x4000000.
        /// </summary>
        public IMemoryDevice StippleSpace => _stipple;

        /// <summary>
        /// The blit space, slot offset 0x6000000.
        /// </summary>
        public IMemoryDevice BlitSpace => _blit;

        /// <summary>
        /// True while the picture is on; the screen is black otherwise.
        /// </summary>
        public bool VideoEnabled => (_registers[MiscOffset >> 2] & MiscVideoEnable) != 0;

        /// <inheritdoc/>
        public uint StartAddress => _slotBase + WindowOffset;

        /// <inheritdoc/>
        public uint EndAddress => StartAddress + WindowBytes - 1;

        /// <inheritdoc/>
        public uint Size => WindowBytes;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public DisplayCapabilities Capabilities => _capabilities;

        /// <summary>
        /// True once after each frame; reading it clears it.
        /// </summary>
        public bool HasNewFrame
        {
            get
            {
                bool hadNewFrame = _hasNewFrame;
                _hasNewFrame = false;
                return hadNewFrame;
            }
        }

        /// <summary>
        /// Power-on: every register 0, so the screen is black until software turns it on.
        /// </summary>
        public override void Reset()
        {
            Array.Clear(_registers);
            Array.Clear(_vram);
            _stipple.Reset();
            _blit.Reset();
            _dac.Reset();
            _clock.Reset();
            _hasNewFrame = false;
            SetInterrupt(false);
        }

        /// <summary>
        /// One frame: the start of vertical blank.
        /// </summary>
        public override void Tick()
        {
            if (!IsEnabled)
            {
                return;
            }
            _hasNewFrame = true;
            _frameTracker.RecordFrame();
            _stats.FrameCount = _frameTracker.FrameCount;
            _stats.CurrentFPS = _frameTracker.CurrentFPS;
            _stats.LastFrameTime = _frameTracker.LastFrameTimeMs;
            _stats.DroppedFrames = _frameTracker.DroppedFrames;
            if ((_registers[MiscOffset >> 2] & MiscInterruptEnable) != 0)
            {
                SetInterrupt(true);
            }
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - StartAddress < WindowBytes;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read(address, peek: false);

        /// <summary>
        /// Reads a register without stepping the palette.
        /// </summary>
        /// <param name="address">
        /// The physical address.
        /// </param>
        /// <returns>
        /// The register's byte.
        /// </returns>
        public override byte PeekByte(uint address) => Read(address, peek: true);

        /// <summary>
        /// Reads a register inside the colour chip, without going through its address port.
        /// </summary>
        /// <param name="channel">
        /// Always 0: the card has one colour chip.
        /// </param>
        /// <param name="registerIndex">
        /// The register number, a <see cref="SunRamdacRegister"/>.
        /// </param>
        /// <returns>
        /// The byte the register holds.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex) => _dac.PeekControl(registerIndex);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _slotBase;
            uint inPage = offset & ~PageMask;
            uint lane = offset & 3;
            switch (offset & PageMask)
            {
                case DacPage:
                case DacWritePage:
                    if (lane == 0)
                    {
                        _dac.Write((int)(inPage >> 2) & 3, value);
                    }
                    return;
                case ClockPage:
                    if (inPage == 0)
                    {
                        _clock.Write(value);
                    }
                    return;
                case ThcPage:
                case TecPage:
                    if (TryRegister(offset, out uint register))
                    {
                        int shift = (3 - (int)lane) * 8;
                        WriteRegister(register, 0xFFu << shift, (uint)value << shift);
                    }
                    return;
            }
        }

        /// <inheritdoc/>
        public DisplayStatistics GetDisplayStatistics()
        {
            _stats.VideoMode = _capabilities.VideoMode;
            return _stats;
        }

        /// <inheritdoc/>
        public ReadOnlySpan<uint> GetDisplayBufferSpan() => GetDisplayBuffer().AsSpan();

        /// <inheritdoc/>
        public uint[]? GetDisplayBuffer()
        {
            if (!VideoEnabled)
            {
                Array.Fill(_displayBuffer, Black);
                return _displayBuffer;
            }
            ReadOnlySpan<uint> colours = _dac.Argb;
            byte mask = _dac.ReadMask;
            for (int i = 0; i < _displayBuffer.Length; i++)
            {
                _displayBuffer[i] = colours[_vram[i] & mask];
            }
            return _displayBuffer;
        }

        /// <inheritdoc/>
        public void SetActive(bool active) => _capabilities.IsActive = active;

        /// <summary>
        /// Draws up to 32 pixels of one colour.
        /// </summary>
        /// <param name="pixel">
        /// The pixel the store's address names. Drawing starts at a multiple of 32
        /// ("stipple-align" 5, PROM 0x19645).
        /// </param>
        /// <param name="command">
        /// The doubleword stored.
        /// </param>
        public void Stipple(uint pixel, ulong command)
        {
            int operation = (int)(command >> 60);
            byte colour = (byte)(command >> 32);
            uint drawn = (uint)command;
            uint first = pixel & PixelMask & ~(uint)(PixelsPerDrawing - 1);
            for (int i = 0; i < PixelsPerDrawing; i++)
            {
                if ((drawn & (0x8000_0000u >> i)) != 0)
                {
                    ref byte target = ref _vram[first + (uint)i];
                    target = Combine(operation, colour, target);
                }
            }
        }

        /// <summary>
        /// Copies up to 32 pixels.
        /// </summary>
        /// <param name="pixel">
        /// The pixel the store's address names: the first one written.
        /// </param>
        /// <param name="command">
        /// The doubleword stored.
        /// </param>
        public void Blit(uint pixel, ulong command)
        {
            int operation = (int)(command >> 60);
            int count = (int)((command >> 24) & (PixelsPerDrawing - 1)) + 1;
            uint source = (uint)command & 0x00FF_FFFFu;
            // All are read before the first is written, so the two stretches may overlap.
            for (int i = 0; i < count; i++)
            {
                _blitPixels[i] = _vram[(source + (uint)i) & PixelMask];
            }
            for (int i = 0; i < count; i++)
            {
                ref byte target = ref _vram[(pixel + (uint)i) & PixelMask];
                target = Combine(operation, _blitPixels[i], target);
            }
        }

        // X11 numbers its 16 functions so: 1 and, 3 copy, 5 no change, 6 exclusive or, 7 or, 10 not target.
        private static byte Combine(int operation, byte source, byte target)
        {
            int result = 0;
            if ((operation & 1) != 0)
            {
                result |= source & target;
            }
            if ((operation & 2) != 0)
            {
                result |= source & ~target;
            }
            if ((operation & 4) != 0)
            {
                result |= ~source & target;
            }
            if ((operation & 8) != 0)
            {
                result |= ~source & ~target;
            }
            return (byte)result;
        }

        // The register an offset in the THC or the TEC page names, as its offset in the TEC.
        private static bool TryRegister(uint offset, out uint register)
        {
            register = offset & ~PageMask & ~3u;
            if ((offset & PageMask) == ThcPage && register == MiscOffsetInThc)
            {
                register = MiscOffset;
            }
            return register < RegisterBytes;
        }

        private static uint StoredBits(uint register)
        {
            switch (register)
            {
                case ConfigOffset:
                    return ConfigStored;
                case StrappingOffset:
                    return StrappingStored;
                case SensebusOffset:
                    return SensebusStored;
                case MiscOffset:
                    return MiscStored;
                case LineCountOffset:
                    return 0;
                default:
                    if (register >= FirstHorizontalOffset && register <= HorizontalEndOffset)
                    {
                        return HorizontalStored;
                    }
                    return register >= FirstVerticalOffset && register <= VerticalEndOffset ? VerticalStored : uint.MaxValue;
            }
        }

        private byte Read(uint address, bool peek)
        {
            uint offset = address - _slotBase;
            uint inPage = offset & ~PageMask;
            uint lane = offset & 3;
            switch (offset & PageMask)
            {
                case DacPage:
                case DacWritePage:
                    return lane == 0 ? _dac.Read((int)(inPage >> 2) & 3, peek) : (byte)0;
                case ClockPage:
                    return inPage == 0 ? _clock.Read() : (byte)0;
                case ThcPage:
                case TecPage:
                    return TryRegister(offset, out uint register)
                        ? (byte)(ReadRegister(register) >> ((3 - (int)lane) * 8))
                        : (byte)0;
                default:
                    return 0;
            }
        }

        private uint ReadRegister(uint register)
        {
            uint value = _registers[register >> 2];
            return register switch
            {
                SensebusOffset => value | MonitorSense,
                MiscOffset => _irq ? value | MiscInterrupt : value,
                LineCountOffset => CurrentLine(),
                _ => value,
            };
        }

        private void WriteRegister(uint register, uint lanes, uint value)
        {
            uint stored = lanes & StoredBits(register);
            ref uint cell = ref _registers[register >> 2];
            cell = (cell & ~stored) | (value & stored);
            if (register == MiscOffset && ((value & MiscInterrupt) != 0 || (cell & MiscInterruptEnable) == 0))
            {
                SetInterrupt(false);
            }
        }

        // The line the beam is on. A line and a frame are one count longer than their last register:
        // the PROM takes 1 off before it adds up the parts ("set-resolution", 0x19280).
        private uint CurrentLine()
        {
            long pixelClock = _clock.FrequencyHz;
            if (TimeSource == null || pixelClock == 0)
            {
                return 0;
            }
            long pixelsPerLine = (_registers[HorizontalEndOffset >> 2] + 1) * PixelsPerCount;
            long lines = _registers[VerticalEndOffset >> 2] + 1;
            Int128 pixels = (Int128)TimeSource() * pixelClock / NanosecondsPerSecond;
            return (uint)(long)(pixels / pixelsPerLine % lines);
        }

        private void SetInterrupt(bool asserted)
        {
            if (_irq != asserted)
            {
                _irq = asserted;
                OnInterrupt?.Invoke(asserted);
            }
        }

        // A doubleword store in a drawing space.
        private delegate void DrawingCommand(uint pixel, ulong command);

        /// <summary>
        /// The two megabytes the PROM looks for video memory in; the second is empty.
        /// </summary>
        // A part of the memory map, not one chip: no maker, part number or year is stated.
        // No manual of the TCX was found: the text rests on what the boot PROM does (the class remarks).
        [Chip(0,
            Name = "TCX video memory window",
            Description = "The two megabytes where the boot PROM looks for the video memory of the TCX frame buffer; the second megabyte is empty.")]
        private sealed class VideoMemoryWindow : IMemoryDevice
        {
            private readonly SunTcx _tcx;
            private readonly uint _start;

            private const uint Bytes = 0x0020_0000u;

            internal VideoMemoryWindow(SunTcx tcx, uint start)
            {
                _tcx = tcx;
                _start = start;
            }

            public string Name { get => "TCX video memory"; set { /* fixed */ } }

            public string ChipType => "TCX_VRAM";

            public bool IsEnabled { get; set; } = true;

            public uint StartAddress => _start;

            public uint EndAddress => _start + Bytes - 1;

            public uint Size => Bytes;

            public ushort MemoryType { get; set; }

            public bool IsMappedAddress(uint address) => address - _start < Bytes;

            public byte ReadByte(uint address)
            {
                uint offset = address - _start;
                return offset < VideoMemoryBytes ? _tcx._vram[offset] : (byte)0;
            }

            /// <inheritdoc/>
            /// <remarks>
            /// A read of this part changes nothing, so the debug read gives what the real read gives.
            /// </remarks>
            public byte PeekByte(uint address) => ReadByte(address);

            public void WriteByte(uint address, byte value)
            {
                uint offset = address - _start;
                if (offset < VideoMemoryBytes)
                {
                    _tcx._vram[offset] = value;
                }
            }

            public void Reset() => Array.Clear(_tcx._vram);
        }

        /// <summary>
        /// A drawing space: it gathers the eight bytes of a store and draws at the last one.
        /// </summary>
        // A part of the memory map, not one chip: no maker, part number or year is stated.
        // No manual of the TCX was found: the text rests on what the boot PROM does (the class remarks).
        [Chip(0,
            Name = "TCX drawing space",
            Description = "An address space of the TCX frame buffer that draws: it gathers the eight bytes of a store and draws when the last one comes.")]
        private sealed class DrawingSpace : IMemoryDevice
        {
            private readonly string _name;
            private readonly uint _start;
            private readonly DrawingCommand _draw;
            private ulong _command;

            private const uint Bytes = 0x0080_0000u;
            private const uint LastByte = 7;

            internal DrawingSpace(string name, uint start, DrawingCommand draw)
            {
                _name = name;
                _start = start;
                _draw = draw;
            }

            public string Name { get => _name; set { /* fixed */ } }

            public string ChipType => "TCX_DRAW";

            public bool IsEnabled { get; set; } = true;

            public uint StartAddress => _start;

            public uint EndAddress => _start + Bytes - 1;

            public uint Size => Bytes;

            public ushort MemoryType { get; set; }

            public bool IsMappedAddress(uint address) => address - _start < Bytes;

            public byte ReadByte(uint address) => 0;

            /// <inheritdoc/>
            /// <remarks>
            /// A read of this part changes nothing, so the debug read gives what the real read gives.
            /// </remarks>
            public byte PeekByte(uint address) => ReadByte(address);

            public void WriteByte(uint address, byte value)
            {
                _command = (_command << 8) | value;
                uint offset = address - _start;
                if ((offset & LastByte) == LastByte)
                {
                    _draw(offset >> 3, _command);
                }
            }

            public void Reset() => _command = 0;
        }
    }
}
