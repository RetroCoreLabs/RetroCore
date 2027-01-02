//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Apple.Video
{
    /// <summary>
    /// Reads one byte from system RAM at the given address — supplied by the
    /// host machine so the Macintosh video chip can fetch framebuffer bytes
    /// without holding a bus reference.
    ///
    /// On the classic Mac the framebuffer lives in main DRAM. The VIA's
    /// PA6 line (alt screen buffer) selects between the main and alternate
    /// buffer. The host is responsible for translating
    /// <paramref name="address"/> through whatever banking / page mapping the
    /// machine uses.
    /// </summary>
    /// <param name="address">Byte address of the framebuffer byte to fetch.</param>
    /// <returns>Byte value at that address (8 horizontally-packed mono pixels, MSB = leftmost).</returns>
    public delegate byte MacVideoRamRead(uint address);

    /// <summary>
    /// Classic Macintosh built-in 1-bit video as an <see cref="IDisplayChip"/>
    /// for Chip Inspector and UI metadata.
    /// </summary>
    /// <remarks>
    /// Used by the Macintosh 128K, 512K, Plus and SE — all share the same
    /// 512x342 monochrome layout driven directly out of main DRAM.
    ///
    /// Screen layout:
    /// - 512 pixels wide × 342 pixels tall, 1 bit per pixel
    /// - 1 byte = 8 horizontally-packed pixels, MSB is leftmost
    /// - Row stride = 512 / 8 = 64 bytes
    /// - Total framebuffer = 64 × 342 = 21888 bytes
    ///
    /// Pixel polarity (legacy convention preserved here):
    /// - bit = 1 → background colour (0xFF000000 — black)
    /// - bit = 0 → foreground colour (0xFFFFFFFF — white)
    /// This matches the original Mac convention: a freshly-cleared screen
    /// (all zero bytes) renders as the iconic white desktop, and pen-on
    /// pixels (bit = 1) render as black.
    ///
    /// Framebuffer base addresses (Mac 128K — exact values depend on
    /// installed RAM; the host configures via <see cref="SetVideoBaseAddress"/>
    /// when the VIA toggles the alt-screen line):
    /// - Main buffer:      $1A700  (Mac 128K — top of 128 KiB RAM minus 0x5900)
    /// - Alternate buffer: $12700  (Mac 128K — main minus 0x8000)
    ///
    /// The chip itself owns no MMIO register window on these models — the
    /// "register" is the VIA bit that flips the base address. So
    /// <see cref="Read(uint)"/> and <see cref="Write(uint, byte)"/> are
    /// trivial open-bus stubs (matching the legacy implementation).
    /// </remarks>
    [Chip(15_667_200,
        Name = "Macintosh VDC",
        Description = "Classic Macintosh 512×342 1-bit video — framebuffer fetched from main DRAM by discrete logic (no single Apple part).",
        Manufacturer = "Apple Computer",
        PartNumber = "(discrete logic)",
        Year = 1984)]
    public sealed class MacVDC : DisplayChipBase, IDisplayChip
    {
        /// <summary>Native screen width in pixels for the classic Mac (Mac 128K / 512K / Plus / SE).</summary>
        public const int ScreenWidth = 512;

        /// <summary>Native screen height in pixels for the classic Mac.</summary>
        public const int ScreenHeight = 342;

        /// <summary>Bits per pixel — 1-bit monochrome.</summary>
        public const int ScreenBitsPerPixel = 1;

        /// <summary>Default video base address — main framebuffer in a 128 KiB Mac 128K (Inside Macintosh).</summary>
        public const uint DefaultVideoBaseAddress = 0x1A700;

        /// <summary>Alternate framebuffer base in a 128 KiB Mac 128K — selected by VIA PA6 (Inside Macintosh).</summary>
        public const uint AlternateVideoBaseAddress = 0x12700;

        // Black = bit set (foreground pen). White = bit clear (background paper).
        private const uint BackgroundColor = 0xFF000000; // bit = 1
        private const uint ForegroundColor = 0xFFFFFFFF; // bit = 0

        private MacVideoRamRead? _ramRead;
        private uint _videoBaseAddress;

        /// <summary>
        /// Construct the Macintosh video chip with the standard 512x342 1-bit
        /// geometry. Mac BW video has no MMIO register window, so the chip is
        /// registered with a zero-length surface — host wires the framebuffer
        /// fetch via <see cref="AttachRamRead"/>.
        /// </summary>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public MacVDC(string name = "MacVDC")
            : base(0, 1, name)
        {
            _videoBaseAddress = DefaultVideoBaseAddress;

            _capabilities = new DisplayCapabilities
            {
                Width = ScreenWidth,
                Height = ScreenHeight,
                ScaleFactor = 2,
                RefreshRate = 60.15,
                ColorDepth = ScreenBitsPerPixel,
                DisplayName = "Macintosh Video",
                Type = DisplayType.Monochrome,
                IsActive = true,
                Priority = 100,
                VideoMode = $"{ScreenWidth}x{ScreenHeight} 1-bit",
                RenderingMode = DisplayRenderingMode.Frame,
                SupportedVideoModes = new[]
                {
                    "512×342 mono (Mac/Plus/SE)",
                    "640×480 mono (Mac II framebuffer fallback)",
                },
                // Classic Macintosh pixel clock — 15.6672 MHz dot clock feeds
                // the discrete video state machine that DMAs main DRAM.
                CrystalHz = 15_667_200,
            };

            _displayStats = new DisplayStatistics
            {
                VideoMode = _capabilities.VideoMode
            };
        }

        /// <summary>Currently-configured framebuffer base address (set by the VIA via <see cref="SetVideoBaseAddress"/>).</summary>
        public uint VideoBaseAddress => _videoBaseAddress;

        /// <summary>
        /// Wire the host's RAM-fetch callback. The chip invokes this once per
        /// framebuffer byte during <see cref="GetDisplayBuffer"/>; the host
        /// is free to translate the address through bank / page mapping.
        /// </summary>
        /// <param name="ramRead">Callback that returns the byte at a given main-RAM address.</param>
        public void AttachRamRead(MacVideoRamRead ramRead)
        {
            _ramRead = ramRead;
        }

        /// <summary>
        /// Set the base address of the visible framebuffer. The VIA's
        /// PA6 line toggles between the main and alternate buffer (Inside
        /// Macintosh: $1A700 / $12700 on a 128 KiB Mac 128K).
        /// </summary>
        /// <param name="baseAddr">Byte address of the framebuffer's first byte.</param>
        public void SetVideoBaseAddress(uint baseAddr)
        {
            _videoBaseAddress = baseAddr;
        }

        /// <inheritdoc/>
        public override byte Read(uint address) => 0xFF;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => Read(address);

        /// <inheritdoc/>
        public override void Write(uint address, byte value)
        {
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            ResetVideoChip();
            _videoBaseAddress = DefaultVideoBaseAddress;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// True: this chip has no frame timing of its own. It builds the framebuffer by walking
        /// main RAM inside <see cref="GetDisplayBuffer"/> and only then sets the new-frame latch,
        /// so a host that waits for the latch before reading would wait for ever.
        /// </remarks>
        public override bool RendersOnBufferRead => true;

        /// <inheritdoc/>
        public override uint[]? GetDisplayBuffer()
        {
            int pixelCount = ScreenWidth * ScreenHeight;
            if (Framebuffer == null || Framebuffer.Length != pixelCount)
                Framebuffer = new uint[pixelCount];

            // No callback wired yet — leave the buffer untouched (host probably
            // pulled a frame before machine wiring completed). Don't crash.
            if (_ramRead == null)
            {
                return Framebuffer;
            }

            uint[] fb = Framebuffer;
            uint addr = _videoBaseAddress;
            int pixmapIndex = 0;

            for (int y = 0; y < ScreenHeight; y++)
            {
                for (int x = 0; x < ScreenWidth; x += 8)
                {
                    byte pixels8 = _ramRead(addr++);

                    // MSB is the leftmost pixel of the byte.
                    for (int i = 7; i >= 0; i--)
                    {
                        bool isBitSet = (pixels8 & (1 << i)) != 0;
                        fb[pixmapIndex++] = isBitSet ? BackgroundColor : ForegroundColor;
                    }
                }
            }

            HasFrame(true);
            RecordFrameRendered();
            return fb;
        }
    }
}
