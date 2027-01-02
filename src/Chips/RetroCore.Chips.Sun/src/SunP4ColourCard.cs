//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// What Sun's P4 colour cards with an overlay have in common: the P4 register, the overlay plane, the
    /// enable plane and the colour memory, at 1152x900. The card itself adds its RAMDAC.
    /// </summary>
    /// <remarks>
    /// The card answers in four places, which count from the P4 register (SunOS sundev/p4reg.h): the
    /// RAMDAC 0x100000 before it, the overlay 0x100000, the enable plane 0x300000 and the colour memory
    /// 0x500000 after it. The chip itself is the RAMDAC and the P4 register; the planes are memories of
    /// their own (<see cref="Overlay"/>, <see cref="Enable"/>, <see cref="Color"/>).
    /// </remarks>
    public abstract class SunP4ColourCard : ChipBase, IDisplayChip, IMemoryDevice
    {
        // ── Fields ──

        private readonly byte _type;
        private readonly SunP4Plane _overlay;
        private readonly SunP4Plane _enable;
        private readonly SunP4Plane _color;
        private readonly uint[] _picture = new uint[Width * Height];
        private DisplayCapabilities _capabilities;
        private DisplayStatistics _stats;
        private uint _registerBaseAddress;
        // The low byte of the P4 register as written, without INTCLR.
        private byte _control = VideoBit;
        // Set at every vertical retrace and cleared by a write with INTCLR, whether or not INTEN is on:
        // "P4_REG_INTCLR clear the current interrupt so that we won't get interrupt immediately after we
        // enable it" (p4reg.h). The line to the CPU is this and INTEN.
        private bool _retraceSeen;
        private bool _line;
        private bool _hasNewFrame;
        private long _frameCount;

        // ── Constants ──

        /// <summary>
        /// P4 resolution code for 1152x900 (p4reg.h).
        /// </summary>
        public const byte P4_ID_1152X900 = 0x01;

        private protected const int Width = 1152;
        private protected const int Height = 900;

        // p4reg.h.
        private const byte VideoBit = 0x20;
        private const byte InterruptEnableBit = 0x02;
        private const byte InterruptBit = 0x04;

        private const int BitPlaneSize = 128 * 1024;
        private const uint DacEnd = 0x2000;
        private const uint P4Start = 0x10_0000;
        private const uint WindowSize = 0x10_2000;

        // ── Constructors ──

        private protected SunP4ColourCard(string name, string kind, int type, int colourBytes, int depth, string displayName, string videoMode)
        {
            Name = name;
            _type = (byte)type;
            _overlay = new SunP4Plane(BitPlaneSize, $"{name}_OVERLAY", kind + "_OVERLAY");
            _enable = new SunP4Plane(BitPlaneSize, $"{name}_ENABLE", kind + "_ENABLE");
            _color = new SunP4Plane(colourBytes, $"{name}_COLOR", kind + "_COLOR");
            _capabilities = new DisplayCapabilities
            {
                Width = Width,
                Height = Height,
                ScaleFactor = 1,
                RefreshRate = 66.0,
                ColorDepth = depth,
                DisplayName = displayName,
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = videoMode,
                RenderingMode = DisplayRenderingMode.Frame,
            };
        }

        // ── Properties ──

        /// <summary>
        /// The overlay plane, one bit per pixel.
        /// </summary>
        public IMemoryDevice Overlay => _overlay;

        /// <summary>
        /// The enable plane, one bit per pixel.
        /// </summary>
        public IMemoryDevice Enable => _enable;

        /// <summary>
        /// The colour memory.
        /// </summary>
        public IMemoryDevice Color => _color;

        /// <summary>
        /// The low byte of the P4 register, for diagnostics.
        /// </summary>
        public byte P4ControlByte => _control;

        /// <inheritdoc/>
        public uint StartAddress => _registerBaseAddress;

        /// <inheritdoc/>
        public uint EndAddress => _registerBaseAddress + WindowSize - 1;

        /// <inheritdoc/>
        public uint Size => WindowSize;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public DisplayCapabilities Capabilities => _capabilities;

        /// <summary>
        /// Whether a frame has gone by since the last look. Reading clears it.
        /// </summary>
        public bool HasNewFrame
        {
            get
            {
                bool seen = _hasNewFrame;
                _hasNewFrame = false;
                return seen;
            }
        }

        private protected SunP4Plane ColourMemory => _color;

        // ── Events ──

        /// <summary>
        /// Raised when the interrupt line changes.
        /// </summary>
        public event BoolOutput? OnIRQ;

        /// <summary>
        /// Raised once per frame.
        /// </summary>
        public event SyncSignalHandler? OnVsync;

        // ── Delegates ──

        /// <summary>
        /// A line of the card.
        /// </summary>
        /// <param name="state">
        /// True when it is active.
        /// </param>
        public delegate void BoolOutput(bool state);

        /// <summary>
        /// A sync signal.
        /// </summary>
        /// <param name="isActive">
        /// True when it is active.
        /// </param>
        public delegate void SyncSignalHandler(bool isActive);

        // ── Public methods ──

        /// <summary>
        /// Sets the address of the RAMDAC; the P4 register is 0x100000 further on.
        /// </summary>
        /// <param name="regBase">
        /// 0xFF200000 on a Sun-3.
        /// </param>
        public void SetRegisterBaseAddress(uint regBase)
        {
            _registerBaseAddress = regBase;
            OnAddressesChanged();
        }

        /// <summary>
        /// Sets the address of the overlay plane.
        /// </summary>
        /// <param name="baseAddress">
        /// The RAMDAC's address plus 0x200000.
        /// </param>
        public void SetOverlayBaseAddress(uint baseAddress) => _overlay.SetBaseAddress(baseAddress);

        /// <summary>
        /// Sets the address of the enable plane.
        /// </summary>
        /// <param name="baseAddress">
        /// The RAMDAC's address plus 0x400000.
        /// </param>
        public void SetEnableBaseAddress(uint baseAddress) => _enable.SetBaseAddress(baseAddress);

        /// <summary>
        /// Sets the address of the colour memory.
        /// </summary>
        /// <param name="baseAddress">
        /// The RAMDAC's address plus 0x600000.
        /// </param>
        public void SetColorBaseAddress(uint baseAddress) => _color.SetBaseAddress(baseAddress);

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _registerBaseAddress < WindowSize;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read(address, sideEffects: true);

        /// <inheritdoc/>
        /// <remarks>
        /// The same byte as a read, but the RAMDAC does not step.
        /// </remarks>
        public override byte PeekByte(uint address) => Read(address, sideEffects: false);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _registerBaseAddress;
            if (offset < DacEnd)
            {
                WriteDac(offset & 0x0F, value);
            }
            else if (offset == P4Start + 3)
            {
                _control = (byte)(value & ~InterruptBit);
                if ((value & InterruptBit) != 0) _retraceSeen = false;
                SetLine();
            }
        }

        /// <inheritdoc/>
        public DisplayStatistics GetDisplayStatistics()
        {
            _stats.FrameCount = _frameCount;
            _stats.CurrentFPS = _capabilities.RefreshRate;
            _stats.VideoMode = _capabilities.VideoMode;
            return _stats;
        }

        /// <summary>
        /// The picture without a copy.
        /// </summary>
        /// <returns>
        /// The pixels as 0xAARRGGBB.
        /// </returns>
        public ReadOnlySpan<uint> GetDisplayBufferSpan() => GetDisplayBuffer();

        /// <inheritdoc/>
        public void SetActive(bool active) => _capabilities.IsActive = active;

        /// <inheritdoc/>
        /// <remarks>
        /// Black while the P4 register's video bit is off; the enable register of the machine does not
        /// act on these cards.
        /// </remarks>
        public uint[]? GetDisplayBuffer()
        {
            if ((_control & VideoBit) == 0)
            {
                Array.Fill(_picture, 0xFF000000u);
            }
            else
            {
                Draw(_picture);
            }
            return _picture;
        }

        /// <summary>
        /// One frame: the vertical retrace.
        /// </summary>
        public override void Tick()
        {
            if (!IsEnabled) return;
            _frameCount++;
            _hasNewFrame = true;
            OnVsync?.Invoke(true);
            _retraceSeen = true;
            SetLine();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _overlay.Reset();
            _enable.Reset();
            _color.Reset();
            _control = VideoBit;
            _retraceSeen = false;
            SetLine();
            ResetDac();
            _hasNewFrame = false;
            _frameCount = 0;
        }

        // ── Protected methods ──

        /// <summary>
        /// Reads the RAMDAC.
        /// </summary>
        /// <param name="port">
        /// The byte in its 16 bytes of registers.
        /// </param>
        /// <param name="sideEffects">
        /// False for a debugger: nothing steps.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        private protected abstract byte ReadDac(uint port, bool sideEffects);

        /// <summary>
        /// Writes the RAMDAC.
        /// </summary>
        /// <param name="port">
        /// The byte in its 16 bytes of registers.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        private protected abstract void WriteDac(uint port, byte value);

        /// <summary>
        /// What a reset does to the RAMDAC.
        /// </summary>
        private protected abstract void ResetDac();

        /// <summary>
        /// Draws the planes through the RAMDAC.
        /// </summary>
        /// <param name="picture">
        /// The pixels to fill, 0xAARRGGBB.
        /// </param>
        private protected abstract void Draw(uint[] picture);

        /// <summary>
        /// The two overlay inputs of the RAMDAC for a pixel: OL0 is its enable bit, OL1 its overlay bit.
        /// </summary>
        /// <param name="pixel">
        /// The pixel, counted from the top left corner.
        /// </param>
        /// <returns>
        /// 0 to 3.
        /// </returns>
        private protected int OverlaySelect(int pixel)
        {
            int shift = 7 - (pixel & 7);
            int enabled = _enable.ReadDirect((uint)pixel >> 3) >> shift & 1;
            int overlay = _overlay.ReadDirect((uint)pixel >> 3) >> shift & 1;
            return overlay << 1 | enabled;
        }

        // ── Private methods ──

        private byte Read(uint address, bool sideEffects)
        {
            uint offset = address - _registerBaseAddress;
            if (offset < DacEnd) return ReadDac(offset & 0x0F, sideEffects);
            if (offset == P4Start) return _type;
            // INT reads the retrace seen, not the INTCLR written.
            if (offset == P4Start + 3) return _retraceSeen ? (byte)(_control | InterruptBit) : _control;
            return 0;
        }

        private void SetLine()
        {
            bool line = _retraceSeen && (_control & InterruptEnableBit) != 0;
            if (line == _line) return;
            _line = line;
            OnIRQ?.Invoke(line);
        }
    }
}
