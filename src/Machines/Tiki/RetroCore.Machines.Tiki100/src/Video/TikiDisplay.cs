//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Common;
using RetroCore.SystemBus.Memory;

namespace RetroCore.Machines.Tiki100.Video
{
    /// <summary>
    /// TIKI-100 display controller — discrete TTL graphics logic with 32 KB VRAM.
    ///
    /// Resolutions:
    ///   HiRes  — 1024×256, 1 bpp (2 colours from 256-colour palette)
    ///   MedRes —  512×256, 2 bpp (4 colours)
    ///   LoRes  —  256×256, 4 bpp (16 colours)
    ///
    /// The pixel shifter always outputs 4-bit palette indices regardless of mode.
    /// In 1 bpp / 2 bpp modes the upper bits come from adjacent pixels in the shift
    /// register, so software must set palette slots in matching groups:
    ///   1 bpp — odd/even slots identical
    ///   2 bpp — every 4th slot identical (0=4=8=12, 1=5=9=13, …)
    ///
    /// Hardware vertical scrolling via AY-3-8912 Port A (register 0x0E).
    /// PAL-compatible 50 Hz output, 312 lines per frame (256 visible).
    ///
    /// I/O ports:
    ///   0x0C–0x0F  Graphics register   WRITE-ONLY (reads → 0xFF)
    ///   0x14–0x15  Palette register    WRITE-ONLY (reads → 0xFF)
    ///   Scroll arrives indirectly via AY sound chip Port A.
    /// </summary>
    [Chip(50,
        Name = "TIKI-100 Video Logic",
        Manufacturer = "Tiki Data",
        Description = "Discrete TTL graphics logic with 32 kB VRAM, hardware vertical scrolling, 256-colour palette; 1024×256 @1bpp, 512×256 @2bpp, 256×256 @4bpp",
        PartNumber = "—",
        Year = 1984)]
    [ChipIndirectRegisterMap(typeof(TikiDisplayRegister))]
    public class TikiDisplay : DisplayChipBase, IIndirectRegisterFile
    {
        // ─── Fields ─────────────────────────────────────────────────────────

        // VRAM — 32 KB, one linear 256-row bitplane, 128 bytes per row.
        // Byte order: left-to-right. Pixel order within byte: LSB first.
        private readonly RAM _videoRAM;

        // Per-pixel palette indices at native resolution (max 1024×256).
        // Converted to ARGB in GetDisplayBuffer — palette changes are retroactive.
        private readonly byte[] _indexBuffer;

        // 16-entry colour table — ARGB packed 0xAARRGGBB.
        private readonly uint[] _colorTable = new uint[16];

        // The same colours as the program wrote them, for the chip tools. $FF is black, as the table starts.
        private readonly byte[] _colorsWritten = CreateBlackColors();

        // Current native width: 1024 (HiRes), 512 (MedRes), 256 (LoRes).
        private int _activeWidth = 512;

        // Cached mode value (bits 4-5 of _modeRegister, shifted >> 4) for hot-path use.
        private int _cachedMode;

        // Beam-scan state
        private int _currentScanline;
        private int _currentBeamPos;
        private byte _renderWait;

        // --- Hardware registers ---

        /// <summary>
        /// Vertical scroll offset into VRAM, set via AY-3-8912 Port A (register 0x0E).
        /// Added to scanline row addresses during both CPU access and rendering.
        /// </summary>
        private byte _scrollRegister;

        /// <summary>
        /// Graphics control register (port 0x0C–0x0F, WRITE-ONLY on real HW).
        /// See <see cref="GraphicsRegister"/> for bit definitions.
        /// Soft copy maintained by system software at address $F04D.
        /// </summary>
        private byte _modeRegister;

        /// <summary>
        /// Palette colour register (port 0x14–0x15, WRITE-ONLY on real HW).
        /// Uses NEGATIVE logic — invert before extracting RGB.
        /// See <see cref="PaletteColor"/> for bit definitions.
        /// </summary>
        private byte _paletteRegister;

