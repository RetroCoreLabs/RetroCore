//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/mame/commodore/clcd.cpp
//   license:BSD-3-Clause, copyright-holders:Curt Coder, smf, Mike Naberezny
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.CommodoreLCD
{
    /// <summary>
    /// The Commodore LCD custom display gate array — a 480 x 128 monochrome panel driven by the
    /// OKI column drivers. It scans system RAM (not a private VRAM) via DMA, with the scan base and
    /// mode set by four control registers the MMU decodes at <c>$FF80-$FF83</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>Modes.</b> The mode register (<c>$FF82</c>) bit 1 selects graphics vs. character:
    ///  - Graphics — each RAM byte is 8 horizontal pixels; 60 bytes (480 px) per row over a 64-byte
    ///    stride, 128 rows. Scan base = <c>scrollY * 128</c>.
    ///  - Character — 80 x 16 (or 60 x 16) text from the 4 KB character ROM. Cell width is 6 or 8 px
    ///    per the size register (<c>$FF83</c>) CHRW bit; mode bit 0 (ALT) selects the second 1 KB font
    ///    bank; a character's bit 7 inverts it (reverse video). Scan base =
    ///    <c>scrollY * 128 + (scrollX &amp; 0x7F)</c>, advancing one 128-byte line every 8 scanlines.</para>
    ///
    /// <para><b>Scheduling.</b> Registered with the device scheduler at the panel's 80 Hz field rate;
    /// <see cref="Tick"/> does one frame's vertical-trace work (raise VSYNC, latch a new frame). The
    /// pixels are rendered lazily in <see cref="GetDisplayBuffer"/> when the host pulls a frame, never
    /// inside <see cref="Tick"/>.</para>
    ///
    /// <para>Sources: the scans of Commodore's LCD specification, and MAME's <c>clcd.cpp</c> (see
    /// THIRD-PARTY-NOTICES.txt).</para>
    /// </remarks>
    [Chip(0,
        Name = "Commodore LCD display",
        Description = "Liquid crystal display of 480 by 128 dots, text or graphics, read from the computer's memory",
        Manufacturer = "Commodore",
        PartNumber = "LCD")]
    [ChipIndirectRegisterMap(typeof(CommodoreLcdDisplayRegister))]
    public sealed class CommodoreLcdDisplay : DisplayChipBase, IIndirectRegisterFile
    {
        // ── Constants ──────────────────────────────────────────────────────
        /// <summary>Visible panel width in pixels.</summary>
        public const int ScreenWidth = 480;

        /// <summary>Visible panel height in pixels.</summary>
        public const int ScreenHeight = 128;

        /// <summary>Panel field (refresh) rate in Hz.</summary>
        public const double RefreshHz = 80.0;

        // Mode-register bits ($FF82).
        private const int LcdModeAlt = 1;    // select second font bank
        private const int LcdModeGraph = 2;  // graphics (1) vs. character (0)

        // Size-register bit ($FF83): character cell width 8 px (set) vs. 6 px (clear).
        private const int LcdSizeChrw = 4;

        // LCD palette — the greenish reflective panel. ARGB 0xAARRGGBB.
        // Pixel value 0 = background (light), 1 = foreground (dark "on" pixel).
        private const uint PenOff = 0xFF7C958F; // rgb(124,149,143)
        private const uint PenOn = 0xFF364041;  // rgb(54,64,65)

        // Register indices as delivered by the MMU's OnLcdRegisterWrite event.
        private const int RegScrollX = 0;
        private const int RegScrollY = 1;
        private const int RegMode = 2;
        private const int RegSize = 3;

        // ── Fields ─────────────────────────────────────────────────────────
        private readonly byte[] _charRom;
        private readonly byte[] _ram;
        private readonly uint _ramMask;

        private byte _scrollX;
        private byte _scrollY;
        private byte _mode;
        private byte _size;

        // ── Constructors ───────────────────────────────────────────────────
        /// <summary>
        /// Construct the LCD gate array.
        /// </summary>
        /// <param name="charRom">The 4 KB character generator ROM (two 1 KB font banks used).</param>
        /// <param name="ram">The system RAM the panel scans via DMA (the MMU's fitted RAM array).</param>
        public CommodoreLcdDisplay(byte[] charRom, byte[] ram)
            : base(0, 1, "Commodore LCD")
        {
            _charRom = charRom ?? throw new ArgumentNullException(nameof(charRom));
            _ram = ram ?? throw new ArgumentNullException(nameof(ram));
            _ramMask = (uint)(_ram.Length - 1); // RAM length is a power of two (32K/64K/128K)

            _capabilities.Width = ScreenWidth;
            _capabilities.Height = ScreenHeight;
            _capabilities.XFactor = 2;
            _capabilities.YFactor = 2;
            _capabilities.ScaleFactor = 1;
            _capabilities.RefreshRate = RefreshHz;
            _capabilities.ColorDepth = 1;
            _capabilities.Type = Abstractions.Chips.DisplayType.Monochrome;
            _capabilities.DisplayName = "Commodore LCD";
            _capabilities.IsActive = true;
            _capabilities.VideoMode = "Character 80x16";

            Framebuffer = new uint[ScreenWidth * ScreenHeight];
        }

        // ── Properties ─────────────────────────────────────────────────────
        /// <summary>The LCD scrollX register (<c>$FF80</c>) — horizontal scan offset within the row.</summary>
        public byte ScrollX => _scrollX;

        /// <summary>The LCD scrollY register (<c>$FF81</c>) — the row (×128) the scan base starts at.</summary>
        public byte ScrollY => _scrollY;

        /// <summary>The LCD mode register (<c>$FF82</c>): bit 1 = graphics, bit 0 = alternate font bank.</summary>
        public byte ModeRegister => _mode;

        /// <summary>The LCD size register (<c>$FF83</c>): CHRW bit selects 8 px vs. 6 px character cells.</summary>
        public byte SizeRegister => _size;

        // ── Public methods ─────────────────────────────────────────────────
        /// <summary>
        /// Apply a write to one of the four LCD control registers. Wired to the MMU's
        /// <see cref="CommodoreLcdMmu.OnLcdRegisterWrite"/> event.
        /// </summary>
        /// <param name="register">0 = scrollX, 1 = scrollY, 2 = mode, 3 = size.</param>
        /// <param name="value">The byte written.</param>
        public void WriteRegister(int register, byte value)
        {
            switch (register)
            {
                case RegScrollX: _scrollX = value; break;
                case RegScrollY: _scrollY = value; break;
                case RegMode:
                    _mode = value;
                    _capabilities.VideoMode = (value & LcdModeGraph) != 0 ? "Graphics 480x128" : "Character 80x16";
                    break;
                case RegSize: _size = value; break;
            }
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0) return 0;
            switch ((CommodoreLcdDisplayRegister)registerIndex)
            {
                case CommodoreLcdDisplayRegister.ScrollX: return _scrollX;
                case CommodoreLcdDisplayRegister.ScrollY: return _scrollY;
                case CommodoreLcdDisplayRegister.Mode: return _mode;
                case CommodoreLcdDisplayRegister.Size: return _size;
                default: return 0;
            }
        }

        /// <summary>
        /// Gets the part of the RAM the panel shows now.
        /// </summary>
        /// <param name="start">The first byte.</param>
        /// <param name="length">
        /// How many bytes: 128 lines of 64 in graphics mode, else 16 lines of 128 moved by the
        /// horizontal scroll.
        /// </param>
        public void GetScreenMemory(out int start, out int length)
        {
            start = _scrollY * 128;
            length = (_mode & LcdModeGraph) != 0 ? ScreenHeight * 64 : (ScreenHeight / 8 * 128) + (_scrollX & 0x7F);
        }

        /// <inheritdoc/>
        public override void Tick()
        {
            // One field's worth of vertical-trace work: latch a frame and pulse VSYNC. No rendering
            // here — the pixels are produced lazily when the host pulls GetDisplayBuffer().
            HasFrame(true);
            VSync(true);
            RecordFrameRendered();
            VSync(false);
        }

        /// <inheritdoc/>
        public override uint[]? GetDisplayBuffer()
        {
            Render();
            return Framebuffer;
        }

        // The LCD scans system RAM via DMA; it has no CPU-visible memory window of its own (its
        // control registers are decoded by the MMU). These satisfy MemoryBase and are never reached
        // on the bus because the chip is registered as a display surface, not attached to memory.
        /// <inheritdoc/>
        public override byte Read(uint address) => 0xFF;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => Read(address);

        /// <inheritdoc/>
        public override void Write(uint address, byte value) { }

        /// <inheritdoc/>
        public override void Reset()
        {
            ResetVideoChip();
            _scrollX = 0;
            _scrollY = 0;
            _mode = 0;
            _size = 0;
        }

        // ── Private methods ────────────────────────────────────────────────
        // Render the current RAM contents into the framebuffer using the live registers.
        private void Render()
        {
            uint[] fb = Framebuffer!;
            if ((_mode & LcdModeGraph) != 0)
                RenderGraphics(fb);
            else
                RenderCharacter(fb);
        }

        // Graphics mode: each RAM byte = 8 horizontal pixels (MSB-first); 60 bytes per 64-byte row.
        private void RenderGraphics(uint[] fb)
        {
            for (int y = 0; y < ScreenHeight; y++)
            {
                uint rowBase = (uint)((_scrollY * 128) + (y * 64));
                int p = y * ScreenWidth;
                for (int x = 0; x < 60; x++)
                {
                    byte bits = _ram[(rowBase + (uint)x) & _ramMask];
                    for (int b = 0; b < 8; b++)
                        fb[p++] = ((bits >> (7 - b)) & 1) != 0 ? PenOn : PenOff;
                }
            }
        }

        // Character mode: 80x16 (6 px cells) or 60x16 (8 px cells) text from the char ROM.
        private void RenderCharacter(uint[] fb)
        {
            int fontBase = (_mode & LcdModeAlt) != 0 ? 1024 : 0;
            int chrw = (_size & LcdSizeChrw) != 0 ? 8 : 6;

            for (int y = 0; y < ScreenHeight; y++)
            {
                uint rowBase = (uint)((_scrollY * 128) + (_scrollX & 0x7F) + ((y / 8) * 128));
                int fontRow = y % 8;
                int p = y * ScreenWidth;
                for (int x = 0; x < ScreenWidth; x++)
                {
                    byte ch = _ram[(rowBase + (uint)(x / chrw)) & _ramMask];
                    byte bits = _charRom[fontBase + ((ch & 0x7F) * 8) + fontRow];
                    if ((ch & 0x80) != 0)
                        bits = (byte)~bits; // reverse video
                    int pixel = (bits >> (7 - (x % chrw))) & 1;
                    fb[p++] = pixel != 0 ? PenOn : PenOff;
                }
            }
        }
    }
}
