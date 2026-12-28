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
    /// The register window of the cgthree, by byte offset from card offset 0x400000.
    /// </summary>
    /// <remarks>
    /// Sun's "SPARCstation 1 S4 Chip Set" (960-1043-03, January 1990), data sheet S4-Video, page 6.
    /// The RAMDAC is selected by address bits 2 and 3 only, so each of its ports answers on the
    /// four bytes of its word; the row is the first byte.
    /// </remarks>
    public enum SunCgThreeRegister
    {
        /// <summary>
        /// Offset 0x00 -- RAMDAC address register.
        /// </summary>
        [System.ComponentModel.Description("RAMDAC address register -- the entry the next colour or control access uses; a write restarts the R, G, B cycle")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DacAddress = 0x00,

        /// <summary>
        /// Offset 0x04 -- RAMDAC colour palette port.
        /// </summary>
        [System.ComponentModel.Description("RAMDAC colour palette -- R, G, B of the addressed entry in turn; the third access steps the address")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        DacPalette = 0x04,

        /// <summary>
        /// Offset 0x08 -- RAMDAC control port.
        /// </summary>
        [System.ComponentModel.Description("RAMDAC control register named by the address register; stored, not acted on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DacControl = 0x08,

        /// <summary>
        /// Offset 0x0C -- RAMDAC overlay palette port.
        /// </summary>
        [System.ComponentModel.Description("RAMDAC overlay palette -- not modelled: reads 0xFF, writes are ignored")]
        DacOverlay = 0x0C,

        /// <summary>
        /// Offset 0x10 -- master control register.
        /// </summary>
        [System.ComponentModel.Description("Master control register -- interrupt, video and timing enable, clock select; 0 after reset")]
        [ChipRegisterBits(typeof(SunS4VideoControlBits), Access = RegisterAccess.ReadWrite)]
        MasterControl = 0x10,

        /// <summary>
        /// Offset 0x11 -- status register.
        /// </summary>
        [System.ComponentModel.Description("Status register -- interrupt pending, monitor sense, memory type; a write clears the interrupt")]
        [ChipRegisterBits(typeof(SunS4VideoStatusBits), Access = RegisterAccess.ReadWrite)]
        Status = 0x11,

        /// <summary>
        /// Offset 0x12 -- cursor start address.
        /// </summary>
        [System.ComponentModel.Description("Cursor start address -- stored, not acted on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorStart = 0x12,

        /// <summary>
        /// Offset 0x13 -- cursor end address.
        /// </summary>
        [System.ComponentModel.Description("Cursor end address -- stored, not acted on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorEnd = 0x13,

        /// <summary>
        /// Offset 0x14 -- horizontal blank set.
        /// </summary>
        [System.ComponentModel.Description("HBS: horizontal blank set, in 8 pixels less one; the length of a line")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HorizontalBlankSet = 0x14,

        /// <summary>
        /// Offset 0x15 -- horizontal blank clear.
        /// </summary>
        [System.ComponentModel.Description("HBC: horizontal blank clear, in 8 pixels less one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HorizontalBlankClear = 0x15,

        /// <summary>
        /// Offset 0x16 -- horizontal sync set.
        /// </summary>
        [System.ComponentModel.Description("HSS: horizontal sync set, in 8 pixels less one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HorizontalSyncSet = 0x16,

        /// <summary>
        /// Offset 0x17 -- horizontal sync clear.
        /// </summary>
        [System.ComponentModel.Description("HSC: horizontal sync clear, in 8 pixels less one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HorizontalSyncClear = 0x17,

        /// <summary>
        /// Offset 0x18 -- composite sync clear.
        /// </summary>
        [System.ComponentModel.Description("CSC: composite sync clear, used for HSC during vertical blanking")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CompositeSyncClear = 0x18,

        /// <summary>
        /// Offset 0x19 -- vertical blank set, high byte.
        /// </summary>
        [System.ComponentModel.Description("VBSH: vertical blank set, bits 11:8; the upper four bits read as zero")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalBlankSetHigh = 0x19,

        /// <summary>
        /// Offset 0x1A -- vertical blank set, low byte.
        /// </summary>
        [System.ComponentModel.Description("VBSL: vertical blank set, bits 7:0, in lines less one; the length of a frame")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalBlankSetLow = 0x1A,

        /// <summary>
        /// Offset 0x1B -- vertical blank clear.
        /// </summary>
        [System.ComponentModel.Description("VBC: vertical blank clear, in lines less one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalBlankClear = 0x1B,

        /// <summary>
        /// Offset 0x1C -- vertical sync set.
        /// </summary>
        [System.ComponentModel.Description("VSS: vertical sync set, in lines")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalSyncSet = 0x1C,

        /// <summary>
        /// Offset 0x1D -- vertical sync clear.
        /// </summary>
        [System.ComponentModel.Description("VSC: vertical sync clear, in lines")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalSyncClear = 0x1D,

        /// <summary>
        /// Offset 0x1E -- transfer cycle hold off set.
        /// </summary>
        [System.ComponentModel.Description("XCS: transfer cycle hold off set -- stored, not acted on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TransferHoldOffSet = 0x1E,

        /// <summary>
        /// Offset 0x1F -- transfer cycle hold off clear.
        /// </summary>
        [System.ComponentModel.Description("XCC: transfer cycle hold off clear -- stored, not acted on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TransferHoldOffClear = 0x1F,
    }

    /// <summary>
    /// Sun cgthree SBus frame buffer (501-1415): the S4-Video chip, its RAMDAC and one megabyte of
    /// video memory, 8 bits a pixel, 1152x900.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// Sun's "SPARCstation 1 S4 Chip Set" (960-1043-03, January 1990): the S4-Video data sheet, pages
    /// 5 to 11, and the SPARCstation 1 Programmer's Model, page 18 and 19 (the video memory and the
    /// RAMDAC). The two disagree on where the control registers are; the data sheet is followed, as
    /// the card's own FCode ("cg3.fth 1.2 89/02/24") writes to the data sheet's addresses.
    /// <para><b>Parts</b></para>
    /// This class is the register window, card offset 0x400000. <see cref="Vram"/> is the video
    /// memory, card offset 0x800000. <see cref="SunSbusFramebuffer.CreateCgThree"/> puts both in a
    /// slot together with the card's PROM.
    /// <para><b>The picture</b></para>
    /// The size is fixed when the chip is built: 1152x900 for Sun's card. The card's FCode programs just that: (187 - 43) times 8 pixels
    /// and 936 - 36 lines, each register holding the number less one. The timing registers are
    /// stored and read back, and do not change the picture. One <see cref="Tick"/> is one frame,
    /// the start of vertical blank.
    /// <para><b>Assumptions</b></para>
    /// The memory type reads 1, the value in the ID word 0xFE010101 the Programmer's Model gives for
    /// the video board. The 66 Hz are rounded: the data sheet's table for 1152x900 (page 20) gives a
    /// pixel clock of 92.9405 MHz and 65.96 Hz. <see cref="SunS4Video"/> has the interrupt and the monitor sense.
    /// <para><b>Not modelled</b></para>
    /// The cursor bus error, the oscillator select and divider, the transfer cycles, the RAMDAC's
    /// control registers (read mask, blink) and overlay palette, the register window's repeats up to
    /// card offset 0x7FFFFF, and the reserved area from 0xC00000, which answers and does nothing.
    /// </remarks>
    [Chip(66,
        Name = "CGTHREE",
        Manufacturer = "Sun Microsystems",
        Description = "Colour frame buffer, 8-bit indexed, 1152x900, S4-Video and Bt458 RAMDAC, SBus",
        PartNumber = "501-1415",
        Year = 1989)]
    [ChipRegisterMap(typeof(SunCgThreeRegister))]
    public sealed class SunCgThree : ChipBase, IDisplayChip, IMemoryDevice
    {
        /// <summary>
        /// The size of the register window: 16 bytes of RAMDAC and 16 registers.
        /// </summary>
        public const uint RegisterWindowSize = SunS4Video.WindowSize;

        /// <summary>
        /// The size of the video memory: "a megabyte of RAM" (Programmer's Model, page 19).
        /// </summary>
        public const uint VideoMemorySize = 0x0010_0000;

        private const int CardWidth = 1152;
        private const int CardHeight = 900;
        private const double RefreshHz = 66.0;
        private const uint Black = 0xFF00_0000u;

        // The four RAMDAC ports, address bits 3:2 (data sheet page 6: A2 = C0, A3 = C1).
        private const uint DacPortMask = 0x0C;
        private const byte MemoryTypeOfTheVideoBoard = 0x01;

        private readonly CgThreeVram _vram;
        private readonly uint[] _displayBuffer;
        private readonly FrameRateTracker _frameTracker = new FrameRateTracker();

        private readonly SunS4Video _video = new SunS4Video(MemoryTypeOfTheVideoBoard);

        private readonly byte[] _cmapR = new byte[256];
        private readonly byte[] _cmapG = new byte[256];
        private readonly byte[] _cmapB = new byte[256];
        private readonly byte[] _dacControl = new byte[256];

        private DisplayCapabilities _capabilities;
        private DisplayStatistics _stats;
        private uint _registerBaseAddress;
        private bool _hasNewFrame;

        private byte _dacAddress;

        // 0, 1, 2: the next palette access is red, green, blue.
        private int _dacComponent;

        // A palette entry is stored only when its blue value is written (Programmer's Model, page 19).
        private byte _heldRed;
        private byte _heldGreen;

        /// <summary>
        /// The state of an output line.
        /// </summary>
        /// <param name="state">
        /// True while the line is active.
        /// </param>
        public delegate void BoolOutput(bool state);

        /// <summary>
        /// The state of the vertical sync.
        /// </summary>
        /// <param name="isActive">
        /// True at the start of vertical blank.
        /// </param>
        public delegate void SyncSignalHandler(bool isActive);

        /// <summary>
        /// The interrupt line changed.
        /// </summary>
        public event BoolOutput? OnIRQ;

        /// <summary>
        /// A vertical blank began.
        /// </summary>
        public event SyncSignalHandler? OnVsync;

        /// <summary>
        /// Builds a cgthree with a grey palette.
        /// </summary>
        /// <remarks>
        /// Only the board that runs OpenBIOS gives a size of its own: the card driver of OpenBIOS maps
        /// 1024 x 768 bytes of video memory and draws lines of 1024 pixels.
        /// </remarks>
        /// <param name="name">
        /// The chip's name.
        /// </param>
        /// <param name="width">
        /// The pixels of a line.
        /// </param>
        /// <param name="height">
        /// The lines of the picture.
        /// </param>
        public SunCgThree(string name = "CGTHREE", int width = CardWidth, int height = CardHeight)
        {
            Name = name;
            _displayBuffer = new uint[width * height];
            _vram = new CgThreeVram(VideoMemorySize, $"{name}_VRAM");
            _video.OnInterrupt += state => OnIRQ?.Invoke(state);
            LoadGreyPalette();
            _capabilities = new DisplayCapabilities
            {
                Width = width,
                Height = height,
                ScaleFactor = 1,
                RefreshRate = RefreshHz,
                ColorDepth = 8,
                DisplayName = "Sun CGTHREE (501-1415)",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 90,
                VideoMode = $"Color {width}x{height} @ 66 Hz 8-bit indexed",
                RenderingMode = DisplayRenderingMode.Frame,
                SupportedVideoModes = new[] { $"{width}x{height} @ 66 Hz, 8-bit indexed colour" },
            };
        }

        /// <summary>
        /// The master control register.
        /// </summary>
        public SunS4VideoControlBits MasterControl => _video.MasterControl;

        /// <summary>
        /// True while the picture is on; the screen is black otherwise.
        /// </summary>
        public bool VideoEnabled => _video.VideoEnabled;

        /// <summary>
        /// The video memory.
        /// </summary>
        public IMemoryDevice Vram => _vram;

        /// <inheritdoc/>
        public uint StartAddress => _registerBaseAddress;

        /// <inheritdoc/>
        public uint EndAddress => _registerBaseAddress + RegisterWindowSize - 1;

        /// <inheritdoc/>
        public uint Size => RegisterWindowSize;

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
        /// Places the register window.
        /// </summary>
        /// <param name="regBase">
        /// Its first physical address.
        /// </param>
        public void SetRegisterBaseAddress(uint regBase) => _registerBaseAddress = regBase;

        /// <summary>
        /// Places the video memory.
        /// </summary>
        /// <param name="vramBase">
        /// Its first physical address.
        /// </param>
        public void SetVramBaseAddress(uint vramBase) => _vram.SetBaseAddress(vramBase);

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
        {
            return address >= _registerBaseAddress && address - _registerBaseAddress < RegisterWindowSize;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read(address, peek: false);

        /// <summary>
        /// Reads a register without stepping the palette.
        /// </summary>
        /// <param name="address">
        /// The physical address.
        /// </param>
        /// <returns>
        /// The register's value.
        /// </returns>
        public byte PeekByte(uint address) => Read(address, peek: true);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _registerBaseAddress;
            if (offset < SunS4Video.FirstRegister)
            {
                WriteDac(offset & DacPortMask, value);
            }
            else if (offset < RegisterWindowSize)
            {
                _video.Write(offset, value);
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
            ReadOnlySpan<byte> pixels = _vram.Bytes;
            for (int i = 0; i < _displayBuffer.Length; i++)
            {
                byte entry = pixels[i];
                _displayBuffer[i] = Black | (uint)(_cmapR[entry] << 16) | (uint)(_cmapG[entry] << 8) | _cmapB[entry];
            }
            return _displayBuffer;
        }

        /// <inheritdoc/>
        public void SetActive(bool active) => _capabilities.IsActive = active;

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
            OnVsync?.Invoke(true);
            _video.VerticalBlank();
        }

        /// <summary>
        /// Power-on: the master control register is 0, so the screen is black until software turns it on.
        /// </summary>
        /// <remarks>
        /// No reset value of the palette and the video memory was found. They get a fixed one here, so
        /// that every run is the same.
        /// </remarks>
        public override void Reset()
        {
            _vram.Reset();
            _video.Reset();
            Array.Clear(_dacControl);
            _dacAddress = 0;
            _dacComponent = 0;
            _hasNewFrame = false;
            LoadGreyPalette();
        }

        private byte Read(uint address, bool peek)
        {
            uint offset = address - _registerBaseAddress;
            if (offset >= RegisterWindowSize)
            {
                return 0xFF;
            }
            return offset < SunS4Video.FirstRegister ? ReadDac(offset & DacPortMask, peek) : _video.Read(offset);
        }

        private byte ReadDac(uint port, bool peek)
        {
            switch (port)
            {
                case (uint)SunCgThreeRegister.DacAddress:
                    return _dacAddress;
                case (uint)SunCgThreeRegister.DacPalette:
                    byte value = _dacComponent switch
                    {
                        0 => _cmapR[_dacAddress],
                        1 => _cmapG[_dacAddress],
                        _ => _cmapB[_dacAddress],
                    };
                    if (!peek)
                    {
                        StepPalette();
                    }
                    return value;
                case (uint)SunCgThreeRegister.DacControl:
                    return _dacControl[_dacAddress];
                default:
                    return 0xFF;
            }
        }

        private void WriteDac(uint port, byte value)
        {
            switch (port)
            {
                case (uint)SunCgThreeRegister.DacAddress:
                    _dacAddress = value;
                    _dacComponent = 0;
                    return;
                case (uint)SunCgThreeRegister.DacPalette:
                    if (_dacComponent == 0)
                    {
                        _heldRed = value;
                    }
                    else if (_dacComponent == 1)
                    {
                        _heldGreen = value;
                    }
                    else
                    {
                        _cmapR[_dacAddress] = _heldRed;
                        _cmapG[_dacAddress] = _heldGreen;
                        _cmapB[_dacAddress] = value;
                    }
                    StepPalette();
                    return;
                case (uint)SunCgThreeRegister.DacControl:
                    _dacControl[_dacAddress] = value;
                    return;
            }
        }

        private void StepPalette()
        {
            _dacComponent++;
            if (_dacComponent == 3)
            {
                _dacComponent = 0;
                _dacAddress++;
            }
        }

        private void LoadGreyPalette()
        {
            for (int i = 0; i < 256; i++)
            {
                _cmapR[i] = (byte)i;
                _cmapG[i] = (byte)i;
                _cmapB[i] = (byte)i;
            }
        }

        /// <summary>
        /// The video memory: one byte a pixel from the top left corner.
        /// </summary>
        private sealed class CgThreeVram : IMemoryDevice
        {
            private readonly byte[] _bytes;
            private readonly string _name;
            private uint _startAddress;

            internal CgThreeVram(uint size, string name)
            {
                _bytes = new byte[size];
                _name = name;
            }

            public string Name { get => _name; set { /* fixed when built */ } }

            public string ChipType => "CGTHREE_VRAM";

            public bool IsEnabled { get; set; } = true;

            public uint StartAddress => _startAddress;

            public uint EndAddress => _startAddress + (uint)_bytes.Length - 1;

            public uint Size => (uint)_bytes.Length;

            public ushort MemoryType { get; set; }

            internal ReadOnlySpan<byte> Bytes => _bytes;

            public void SetBaseAddress(uint baseAddress) => _startAddress = baseAddress;

            public bool IsMappedAddress(uint address)
            {
                return address >= _startAddress && address - _startAddress < (uint)_bytes.Length;
            }

            public byte ReadByte(uint address)
            {
                uint offset = address - _startAddress;
                return offset < (uint)_bytes.Length ? _bytes[offset] : (byte)0xFF;
            }

            public void WriteByte(uint address, byte value)
            {
                uint offset = address - _startAddress;
                if (offset < (uint)_bytes.Length)
                {
                    _bytes[offset] = value;
                }
            }

            public void Reset() => Array.Clear(_bytes);
        }
    }
}