        // ─── Constants ──────────────────────────────────────────────────────

        // PAL timing
        private const int TotalLinesPerFrame = 312;
        private const int VisibleLineCount = 256;
        private const int PixelsPerGroup = 16;
        private const int BeamPositionMax = 1024;
        private const int VramSize = 32768;
        private const int VramMask = 0x7FFF;

        // Pre-cast enum masks — avoids repeated casts on the hot path.
        private const byte ModeMask = (byte)GraphicsRegister.ModeMask;
        private const byte PaletteWriteBit = (byte)GraphicsRegister.PaletteWrite;
        private const byte SlotMask = (byte)GraphicsRegister.PaletteSlotMask;
        private const byte RedMask = (byte)PaletteColor.InvRedMask;
        private const byte GreenMask = (byte)PaletteColor.InvGreenMask;
        private const byte BlueMask = (byte)PaletteColor.InvBlueMask;

        // Intensity lookup tables matching real hardware DAC levels.
        // Red/Green: 3 bits → 8 levels.  Blue: 2 bits → 4 levels.
        private static readonly byte[] IntensityMap3Bit = { 0, 36, 73, 109, 146, 182, 219, 255 };
        private static readonly byte[] IntensityMap2Bit = { 0x00, 0x55, 0xAA, 0xFF };

        // ─── Constructors ───────────────────────────────────────────────────

        /// <summary>Construct a TIKI-100 display chip covering <paramref name="length"/> bytes of VRAM starting at <paramref name="startAddress"/>. The VRAM window is normally 0x0000..0x7FFF (32 KB) and shares the address range with main RAM via the GFX-page bank-select bit.</summary>
        public TikiDisplay(uint startAddress, uint length, string name)
            : base(startAddress, length, name)
        {
            _videoRAM = new RAM(startAddress, length, name);
            _indexBuffer = new byte[BeamPositionMax * VisibleLineCount];
            _displayBuffer = new uint[BeamPositionMax * VisibleLineCount];

            // GetDisplayBuffer ALWAYS produces a full BeamPositionMax (1024) wide buffer — lower
            // modes are horizontally scaled up to fill 1024 (ConvertScale2/4). So the capability
            // width MUST be 1024 to match the buffer's row stride; reporting _activeWidth (512)
            // makes a contiguous-copy consumer read 512-wide rows from a 1024-stride buffer, which
            // shears the image. Aspect is handled by XFactor/YFactor below, not by the width.
            _capabilities = new DisplayCapabilities
            {
                Width = BeamPositionMax,
                Height = VisibleLineCount,
                // 1024×256 native buffer displayed as 1024×512 — square horizontally, doubled
                // vertically (the TIKI-100's tall pixels).
                XFactor = 1,
                YFactor = 2,
                ScaleFactor = 1,
                RefreshRate = 50.0,
                ColorDepth = 16,
                DisplayName = "TIKI-100 Video Logic",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = "HiRes: 1024×256×2  |  MedRes: 512×256×4  |  LoRes: 256×256×16",
                RenderingMode = DisplayRenderingMode.Pixel,
                SupportedVideoModes = new[]
                {
                    "1024×256 HiRes (2 colour)",
                    "512×256 MedRes (4 colour)",
                    "256×256 LoRes (16 colour)",
                },
                // TIKI-100 master crystal: 8 MHz dot clock feeds the discrete
                // TTL video state machine. The Z80 runs at /2 (4 MHz).
                CrystalHz = 8_000_000,
            };
        }

        // ─── Public methods — register access ───────────────────────────────

        /// <summary>
        /// Write the graphics control register (port 0x0C–0x0F).
        /// If <see cref="GraphicsRegister.PaletteWrite"/> is set, the current palette colour
        /// is applied to the selected slot immediately.
        /// Resolution changes trigger a full index-buffer repaint from VRAM.
        /// </summary>
        public void SetVideoMode(byte mode) => SetVideoModeInternal(mode);

