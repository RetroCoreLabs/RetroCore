//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Atari.Shifter
{
    /// <summary>
    /// Reads one word (big-endian) from system RAM at the given even address — supplied by the
    /// host machine so the Shifter can fetch video data without holding a bus
    /// reference.
    /// </summary>
    /// <param name="address">24-bit physical address.</param>
    /// <returns>Word at that address.</returns>
    public delegate ushort AtariSTShifterRamRead(uint address);

    /// <summary>
    /// Notified when the Shifter's effective video layout changes (resolution
    /// switch). Hosts that scale the SDL window per machine size use this to
    /// resize.
    /// </summary>
    /// <param name="width">New native pixel width (320 or 640).</param>
    /// <param name="height">New native pixel height (200 or 400).</param>
    /// <param name="xFactor">Recommended horizontal pixel scale.</param>
    /// <param name="yFactor">Recommended vertical pixel scale.</param>
    public delegate void AtariSTShifterLayoutChanged(int width, int height, int xFactor, int yFactor);

    /// <summary>
    /// Atari ST GLUE / MMU / Shifter video chip — the trio collectively known
    /// as "the Shifter" by Atari programmers.
    /// </summary>
    /// <remarks>
    /// Memory-mapped at $FF8200-$FF826F covering all video registers:
    /// - $FF8201 (R/W) — video base high byte (bits 16..23 of 24-bit base)
    /// - $FF8203 (R/W) — video base mid byte (bits 8..15)
    /// - $FF8205, $FF8207, $FF8209 (R) — video address counter: the word being fetched now
    /// - $FF820A (R/W) — sync mode (bit 1: 50 Hz, else 60 Hz; bit 0: external sync, kept but without effect)
    /// - $FF8240-$FF825F — 16-entry palette (each entry = 2 bytes, 12-bit GRB)
    /// - $FF8260 (W) — Shifter resolution (0 = low / 1 = med / 2 = high)
    ///
    /// Three resolution modes:
    /// - Mode 0 — 320x200, 16 colors, 4 bitplanes
    /// - Mode 1 — 640x200, 4 colors, 2 bitplanes
    /// - Mode 2 — 640x400, 2 colors (mono), 1 bitplane
    ///
    /// Video data lives in main RAM starting at the configured 24-bit base
    /// address. The Shifter never holds an ISystemBus reference itself —
    /// instead the host machine supplies a <see cref="AtariSTShifterRamRead"/>
    /// callback which the chip invokes for each word at the moment it is fetched.
    ///
    /// Layout changes (resolution switches) raise the
    /// <see cref="AtariSTShifterLayoutChanged"/> callback so the host's window
    /// scaling can react.
    /// </remarks>
    [Chip(32_000_000,
        Name = "Atari ST Shifter",
        Description = "Atari ST GLUE/MMU/Shifter trio — 320×200×16, 640×200×4, 640×400×1 video at 50/60 Hz.",
        Manufacturer = "Atari Corp",
        PartNumber = "C025914",
        Year = 1985)]
    [ChipRegisterMap(typeof(AtariSTShifterRegister), ByteOrder = RegisterByteOrder.BigEndian)]
    public partial class AtariSTShifter : DisplayChipBase, IDisplayChip, IMemoryDevice
    {
        // 3-bit ST palette value (0..7) expanded to 8-bit, matching the legacy
        // AtariSTVideo PaletteExpand table — preserves exact ARGB output.
        private static readonly byte[] PaletteExpand = { 0x00, 0x24, 0x49, 0x6D, 0x92, 0xB6, 0xDB, 0xFF };

        // Video-fetch callback. Never null — defaults to an open-bus stub until
        // the host machine supplies the real one via SetRamRead (post-Build, when
        // the SystemBus reference finally exists). This keeps the chip
        // bus-agnostic while letting it be attached fluently in the
        // MachineBuilder chain BEFORE the bus is built.
        private AtariSTShifterRamRead _ramRead;
        private readonly AtariSTShifterLayoutChanged? _onLayout;

        // Owned video register state (in legacy this lived in AtariSTMemory).
        private byte _resolution;             // $FF8260 — 0 / 1 / 2
        private uint _videoBaseAddress;       // assembled from $FF8201 + $FF8203
        private readonly ushort[] _palette = new ushort[16];

        // Last-seen layout, so we only fire the layout-changed callback on real transitions.
        private int _lastWidth;
        private int _lastHeight;
        private int _lastXFactor;
        private int _lastYFactor;

        /// <summary>
        /// Construct the Shifter at the standard Atari ST register window.
        /// </summary>
        /// <param name="ramRead">Callback the chip uses to fetch video bytes from main RAM during framebuffer rendering. Optional — when omitted, defaults to an open-bus (<c>0xFFFF</c>) stub and the host calls <see cref="SetRamRead"/> after the bus is built.</param>
        /// <param name="onLayout">Optional callback fired when the resolution switch changes the native framebuffer size.</param>
        /// <param name="startAddress">Base of the register window (default <c>0xFF8200</c>).</param>
        /// <param name="length">Window length (default <c>0x70</c>, covering $FF8200-$FF826F).</param>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public AtariSTShifter(AtariSTShifterRamRead? ramRead = null,
                              AtariSTShifterLayoutChanged? onLayout = null,
                              uint startAddress = 0xFF8200,
                              uint length = 0x70,
                              string name = "AtariST-Shifter")
            : base(startAddress, length, name)
        {
            _ramRead = ramRead ?? OpenBusRead;
            _onLayout = onLayout;

            _capabilities = new DisplayCapabilities
            {
                Width = 320,
                Height = 200,
                ScaleFactor = 2,
                RefreshRate = 50.0,
                ColorDepth = 16,
                DisplayName = "Shifter",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = "320x200 Low",
                RenderingMode = DisplayRenderingMode.Frame,
                SupportedVideoModes = new[]
                {
                    "320×200 Low (16 colour)",
                    "640×200 Med (4 colour)",
                    "640×400 High (mono)",
                },
                // Atari ST master crystal: 32.0424 MHz feeds the Shifter; the
                // 68000 runs at /4 (8.01 MHz). High-res mode uses the full
                // 16 MHz pixel clock (32 MHz / 2).
                CrystalHz = 32_000_000,
            };

            _displayStats = new DisplayStatistics
            {
                VideoMode = _capabilities.VideoMode
            };
            ResetRaster();
        }

        /// <summary>Currently-selected Shifter resolution (0 = low, 1 = medium, 2 = high).</summary>
        public byte Resolution => _resolution;

        /// <summary>Current 24-bit video base address (assembled from the high + mid byte writes).</summary>
        public uint VideoBaseAddress => _videoBaseAddress;

        /// <summary>Direct access to the 16-entry palette (12-bit ST GRB format).</summary>
        public ushort[] Palette => _palette;

        /// <summary>
        /// Supply (or replace) the RAM-fetch callback the chip uses to read video
        /// bytes during rendering. The host machine calls this once after the
        /// <c>SystemBus</c> is built, so the Shifter can be attached fluently in
        /// the MachineBuilder chain while staying bus-agnostic.
        /// </summary>
        /// <param name="ramRead">The video-fetch callback. Must not be null.</param>
        /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="ramRead"/> is null.</exception>
        public void SetRamRead(AtariSTShifterRamRead ramRead)
        {
            _ramRead = ramRead ?? throw new System.ArgumentNullException(nameof(ramRead));
        }

        /// <summary>
        /// Default video-fetch stub used until the host supplies a real
        /// <see cref="AtariSTShifterRamRead"/>. Returns <c>0xFFFF</c> (open bus) for
        /// every address — the screen renders as whatever that decodes to rather
        /// than throwing when no accessor is wired yet.
        /// </summary>
        /// <param name="address">Ignored.</param>
        /// <returns>Always <c>0xFFFF</c>.</returns>
        private static ushort OpenBusRead(uint address) => 0xFFFF;

        /// <inheritdoc/>
        public override byte Read(uint address)
        {
            switch (address)
            {
                case 0xFF8201: return (byte)(_videoBaseAddress >> 16);
                case 0xFF8203: return (byte)(_videoBaseAddress >> 8);
                case 0xFF8205: return (byte)(CurrentAddress() >> 16);
                case 0xFF8207: return (byte)(CurrentAddress() >> 8);
                case 0xFF8209: return (byte)CurrentAddress();
                case 0xFF820A: return _syncMode;
                case 0xFF8260: return (byte)(_resolution & 0x03);
            }

            // Palette ($FF8240-$FF825F) — 16 entries × 2 bytes
            if (address >= 0xFF8240 && address <= 0xFF825F)
            {
                int index = (int)((address - 0xFF8240) >> 1);
                bool highByte = (address & 1) == 0;
                ushort entry = _palette[index];
                return highByte ? (byte)((entry >> 8) & 0x07) : (byte)(entry & 0xFF);
            }

            return 0xFF;
        }

        /// <summary>
        /// Reads a register for the chip tools.
        /// </summary>
        /// <remarks>
        /// As a read by the program, but a look at the address counter does not run the beam up to this clock first: it
        /// shows the counter as the chip was last clocked.
        /// </remarks>
        /// <param name="address">
        /// The address in the register window.
        /// </param>
        /// <returns>
        /// The value of the register.
        /// </returns>
        public override byte PeekByte(uint address)
        {
            switch (address)
            {
                case 0xFF8205: return (byte)(_addressCounter >> 16);
                case 0xFF8207: return (byte)(_addressCounter >> 8);
                case 0xFF8209: return (byte)_addressCounter;
                default: return Read(address);
            }
        }

        // The counter as it stands at this clock of the machine.
        private uint CurrentAddress()
        {
            _wake?.Invoke();
            return _addressCounter;
        }

        /// <inheritdoc/>
        public override void Write(uint address, byte value)
        {
            // What the line shows up to now it shows with the old values.
            _wake?.Invoke();
            DrawTo(_lineClock);
            switch (address)
            {
                case 0xFF8201:
                    _videoBaseAddress = (_videoBaseAddress & 0x00FFFFu) | ((uint)value << 16);
                    return;
                case 0xFF8203:
                    _videoBaseAddress = (_videoBaseAddress & 0xFF00FFu) | ((uint)value << 8);
                    return;
                case 0xFF820A:
                    _syncMode = (byte)(value & 0x03);
                    return;
                case 0xFF8260:
                    _resolution = (byte)(value & 0x03);
                    return;
            }

            if (address >= 0xFF8240 && address <= 0xFF825F)
            {
                int index = (int)((address - 0xFF8240) >> 1);
                bool highByte = (address & 1) == 0;
                ushort entry = _palette[index];
                if (highByte)
                {
                    // Only low 3 bits of high nibble are meaningful (R channel).
                    _palette[index] = (ushort)((entry & 0x00FF) | ((value & 0x07) << 8));
                }
                else
                {
                    _palette[index] = (ushort)((entry & 0xFF00) | value);
                }
                _colours[index] = PaletteToArgb(_palette[index]);
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            ResetVideoChip();
            _resolution = 0;
            _videoBaseAddress = 0;
            for (int i = 0; i < _palette.Length; i++) _palette[i] = 0;
            _lastWidth = _lastHeight = _lastXFactor = _lastYFactor = 0;
            ResetRaster();
        }

        // The size and the mode name of the picture that has just been finished.
        private void PublishLayout(byte resolution)
        {
            int width;
            int height;
            int xf;
            int yf;
            string modeLabel;

            switch (resolution)
            {
                case 0:
                    width = 320; height = 200; xf = 2; yf = 2;
                    modeLabel = "320x200 Low";
                    break;
                case 1:
                    width = 640; height = 200; xf = 1; yf = 2;
                    modeLabel = "640x200 Med";
                    break;
                case 2:
                    width = 640; height = 400; xf = 1; yf = 1;
                    modeLabel = "640x400 High";
                    break;
                default:
                    width = 320; height = 200; xf = 2; yf = 2;
                    modeLabel = "320x200 Low (fallback)";
                    break;
            }

            // Fire the layout callback only when the effective layout actually changes.
            if (width != _lastWidth || height != _lastHeight || xf != _lastXFactor || yf != _lastYFactor)
            {
                _lastWidth = width;
                _lastHeight = height;
                _lastXFactor = xf;
                _lastYFactor = yf;
                _onLayout?.Invoke(width, height, xf, yf);
            }

            _capabilities.Width = width;
            _capabilities.Height = height;
            // Publish the DYNAMIC pixel-aspect factors for THIS mode so the host
            // scales correctly when the ST switches resolution at runtime (low res
            // 320x200 needs 2x2 to fill the 640x400 logical display; high res
            // 640x400 is 1x1). Without this the host used the fixed [Machine]
            // XFactor=2 for every mode → high-res content was doubled horizontally
            // (vertical stripes + 2x-wide text).
            _capabilities.XFactor = xf;
            _capabilities.YFactor = yf;
            _capabilities.VideoMode = modeLabel;
            _capabilities.ColorDepth = resolution == 2 ? 1 : (resolution == 1 ? 4 : 16);
            _displayStats.VideoMode = modeLabel;
        }

        /// <summary>
        /// Convert a 12-bit Atari ST palette entry (0x0RGB, 3 bits per channel) to ARGB uint.
        /// Format: ---- RRRR ---- GGGG ---- BBBB (only low 3 bits of each nibble used).
        /// </summary>
        public static uint PaletteToArgb(ushort stColor)
        {
            int r = (stColor >> 8) & 0x07;
            int g = (stColor >> 4) & 0x07;
            int b = stColor & 0x07;
            return 0xFF000000u | ((uint)PaletteExpand[r] << 16) | ((uint)PaletteExpand[g] << 8) | PaletteExpand[b];
        }
    }
}
