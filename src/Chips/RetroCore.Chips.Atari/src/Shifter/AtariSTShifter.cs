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
    /// Reads one byte from system RAM at the given address — supplied by the
    /// host machine so the Shifter can fetch video data without holding a bus
    /// reference.
    /// </summary>
    /// <param name="address">24-bit physical address.</param>
    /// <returns>Byte at that address.</returns>
    public delegate byte AtariSTShifterRamRead(uint address);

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
    /// - $FF8201 (W) — video base high byte (bits 16..23 of 24-bit base)
    /// - $FF8203 (W) — video base mid byte (bits 8..15)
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
    /// callback which the chip invokes during framebuffer rendering.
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
    public class AtariSTShifter : DisplayChipBase, IDisplayChip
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
        /// <param name="ramRead">Callback the chip uses to fetch video bytes from main RAM during framebuffer rendering. Optional — when omitted, defaults to an open-bus (<c>0xFF</c>) stub and the host calls <see cref="SetRamRead"/> after the bus is built.</param>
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
        /// <see cref="AtariSTShifterRamRead"/>. Returns <c>0xFF</c> (open bus) for
        /// every address — the screen renders as whatever 0xFF decodes to rather
        /// than throwing when no accessor is wired yet.
        /// </summary>
        /// <param name="address">Ignored.</param>
        /// <returns>Always <c>0xFF</c>.</returns>
        private static byte OpenBusRead(uint address) => 0xFF;

        /// <inheritdoc/>
        public override byte Read(uint address)
        {
            // Video base bytes — readback returns whatever the host last wrote
            // (real ST returns the live counter at $FF8205-$FF820B; we approximate
            // with the configured base address).
            switch (address)
            {
                case 0xFF8201: return (byte)((_videoBaseAddress >> 16) & 0xFF);
                case 0xFF8203: return (byte)((_videoBaseAddress >> 8) & 0xFF);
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

        /// <inheritdoc/>
        public override void Write(uint address, byte value)
        {
            switch (address)
            {
                case 0xFF8201:
                    _videoBaseAddress = (_videoBaseAddress & 0x00FFFFu) | ((uint)value << 16);
                    return;
                case 0xFF8203:
                    _videoBaseAddress = (_videoBaseAddress & 0xFF00FFu) | ((uint)value << 8);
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
        }

        /// <summary>
        /// Per-field frame heartbeat, driven by the machine's device scheduler at
        /// the nominal field rate (50 Hz PAL by default). One <see cref="Tick"/>
        /// is one emulated vertical blank. It does NOT touch a single pixel —
        /// pixel decode is lazy in <see cref="GetDisplayBuffer"/>, which the host
        /// pulls on its own redraw cadence (Path C / Layer 7 rule). All this does
        /// is signal "a field elapsed": latch the new-frame flag, pulse VSync, and
        /// bump the elapsed-field counter for <c>display.status</c>.
        /// </summary>
        public override void Tick()
        {
            // Latch a new frame for any host loop that polls HasNewFrame.
            HasFrame(true);

            // Pulse the vertical-sync signal (rising then falling edge) so
            // subscribers (machine VBL wiring, host VSync hooks) see one event
            // per field. The Atari ST VBL interrupt itself is generated cycle-
            // accurately by the machine's Run loop (raster timing); this is the
            // chip-level frame heartbeat only.
            VSync(true);
            VSync(false);

            // Bump the elapsed-field counter (FrameCount / FPS for display.status).
            // This advances at the 50 Hz field rate, NOT the host pull rate, and
            // touches no framebuffer memory — it is pure bookkeeping.
            RecordFrameRendered();
        }

        /// <inheritdoc/>
        public override uint[]? GetDisplayBuffer()
        {
            int width;
            int height;
            int xf;
            int yf;
            string modeLabel;

            switch (_resolution)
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
            _capabilities.ColorDepth = _resolution == 2 ? 1 : (_resolution == 1 ? 4 : 16);
            _displayStats.VideoMode = modeLabel;

            int pixelCount = width * height;
            if (Framebuffer == null || Framebuffer.Length != pixelCount)
                Framebuffer = new uint[pixelCount];

            RenderFrame(_videoBaseAddress, _resolution, _palette, Framebuffer, width, height);

            // NOTE: do NOT call RecordFrameRendered() here. GetDisplayBuffer is
            // pulled by the HOST every display refresh (~60 fps, vsync), which is
            // NOT a new emulated frame. The FPS counter is advanced once per
            // emulated 50 Hz field in Tick() — so the measured FPS reflects the
            // guest's real-time field rate (≈50 when keeping up), not the host's
            // window-refresh rate. Counting both double-reported ~110 fps.
            HasFrame(true);
            return Framebuffer;
        }

        // ── Renderer (ported from legacy AtariSTVideo) ─────────────────────

        /// <summary>
        /// Render a complete frame from Atari ST video RAM into the output
        /// buffer. Pure function — owns no state, takes everything by parameter
        /// so it's also reusable from tests.
        /// </summary>
        /// <param name="videoBase">Start address of video RAM (from the chip's video base register).</param>
        /// <param name="resolution">Shifter resolution mode (0 = low, 1 = med, 2 = high).</param>
        /// <param name="palette">16 ST palette entries (12-bit GRB).</param>
        /// <param name="output">Output ARGB pixel buffer.</param>
        /// <param name="outputWidth">Width of output buffer.</param>
        /// <param name="outputHeight">Height of output buffer.</param>
        public void RenderFrame(uint videoBase, byte resolution, ushort[] palette, uint[] output, int outputWidth, int outputHeight)
        {
            if (output == null || palette == null) return;

            // Pre-convert palette to ARGB.
            uint[] argbPalette = new uint[16];
            for (int i = 0; i < 16; i++)
                argbPalette[i] = PaletteToArgb(palette[i]);

            switch (resolution)
            {
                case 0:
                    RenderLowRes(videoBase, argbPalette, output, outputWidth, outputHeight);
                    break;
                case 1:
                    RenderMedRes(videoBase, argbPalette, output, outputWidth, outputHeight);
                    break;
                case 2:
                    RenderHighRes(videoBase, output, outputWidth, outputHeight);
                    break;
                default:
                    // Shifter only uses 0–2; stray $FF8260 value — treat as low res so UI is not left stale.
                    RenderLowRes(videoBase, argbPalette, output, outputWidth, outputHeight);
                    break;
            }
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

        /// <summary>
        /// Low resolution: 320x200, 4 bitplanes, 16 colors.
        /// Each 16-pixel group = 4 words (8 bytes). Planes interleaved: plane0, plane1, plane2, plane3.
        /// </summary>
        private void RenderLowRes(uint videoBase, uint[] palette, uint[] output, int outW, int outH)
        {
            uint ramOffset = videoBase;
            int maxH = outH < 200 ? outH : 200;

            for (int y = 0; y < maxH; y++)
            {
                int linePixIdx = y * outW;

                for (int xGroup = 0; xGroup < 20; xGroup++) // 320/16 = 20 groups
                {
                    // Read 4 bitplane words (big endian)
                    ushort plane0 = (ushort)((_ramRead(ramOffset) << 8) | _ramRead(ramOffset + 1));
                    ushort plane1 = (ushort)((_ramRead(ramOffset + 2) << 8) | _ramRead(ramOffset + 3));
                    ushort plane2 = (ushort)((_ramRead(ramOffset + 4) << 8) | _ramRead(ramOffset + 5));
                    ushort plane3 = (ushort)((_ramRead(ramOffset + 6) << 8) | _ramRead(ramOffset + 7));
                    ramOffset += 8;

                    int px = linePixIdx + xGroup * 16;

                    for (int bit = 15; bit >= 0; bit--)
                    {
                        int colorIdx = ((plane0 >> bit) & 1)
                                     | (((plane1 >> bit) & 1) << 1)
                                     | (((plane2 >> bit) & 1) << 2)
                                     | (((plane3 >> bit) & 1) << 3);

                        if (px < output.Length)
                            output[px] = palette[colorIdx];
                        px++;
                    }
                }
            }
        }

        /// <summary>
        /// Medium resolution: 640x200, 2 bitplanes, 4 colors.
        /// Each 16-pixel group = 2 words (4 bytes). Planes interleaved: plane0, plane1.
        /// </summary>
        private void RenderMedRes(uint videoBase, uint[] palette, uint[] output, int outW, int outH)
        {
            uint ramOffset = videoBase;
            int maxH = outH < 200 ? outH : 200;

            for (int y = 0; y < maxH; y++)
            {
                int linePixIdx = y * outW;

                for (int xGroup = 0; xGroup < 40; xGroup++) // 640/16 = 40 groups
                {
                    ushort plane0 = (ushort)((_ramRead(ramOffset) << 8) | _ramRead(ramOffset + 1));
                    ushort plane1 = (ushort)((_ramRead(ramOffset + 2) << 8) | _ramRead(ramOffset + 3));
                    ramOffset += 4;

                    int px = linePixIdx + xGroup * 16;

                    for (int bit = 15; bit >= 0; bit--)
                    {
                        int colorIdx = ((plane0 >> bit) & 1)
                                     | (((plane1 >> bit) & 1) << 1);

                        if (px < output.Length)
                            output[px] = palette[colorIdx];
                        px++;
                    }
                }
            }
        }

        /// <summary>
        /// High resolution: 640x400, 1 bitplane, monochrome.
        /// Bit=1 means foreground (black), bit=0 means background (white).
        /// </summary>
        private void RenderHighRes(uint videoBase, uint[] output, int outW, int outH)
        {
            const uint Black = 0xFF000000;
            const uint White = 0xFFFFFFFF;

            uint ramOffset = videoBase;
            int maxH = outH < 400 ? outH : 400;

            for (int y = 0; y < maxH; y++)
            {
                int linePixIdx = y * outW;

                for (int xGroup = 0; xGroup < 40; xGroup++) // 640/16 = 40 groups
                {
                    ushort word = (ushort)((_ramRead(ramOffset) << 8) | _ramRead(ramOffset + 1));
                    ramOffset += 2;

                    int px = linePixIdx + xGroup * 16;

                    for (int bit = 15; bit >= 0; bit--)
                    {
                        if (px < output.Length)
                            output[px] = ((word >> bit) & 1) != 0 ? Black : White;
                        px++;
                    }
                }
            }
        }
    }
}