        /// <summary>Running count of video-mode-register writes (port 0x0C–0x0F) — diagnostic counter confirming the ROM programs the display mode.</summary>
        public long ModeRegisterWriteCount { get; private set; }

        private void SetVideoModeInternal(byte mode)
        {
            ModeRegisterWriteCount++;
            int prevMode = _cachedMode;
            int newMode = (mode & ModeMask) >> 4;

            if ((mode & PaletteWriteBit) != 0)
            {
                ApplyPaletteEntry(mode & SlotMask);
                PaletteApplyCount++;
            }

            _modeRegister = mode;
            _cachedMode = newMode;

            // Mode 0 (Hold) freezes the pixel output — not a usable resolution.
            if (prevMode != newMode && newMode >= 1 && newMode <= 3)
            {
                _activeWidth = newMode switch
                {
                    1 => 1024,  // HiRes  1024×256 @ 1 bpp
                    2 => 512,   // MedRes  512×256 @ 2 bpp
                    _ => 256    // LoRes   256×256 @ 4 bpp
                };
                // Capability width stays at the 1024 buffer stride for every mode — lower modes are
                // scaled up to fill 1024 in GetDisplayBuffer, so the consumer always reads 1024-wide.
                Array.Clear(_indexBuffer, 0, _indexBuffer.Length);
                RepaintFromVRAM();
            }
        }

        /// <summary>Running count of palette-register writes — diagnostic counter, lets tests and UIs confirm the ROM actually programs the palette during boot.</summary>
        public long PaletteWriteCount { get; private set; }

        /// <summary>Running count of VRAM writes — diagnostic counter, confirms the ROM drew something to the framebuffer.</summary>
        public long VramWriteCount { get; private set; }

        /// <summary>Running count of applied palette entries (palette slots that the ROM has actually committed to the colour table). Smaller than <see cref="PaletteWriteCount"/> because most palette writes happen when the trigger bit is clear.</summary>
        public long PaletteApplyCount { get; private set; }

        /// <summary>
        /// Write the palette colour register (port 0x14–0x15).
        /// If <see cref="GraphicsRegister.PaletteWrite"/> is currently set in the graphics
        /// register the colour is applied to the active palette slot immediately.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WritePaletteRegister(byte colour)
        {
            _paletteRegister = colour;
            PaletteWriteCount++;

            if ((_modeRegister & PaletteWriteBit) != 0)
            {
                ApplyPaletteEntry(_modeRegister & SlotMask);
                PaletteApplyCount++;
            }
        }

        /// <summary>
        /// Write the vertical scroll register.
        /// On the TIKI-100 this value arrives via AY-3-8912 Port A (register 0x0E).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WriteScrollRegister(byte scrollValue)
        {
            _scrollRegister = scrollValue;
        }

        // ─── Public methods — base class overrides ──────────────────────────

        /// <summary>Scheduler tick — advances the electron-beam model, fires VSync at frame end, and bumps the frame counter when a frame completes. The host machine calls this from its CPU's per-cycle clock-out event. Overrides the virtual <see cref="DisplayChipBase.Tick"/> so this chip can also be driven through the DeviceScheduler.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override void Tick()
        {
            if (AdvanceBeam())
            {
                VSync();
                HasFrame();
                RecordFrameRendered();
                _displayStats.FrameCount++;
            }
        }

        /// <summary>
        /// Build the 1024×256 ARGB display buffer from the palette index buffer.
        /// Lower-resolution modes are horizontally scaled to fill 1024 pixels.
        /// </summary>
        public override uint[]? GetDisplayBuffer()
        {
            uint[] dst = _displayBuffer!;
            byte[] idx = _indexBuffer;
            uint[] pal = _colorTable;
            int width = _activeWidth;

            if (width == 1024)
                ConvertScale1(idx, dst, pal);
            else if (width == 512)
                ConvertScale2(idx, dst, pal);
            else
                ConvertScale4(idx, dst, pal);

            return dst;
        }

        /// <summary>Reset the display to its power-on state — clears VRAM, index buffer, and frame statistics; resets the mode register, palette registers, scroll register, and electron beam position.</summary>
        public override void Reset()
        {
            _videoRAM.Reset();
            Array.Clear(_indexBuffer, 0, _indexBuffer.Length);
            _displayStats.FrameCount = 0;
            _activeWidth = 512;
            _modeRegister = 0;
            _paletteRegister = 0;
            _scrollRegister = 0;
            _cachedMode = 0;
            _currentScanline = 0;
            _currentBeamPos = 0;
            _renderWait = 0;
            HasFrame(false);
        }

        /// <summary>Read from VRAM (memory-mapped at 0x0000–0x7FFF when GFX page active).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override byte Read(uint address)
        {
            return _videoRAM.Read((ushort)((address + (_scrollRegister << 7)) & VramMask));
        }

        /// <summary>Write to VRAM (memory-mapped at 0x0000–0x7FFF when GFX page active).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override void Write(uint address, byte value)
        {
            VramWriteCount++;
            _videoRAM.Write((ushort)((address + (_scrollRegister << 7)) & VramMask), value);
        }

        // ─── Private methods ────────────────────────────────────────────────

        /// <summary>
        /// Advance the raster beam and render pixel groups.
        /// Called once per CPU clock cycle. Returns true on VSYNC.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool AdvanceBeam()
        {
            // 20 MHz pixel clock → 1280 dots/line → 256 CPU ticks/line at 4 MHz.
            // We batch 5 groups of 16 dots every 4 ticks.
            if (++_renderWait < 4)
                return false;

            _renderWait = 0;

            int beam = _currentBeamPos;
            for (int i = 0; i < 5; i++)
            {
                RenderPixelGroup(_currentScanline, beam);
                beam += PixelsPerGroup;
                if (beam >= BeamPositionMax)
                    break;
            }
            _currentBeamPos = beam;

            if (beam >= BeamPositionMax)
            {
                _currentBeamPos = 0;
                _currentScanline++;
                HSync();
            }

            if (_currentScanline > TotalLinesPerFrame)
            {
                _currentScanline = 0;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Decode one group of 16 native pixels (2 VRAM bytes) into the index buffer.
        /// The number of actual pixels depends on the mode:
        ///   HiRes  — 16 pixels (8 per byte, 1 bpp)
        ///   MedRes —  8 pixels (4 per byte, 2 bpp)
        ///   LoRes  —  4 pixels (2 per byte, 4 bpp)
        /// Pixel order within each byte is LSB-first (bit 0 → leftmost pixel).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void RenderPixelGroup(int scanline, int beamPos)
        {
            if ((uint)scanline >= VisibleLineCount) return;

            int group = beamPos >> 4; // 0..63
            int vramAddr = ((scanline + _scrollRegister) << 7) | (group << 1);
            byte lo = _videoRAM.Read((ushort)(vramAddr & VramMask));
            byte hi = _videoRAM.Read((ushort)((vramAddr + 1) & VramMask));

            // All three modes unpack a 16-bit word (lo | hi<<8) into the index buffer.
            // bpp determines the pixel mask and stride. The shift register walks LSB-first.
            int bpp = _cachedMode; // 1, 2, or 4 bits per pixel (conveniently matches mode number for 1/2, mode 3 = 4bpp)
            int pixelCount;
            int pixelMask;
            int stride;

            switch (_cachedMode)
            {
                case 1: bpp = 1; pixelCount = 16; pixelMask = 0x01; stride = 1024; break; // HiRes
                case 2: bpp = 2; pixelCount = 8;  pixelMask = 0x03; stride = 512;  break; // MedRes
                case 3: bpp = 4; pixelCount = 4;  pixelMask = 0x0F; stride = 256;  break; // LoRes
                default: return; // Mode 0 (Hold) — pixel output frozen
            }

            int word = lo | (hi << 8);
            int p = (group * pixelCount) + (scanline * stride);

            for (int i = 0; i < pixelCount; i++)
            {
                _indexBuffer[p + i] = (byte)(word & pixelMask);
                word >>= bpp;
            }
        }

        /// <summary>Repaint the entire index buffer from VRAM after a resolution change.</summary>
        private void RepaintFromVRAM()
        {
            for (int addr = 0; addr < VramSize; addr += 2)
            {
                if (_videoRAM.Read((ushort)addr) != 0 || _videoRAM.Read((ushort)(addr + 1)) != 0)
                {
                    int row = addr >> 7;
                    int beamPos = ((addr & 0x7F) >> 1) << 4;
                    RenderPixelGroup(row, beamPos);
                }
            }
        }

        /// <summary>
        /// Convert the current palette register to ARGB and store in the colour table.
        /// Palette register uses inverted (negative) logic.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ApplyPaletteEntry(int slot)
        {
            _colorsWritten[slot] = _paletteRegister;
            byte inv = (byte)(~_paletteRegister);
            _colorTable[slot] =
                0xFF000000u
                | ((uint)IntensityMap3Bit[(inv & RedMask) >> 5] << 16)
                | ((uint)IntensityMap3Bit[(inv & GreenMask) >> 2] << 8)
                | (uint)IntensityMap2Bit[inv & BlueMask];
        }

        private static byte[] CreateBlackColors()
        {
            byte[] colors = new byte[16];
            Array.Fill(colors, (byte)0xFF);
            return colors;
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0) return 0;
            int color = registerIndex - (int)TikiDisplayRegister.Color0;
            if (color >= 0 && color < _colorsWritten.Length) return _colorsWritten[color];
            switch ((TikiDisplayRegister)registerIndex)
            {
                case TikiDisplayRegister.Mode: return _modeRegister;
                case TikiDisplayRegister.Palette: return _paletteRegister;
                case TikiDisplayRegister.Scroll: return _scrollRegister;
                default: return 0;
            }
        }

        /// <summary>HiRes: 1:1 copy, no scaling.</summary>
        private static void ConvertScale1(byte[] idx, uint[] dst, uint[] pal)
        {
            for (int i = 0; i < VisibleLineCount * BeamPositionMax; i++)
                dst[i] = pal[idx[i] & 0x0F];
        }

        /// <summary>MedRes: each pixel doubled horizontally (512 → 1024).</summary>
        private static void ConvertScale2(byte[] idx, uint[] dst, uint[] pal)
        {
            int dstOfs = 0;
            for (int y = 0; y < VisibleLineCount; y++)
            {
                int srcRow = y * 512;
                for (int x = 0; x < 512; x++)
                {
                    uint c = pal[idx[srcRow + x] & 0x0F];
                    dst[dstOfs] = c;
                    dst[dstOfs + 1] = c;
                    dstOfs += 2;
                }
            }
        }

        /// <summary>LoRes: each pixel quadrupled horizontally (256 → 1024).</summary>
        private static void ConvertScale4(byte[] idx, uint[] dst, uint[] pal)
        {
            int dstOfs = 0;
            for (int y = 0; y < VisibleLineCount; y++)
            {
                int srcRow = y * 256;
                for (int x = 0; x < 256; x++)
                {
                    uint c = pal[idx[srcRow + x] & 0x0F];
                    dst[dstOfs] = c;
                    dst[dstOfs + 1] = c;
                    dst[dstOfs + 2] = c;
                    dst[dstOfs + 3] = c;
                    dstOfs += 4;
                }
            }
        }

    }
}
