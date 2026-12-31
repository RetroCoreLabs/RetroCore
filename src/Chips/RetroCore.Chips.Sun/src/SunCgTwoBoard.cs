//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Sun cgtwo — 8-bit indexed color framebuffer (Sun-3 VME variant)
//
// Hardware doc: Sun-3 Architecture Manual
//
// Display options (cgtwo is Sun-3 only, VME bus):
//   ┌──────────────────────┬──────────────────────────────────────────────┬─────────┐
//   │       Machine        │                Valid Displays                │ Default │
//   ├──────────────────────┼──────────────────────────────────────────────┼─────────┤
//   │ Sun-3/60             │ bwtwo (P4), cgtwo (VME) at 0xFF400000       │ bwtwo   │
//   │ Sun-3/75,140,150,160 │ bwtwo (old-onboard), cgtwo (VME) 0xFF400000│ bwtwo   │
//   │ Sun-3/260,280        │ bwtwo (old-onboard), cgtwo (VME) 0xFF400000│ bwtwo   │
//   └──────────────────────┴──────────────────────────────────────────────┴─────────┘
//   cgtwo occupies 3.1 MB of VME A24 address space starting at board base.
//   On Sun-3 a "cgthree0" name is used for the same hardware.
//
// Memory map (from board base address):
//   0x000000 - 0x0FFFFF  8 bitmap planes (128 KB each, 1 bit/pixel)
//   0x100000 - 0x1FFFFF  Pixmap (1 byte/pixel, 8-bit indexed color)
//   0x200000 - 0x2FFFFF  Rasterop data port (same pixel addresses, ROP behavior)
//   0x300000 - 0x308FFF  Rasterop unit registers (9 units × 2 sets × 4 KB pages)
//   0x309000 - 0x309FFF  CSR register (16-bit, aliased across 4 KB page)
//   0x30A000 - 0x30AFFF  Plane mask register
//   0x30B000 - 0x30BFFF  Double buffer register (Sun-3)
//   0x30C000 - 0x30CFFF  DMA base register (Sun-3)
//   0x30D000 - 0x30DFFF  DMA width register (Sun-3)
//   0x30E000 - 0x30EFFF  Frame count register (Sun-3)
//   0x30F000 - 0x30FFFF  Interrupt vector register
//   0x310000 - 0x3105FF  Colormap (R, G, B × 256 × 16-bit big-endian)
//
// ──────────────────────────────────────────────────────────────────────
// Port note (2026-05): lifted verbatim from
// Emulated.HW/Sun/Display/SunCgTwoBoard.cs into a Path C compose shape.
//
// PATH C DEVIATION (preserved deliberately): Unlike the other three Sun
// display chips in this package, the CGTWO board is exposed as a SINGLE
// contiguous IMemoryDevice spanning the full 4 MB address window. The
// reason is the tight coupling between the bitmap, pixmap, and rasterop
// data surfaces via the FLAG_INVALID_PIXMAP / FLAG_INVALID_BITMAPS
// invalidation state machine. Splitting those into independent
// IMemoryDevice surfaces would require side-channel notification back
// to the chip on every byte access, defeating the purpose of the split
// while introducing a chance of divergence from legacy behaviour. The
// SunCgTwoBoard chip is therefore a Path A-style single-region device
// matching the legacy memory layout 1:1.

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Sun CGTWO VME color framebuffer — 8-bit indexed, 1152×900 @ 66 Hz, 256-entry RGB colormap.
    /// </summary>
    /// <remarks>
    /// Sun-3 VME-bus color frame buffer with 8 bitmap planes + 8-bit
    /// pixmap, rasterop unit, plane mask, interrupt vector, and 256-entry
    /// big-endian RGB colormap. The board occupies a 4 MB contiguous VME
    /// A24 window starting at <c>0xFF400000</c> on Sun-3.
    ///
    /// Reference: Sun-3 Architecture Manual.
    ///
    /// This chip is exposed as a single contiguous <see cref="IMemoryDevice"/>
    /// (not Path-C-split). See the port-note comment at the top of the source
    /// file for the rationale — the tight bitmap/pixmap/ROP invalidation
    /// state machine makes splitting inappropriate.
    /// </remarks>
    [Chip(66,
        Name = "CGTWO",
        Manufacturer = "Sun Microsystems",
        Description = "Color Frame Buffer, 8-bit indexed color, 1152×900 @ 66 Hz, 256-entry RGB colormap",
        PartNumber = "501-1101",
        Year = 1985)]
    [ChipRegisterMap(typeof(SunCgTwoRegister), RegionName = "Board", RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipIndirectRegisterMap(typeof(SunCgTwoRasterRegister), ChannelCount = ROP_UNIT_COUNT, RegisterWidthBytes = 2)]
    public sealed class SunCgTwoBoard : ChipBase, IDisplayChip, IMemoryDevice, IIndirectRegisterFile
    {
        // ── Memory layout constants ──
        private const int BITMAP_PLANE_SIZE = 131072;       // 1024*1024/8 = 128 KB per plane
        private const int BITMAP_PLANE_COUNT = 8;
        private const int BITMAP_REGION_SIZE = 0x100000;     // 1 MB total bitmaps
        private const int PIXMAP_OFFSET = 0x100000;
        private const int PIXMAP_SIZE = 0x100000;            // 1 MB pixmap
        private const int ROP_DATA_OFFSET = 0x200000;
        private const int ROP_DATA_SIZE = 0x100000;          // 1 MB rasterop data port
        private const int ROP_REGS_OFFSET = 0x300000;
        private const int ROP_REGS_END = 0x309000;           // 9 units × 0x1000
        private const int CSR_OFFSET = 0x309000;
        private const int PLANEMASK_OFFSET = 0x30A000;
        private const int DOUBLEBUF_OFFSET = 0x30B000;
        private const int DMA_BASE_OFFSET = 0x30C000;
        private const int DMA_WIDTH_OFFSET = 0x30D000;
        private const int FRAMECOUNT_OFFSET = 0x30E000;
        private const int INTVEC_OFFSET = 0x30F000;
        private const int COLORMAP_OFFSET = 0x310000;
        private const int COLORMAP_R_OFFSET = 0x310000;
        private const int COLORMAP_G_OFFSET = 0x310200;
        private const int COLORMAP_B_OFFSET = 0x310400;
        private const int COLORMAP_END = 0x310600;
        private const int TOTAL_ADDRESS_SPACE = 0x400000;    // 4 MB aligned for OBMEM

        private const int ROP_UNIT_COUNT = 9;
        private const int ROP_REGS_PER_UNIT = 16;
        private const int ROP_PRIME_OFFSET = 0x800;          // Prime registers at +0x800 within each unit's 4KB page

        // ── Rasterop function codes ──
        private const byte ROP_OP_SRC = 0xCC;                // Copy source
        private const byte ROP_OP_NOT_DST = 0x55;            // Invert destination

        // ── Invalidation flags ──
        private const int FLAG_INVALID_PIXMAP = 1;
        private const int FLAG_INVALID_BITMAPS = 2;
        private const int FLAG_INVALID_DISPLAYED = 4;

        // ── Monochrome mode sentinel ──
        private const int MONO_PLANE_NONE = -1;              // Full color (pixmap) mode

        // ── CSR register ──
        [Flags]
        private enum CgTwoCsr : ushort
        {
            ENABLE_VIDEO = 1 << 0,
            CMAP_UPDATE = 1 << 1,
            INT_ENABLE = 1 << 2,
            // Bits 5:3 = ROP mode (use ROP_MODE_MASK to extract)
            INT_ACTIVE = 1 << 6,
            RETRACE = 1 << 7,
            // Bits 15:8 = size + flags (read-only)
        }

        private const ushort CSR_ROP_MODE_MASK = 0x0038;     // Bits 5:3
        private const int CSR_ROP_MODE_SHIFT = 3;
        private const ushort CSR_WRITABLE_MASK = 0x003F;     // Bits 0-5 are writable
        private const ushort CSR_READONLY_MASK = 0xFFC0;     // Bits 6-15 are read-only

        // ── ROP modes (bits 5:3 of CSR) ──
        private const byte ROP_MODE_SWWPIX = 0x03;           // Single Write Pixel (0x18 >> 3)

        // ── CSR size codes (bits 15:8) ──
        private const ushort CSR_SIZE_1152_900 = 0x0000;
        private const ushort CSR_SIZE_1024_1024 = 0x0100;

        private const int DEFAULT_SCREEN_W = 1152;
        private const int DEFAULT_SCREEN_H = 900;

        // ── Fields ──

        /// <summary>Configured base address — set via <see cref="SetBaseAddress"/> before bus install.</summary>
        private uint _baseAddress;

        /// <summary>Raw memory: first 1 MB = 8 bitmap planes, next 1 MB = pixmap.</summary>
        private readonly byte[] _rawMemory;

        /// <summary>ARGB display output buffer.</summary>
        private readonly uint[] _screen;

        /// <summary>Raw colormap: 768 entries (256 R + 256 G + 256 B), 16-bit big-endian, only low 8 bits used.</summary>
        private readonly ushort[] _colormapRaw;

        /// <summary>Precomputed ARGB lookup table from colormap (256 entries).</summary>
        private readonly uint[] _colormapArgb;

        /// <summary>Control/Status Register.</summary>
        private ushort _csr;

        /// <summary>Plane mask register (low 8 bits).</summary>
        private byte _planeMask;

        /// <summary>Interrupt vector register.</summary>
        private ushort _interruptVector;

        /// <summary>Double buffer register (Sun-3, stubbed).</summary>
        private ushort _doubleBuffer;

        /// <summary>DMA base register (Sun-3, stubbed).</summary>
        private ushort _dmaBase;

        /// <summary>DMA width register (Sun-3, stubbed).</summary>
        private ushort _dmaWidth;

        /// <summary>Frame count register (Sun-3, stubbed).</summary>
        private ushort _frameCountReg;

        /// <summary>Rasterop unit registers: [unit * 2 + prime][register].</summary>
        private readonly ushort[,] _ropRegs;

        /// <summary>Buffered source value for rasterop writes.</summary>
        private byte _ropSourceBuffer;

        /// <summary>CSR read counter for vertical retrace faking (set RETRACE every 10th read).</summary>
        private int _csrReadCount;

        /// <summary>Invalidation flags tracking bitmap/pixmap/display coherency.</summary>
        private int _invalidFlags;

        /// <summary>
        /// Monochrome optimization: which bitmap plane to display when colormap is 2-color.
        /// <c>-1</c> = full color (pixmap) mode, <c>0..7</c> = display that bitmap plane as mono.
        /// </summary>
        private int _monoPlaneIndex;

        private readonly int _screenWidth;
        private readonly int _screenHeight;
        private readonly int _scanlineBytes;          // Bytes per scanline in bitmap planes (width / 8, 32-bit aligned)
        private readonly int _pixmapScanlineBytes;    // Bytes per scanline in pixmap (= width for 8bpp)

        // ── Display tracking ──
        private DisplayCapabilities _capabilities;
        private DisplayStatistics _stats;
        private bool _hasNewFrame;
        private long _frameCount;

        // ── Events ──

        /// <summary>IRQ line state — true = asserted, false = released.</summary>
        public delegate void BoolOutput(bool state);

        /// <summary>Raised whenever the IRQ line state changes (level-sensitive).</summary>
        public event BoolOutput? OnIRQ;

        /// <summary>Sync-signal callback shape — matches other Sun display chips for uniform interface.</summary>
        public delegate void SyncSignalHandler(bool isActive);

        /// <summary>Raised once per emulated frame (one <see cref="Tick"/> call).</summary>
        public event SyncSignalHandler? OnVsync;

        /// <summary>
        /// Construct a CGTWO color VME board. The machine sets the bus base
        /// address via <see cref="SetBaseAddress"/> before installing the chip.
        /// </summary>
        /// <param name="screenWidth">Native pixel width (default 1152).</param>
        /// <param name="screenHeight">Native pixel height (default 900).</param>
        /// <param name="name">Chip instance name for diagnostics.</param>
        public SunCgTwoBoard(int screenWidth = DEFAULT_SCREEN_W, int screenHeight = DEFAULT_SCREEN_H, string name = "CGTWO")
        {
            Name = name;
            _rawMemory = new byte[BITMAP_REGION_SIZE + PIXMAP_SIZE]; // 2 MB
            _colormapRaw = new ushort[256 * 3];
            _colormapArgb = new uint[256];
            _ropRegs = new ushort[ROP_UNIT_COUNT * 2, ROP_REGS_PER_UNIT];

            _screenWidth = screenWidth;
            _screenHeight = screenHeight;
            _scanlineBytes = ((screenWidth + 31) / 32) * 4;
            _pixmapScanlineBytes = screenWidth;
            _screen = new uint[screenWidth * screenHeight];

            // The plane mask starts at 0
            _planeMask = 0x00;
            _monoPlaneIndex = MONO_PLANE_NONE;
            _invalidFlags = FLAG_INVALID_DISPLAYED;

            // Default CSR: video enabled, size for 1152x900
            _csr = (ushort)(CgTwoCsr.ENABLE_VIDEO | (CgTwoCsr)CSR_SIZE_1152_900);

            _capabilities = new DisplayCapabilities
            {
                Width = screenWidth,
                Height = screenHeight,
                ScaleFactor = 1,
                RefreshRate = 66.0,
                ColorDepth = 256,
                DisplayName = "Sun CGTWO (501-1101)",
                Type = DisplayType.Secondary,
                IsActive = true,
                Priority = 90,
                VideoMode = "Color 1152×900 @ 66 Hz, 8-bit indexed (256 colors)",
                RenderingMode = DisplayRenderingMode.Frame,
            };

            // The colormap starts all-zero (all black). PROM/SunOS sets it.
            CookColormap();
        }

        // ── Accessors ─────────────────────────────────────────────────

        /// <summary>The configured 16-bit CSR value (diagnostic).</summary>
        public ushort Csr => _csr;

        /// <summary>The 8-bit plane mask (diagnostic).</summary>
        public byte PlaneMask => _planeMask;

        /// <summary>The 16-bit interrupt-vector register value.</summary>
        public ushort InterruptVector => _interruptVector;

        /// <summary>True when CSR <c>ENABLE_VIDEO</c> bit is set.</summary>
        public bool IsVideoEnabled => (_csr & (ushort)CgTwoCsr.ENABLE_VIDEO) != 0;

        /// <summary>Set the board's bus base address. Machine calls before installing on bus.</summary>
        /// <param name="baseAddress">Physical base address (Sun-3 VME default: <c>0xFF400000</c>).</param>
        public void SetBaseAddress(uint baseAddress)
        {
            _baseAddress = baseAddress;
            OnAddressesChanged();
        }

        // ── IMemoryDevice ─────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _baseAddress;

        /// <inheritdoc/>
        public uint EndAddress => _baseAddress + TOTAL_ADDRESS_SPACE - 1;

        /// <inheritdoc/>
        public uint Size => TOTAL_ADDRESS_SPACE;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
            => address >= _baseAddress && address < _baseAddress + TOTAL_ADDRESS_SPACE;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        /// <remarks>
        /// The low byte of <see cref="PeekIndirectRegister16"/>.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <summary>
        /// Reads a register of a raster chip.
        /// </summary>
        /// <param name="channel">
        /// 0 to 7 for the raster chip of a plane, 8 for the address that writes to all of them.
        /// </param>
        /// <param name="registerIndex">
        /// The register number, a <see cref="SunCgTwoRasterRegister"/>.
        /// </param>
        /// <returns>
        /// The word the register holds.
        /// </returns>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
            => (uint)channel < ROP_UNIT_COUNT && (uint)registerIndex < ROP_REGS_PER_UNIT ? _ropRegs[channel * 2, registerIndex] : (ushort)0;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => ReadImpl(address, peek: false);

        /// <summary>
        /// Reads a byte for a debugger. The status register counts its reads to bring the retrace bit; a
        /// look is not counted.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte the register holds.
        /// </returns>
        public byte PeekByte(uint address) => ReadImpl(address, peek: true);

        private byte ReadImpl(uint address, bool peek)
        {
            uint offset = address - _baseAddress;

            // Bitmap planes: 0x000000 - 0x0FFFFF
            if (offset < BITMAP_REGION_SIZE)
                return ReadBitmap(offset);

            // Pixmap: 0x100000 - 0x1FFFFF
            if (offset < ROP_DATA_OFFSET)
                return ReadPixmap(offset - PIXMAP_OFFSET);

            // Rasterop data port: 0x200000 - 0x2FFFFF
            if (offset < ROP_REGS_OFFSET)
                return ReadRopData(offset - ROP_DATA_OFFSET);

            // Rasterop registers: 0x300000 - 0x308FFF
            if (offset < CSR_OFFSET)
                return ReadRopRegister(offset - ROP_REGS_OFFSET);

            // CSR: 0x309000 - 0x309FFF
            if (offset < PLANEMASK_OFFSET)
                return ReadCsr(offset, peek);

            // Plane mask: 0x30A000 - 0x30AFFF
            if (offset < DOUBLEBUF_OFFSET)
                return ReadPlaneMask(offset);

            // Sun-3 registers: 0x30B000 - 0x30EFFF
            if (offset < INTVEC_OFFSET)
                return ReadSun3Register(offset);

            // Interrupt vector: 0x30F000 - 0x30FFFF
            if (offset < COLORMAP_OFFSET)
                return ReadInterruptVector(offset);

            // Colormap: 0x310000 - 0x3105FF
            if (offset < COLORMAP_END)
                return ReadColormap(offset);

            return 0xFF;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _baseAddress;

            // Bitmap planes: 0x000000 - 0x0FFFFF
            if (offset < BITMAP_REGION_SIZE)
            {
                WriteBitmap(offset, value);
                return;
            }

            // Pixmap: 0x100000 - 0x1FFFFF
            if (offset < ROP_DATA_OFFSET)
            {
                WritePixmap(offset - PIXMAP_OFFSET, value);
                return;
            }

            // Rasterop data port: 0x200000 - 0x2FFFFF
            if (offset < ROP_REGS_OFFSET)
            {
                WriteRopData(offset - ROP_DATA_OFFSET, value);
                return;
            }

            // Rasterop registers: 0x300000 - 0x308FFF
            if (offset < CSR_OFFSET)
            {
                WriteRopRegister(offset - ROP_REGS_OFFSET, value);
                return;
            }

            // CSR: 0x309000 - 0x309FFF
            if (offset < PLANEMASK_OFFSET)
            {
                WriteCsr(offset, value);
                return;
            }

            // Plane mask: 0x30A000 - 0x30AFFF
            if (offset < DOUBLEBUF_OFFSET)
            {
                WritePlaneMask(offset, value);
                return;
            }

            // Sun-3 registers: 0x30B000 - 0x30EFFF
            if (offset < INTVEC_OFFSET)
            {
                WriteSun3Register(offset, value);
                return;
            }

            // Interrupt vector: 0x30F000 - 0x30FFFF
            if (offset < COLORMAP_OFFSET)
            {
                WriteInterruptVector(offset, value);
                return;
            }

            // Colormap: 0x310000 - 0x3105FF
            if (offset < COLORMAP_END)
            {
                WriteColormap(offset, value);
                return;
            }
        }

        // ── IDisplayChip ──────────────────────────────────────────────

        /// <inheritdoc/>
        public DisplayCapabilities Capabilities => _capabilities;

        /// <inheritdoc/>
        public DisplayStatistics GetDisplayStatistics()
        {
            _stats.FrameCount = _frameCount;
            _stats.CurrentFPS = _capabilities.RefreshRate;
            _stats.VideoMode = _capabilities.VideoMode;
            return _stats;
        }

        /// <summary>Span-based framebuffer accessor.</summary>
        /// <returns>A stable span over the internal ARGB display buffer.</returns>
        public ReadOnlySpan<uint> GetDisplayBufferSpan()
        {
            uint[]? buf = GetDisplayBuffer();
            return buf is null ? ReadOnlySpan<uint>.Empty : buf.AsSpan();
        }

        /// <inheritdoc/>
        public void SetActive(bool active) => _capabilities.IsActive = active;

        /// <summary>True if a new frame was rendered since the last <see cref="GetDisplayBuffer"/> call. Reading clears the flag.</summary>
        public bool HasNewFrame
        {
            get
            {
                bool r = _hasNewFrame;
                _hasNewFrame = false;
                return r;
            }
        }

        /// <inheritdoc/>
        public uint[]? GetDisplayBuffer()
        {
            CgTwoCsr csrFlags = (CgTwoCsr)_csr;

            if ((csrFlags & CgTwoCsr.ENABLE_VIDEO) == 0)
            {
                Array.Fill(_screen, 0xFF000000u); // Black when video disabled
                return _screen;
            }

            if (_monoPlaneIndex != MONO_PLANE_NONE)
                RenderMonoPlane(_monoPlaneIndex);
            else
                RenderColorPixmap();

            return _screen;
        }

        // ── ChipBase ──────────────────────────────────────────────────

        /// <summary>
        /// Advance the chip by one scheduled frame. One <see cref="Tick"/>
        /// call corresponds to one emulated VSYNC.
        /// </summary>
        public override void Tick()
        {
            if (!IsEnabled) return;

            _frameCount++;
            _hasNewFrame = true;
            OnVsync?.Invoke(true);

            if ((_csr & (ushort)CgTwoCsr.INT_ENABLE) != 0)
            {
                _csr |= (ushort)CgTwoCsr.INT_ACTIVE;
                OnIRQ?.Invoke(true);
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            Array.Clear(_rawMemory);
            _csr = (ushort)(CgTwoCsr.ENABLE_VIDEO | (CgTwoCsr)CSR_SIZE_1152_900);
            _planeMask = 0x00;
            _interruptVector = 0;
            _ropSourceBuffer = 0;
            _csrReadCount = 0;
            _invalidFlags = FLAG_INVALID_DISPLAYED;
            _monoPlaneIndex = MONO_PLANE_NONE;
            _hasNewFrame = false;
            _frameCount = 0;
            Array.Clear(_colormapRaw);
            CookColormap();
        }

        // ════════════════════════════════════════════════════════════════
        //  Bitmap access (offsets 0x000000 - 0x0FFFFF)
        // ════════════════════════════════════════════════════════════════

        private byte ReadBitmap(uint offset)
        {
            if (offset >= (uint)_rawMemory.Length)
                return 0xFF;

            // If pixmap was written more recently, sync bitmaps first
            if ((_invalidFlags & FLAG_INVALID_BITMAPS) != 0)
                ValidateBitmapsFromPixmap();

            return _rawMemory[offset];
        }

        private void WriteBitmap(uint offset, byte value)
        {
            if (offset >= BITMAP_REGION_SIZE)
                return;

            _rawMemory[offset] = value;
            _invalidFlags |= FLAG_INVALID_PIXMAP | FLAG_INVALID_DISPLAYED;
            // Clear INVALID_BITMAPS since bitmaps are now authoritative
            _invalidFlags &= ~FLAG_INVALID_BITMAPS;
        }

        // ════════════════════════════════════════════════════════════════
        //  Pixmap access (offsets 0x100000 - 0x1FFFFF)
        // ════════════════════════════════════════════════════════════════

        private byte ReadPixmap(uint offset)
        {
            if (offset >= PIXMAP_SIZE)
                return 0xFF;

            // If bitmaps were written more recently, sync pixmap first
            if ((_invalidFlags & FLAG_INVALID_PIXMAP) != 0)
                ValidatePixmapFromBitmaps();

            return _rawMemory[PIXMAP_OFFSET + offset];
        }

        private void WritePixmap(uint offset, byte value)
        {
            if (offset >= PIXMAP_SIZE)
                return;

            _rawMemory[PIXMAP_OFFSET + offset] = value;
            _invalidFlags |= FLAG_INVALID_BITMAPS | FLAG_INVALID_DISPLAYED;
            // Clear INVALID_PIXMAP since pixmap is now authoritative
            _invalidFlags &= ~FLAG_INVALID_PIXMAP;
        }

        // ════════════════════════════════════════════════════════════════
        //  Rasterop data port (offsets 0x200000 - 0x2FFFFF)
        // ════════════════════════════════════════════════════════════════

        private byte ReadRopData(uint offset)
        {
            int ropMode = (_csr & CSR_ROP_MODE_MASK) >> CSR_ROP_MODE_SHIFT;

            if (ropMode != ROP_MODE_SWWPIX)
            {
                Logger.Log($"CGTWO: ROP data read in unsupported mode {ropMode}", Logger.LogLevel.Warning);
                return 0xFF;
            }

            // SWWPIX read: return pixel from pixmap masked by plane_mask
            if ((_invalidFlags & FLAG_INVALID_PIXMAP) != 0)
                ValidatePixmapFromBitmaps();

            if (offset >= PIXMAP_SIZE)
                return 0xFF;

            return (byte)(_rawMemory[PIXMAP_OFFSET + offset] & _planeMask);
        }

        private void WriteRopData(uint offset, byte value)
        {
            int ropMode = (_csr & CSR_ROP_MODE_MASK) >> CSR_ROP_MODE_SHIFT;

            if (ropMode != ROP_MODE_SWWPIX)
            {
                Logger.Log($"CGTWO: ROP data write in unsupported mode {ropMode}", Logger.LogLevel.Warning);
                return;
            }

            if (offset >= PIXMAP_SIZE)
                return;

            // Validate pixmap before ROP
            if ((_invalidFlags & FLAG_INVALID_PIXMAP) != 0)
                ValidatePixmapFromBitmaps();

            uint pixmapAddr = PIXMAP_OFFSET + offset;
            byte dst = _rawMemory[pixmapAddr];
            byte src = _ropSourceBuffer;

            // Get the rasterop function from unit 8 (last unit)
            byte ropOp = (byte)_ropRegs[8 * 2, 7]; // Unit 8, normal, register 7 = op

            // Apply rasterop
            byte result;
            if (ropOp == ROP_OP_SRC)
                result = src;
            else if (ropOp == ROP_OP_NOT_DST)
                result = (byte)~dst;
            else
                result = src; // Default to SRC copy for unimplemented ops

            // Apply plane mask
            byte final_pixel = (byte)((dst & ~_planeMask) | (result & _planeMask));
            _rawMemory[pixmapAddr] = final_pixel;

            // Buffer the written value as new source
            _ropSourceBuffer = value;

            _invalidFlags |= FLAG_INVALID_BITMAPS | FLAG_INVALID_DISPLAYED;
            _invalidFlags &= ~FLAG_INVALID_PIXMAP;
        }

        // ════════════════════════════════════════════════════════════════
        //  Rasterop registers (offsets 0x300000 - 0x308FFF)
        // ════════════════════════════════════════════════════════════════

        private byte ReadRopRegister(uint offset)
        {
            // Each unit has 4KB page: normal at base, prime at +0x800
            int unit = (int)(offset / 0x1000);
            if (unit >= ROP_UNIT_COUNT) return 0xFF;

            int withinPage = (int)(offset & 0xFFF);
            int isPrime = (withinPage >= ROP_PRIME_OFFSET) ? 1 : 0;
            int regOffset = (withinPage & 0x7FF);
            int regIndex = regOffset / 2;
            if (regIndex >= ROP_REGS_PER_UNIT) return 0xFF;

            ushort regValue = _ropRegs[unit * 2 + isPrime, regIndex];

            // Big-endian: even offset = high byte, odd = low byte
            if ((offset & 1) == 0)
                return (byte)(regValue >> 8);
            else
                return (byte)(regValue & 0xFF);
        }

        private void WriteRopRegister(uint offset, byte value)
        {
            int unit = (int)(offset / 0x1000);
            if (unit >= ROP_UNIT_COUNT) return;

            int withinPage = (int)(offset & 0xFFF);
            int isPrime = (withinPage >= ROP_PRIME_OFFSET) ? 1 : 0;
            int regOffset = (withinPage & 0x7FF);
            int regIndex = regOffset / 2;
            if (regIndex >= ROP_REGS_PER_UNIT) return;

            int slot = unit * 2 + isPrime;
            ushort current = _ropRegs[slot, regIndex];

            // Big-endian byte write
            if ((offset & 1) == 0)
                _ropRegs[slot, regIndex] = (ushort)((value << 8) | (current & 0xFF));
            else
                _ropRegs[slot, regIndex] = (ushort)((current & 0xFF00) | value);
        }

        // ════════════════════════════════════════════════════════════════
        //  CSR register (offset 0x309000)
        // ════════════════════════════════════════════════════════════════

        private byte ReadCsr(uint offset, bool peek)
        {
            // Retrace faking: set RETRACE every 10th read
            if (!peek) _csrReadCount++;
            ushort csrValue = _csr;

            if (_csrReadCount >= 10)
            {
                csrValue |= (ushort)CgTwoCsr.RETRACE;
                _csrReadCount = 0;
            }
            else
            {
                csrValue &= (ushort)~CgTwoCsr.RETRACE;
            }

            // 16-bit register aliased across 4KB page, big-endian
            if ((offset & 1) == 0)
                return (byte)(csrValue >> 8);
            else
                return (byte)(csrValue & 0xFF);
        }

        private void WriteCsr(uint offset, byte value)
        {
            ushort oldCsr = _csr;

            // Big-endian: update the appropriate byte, preserving read-only bits
            if ((offset & 1) == 0)
            {
                // High byte (bits 15:8) is read-only, ignore writes
            }
            else
            {
                // Low byte: only bits 0-5 are writable
                ushort newLow = (ushort)(value & CSR_WRITABLE_MASK);
                ushort preserved = (ushort)(_csr & CSR_READONLY_MASK);
                // Also preserve the high byte (read-only size bits)
                _csr = (ushort)((_csr & 0xFF00) | preserved | newLow);
            }

            // Check if CMAP_UPDATE was just set (0 -> 1)
            bool oldCmapUpdate = (oldCsr & (ushort)CgTwoCsr.CMAP_UPDATE) != 0;
            bool newCmapUpdate = (_csr & (ushort)CgTwoCsr.CMAP_UPDATE) != 0;

            if (!oldCmapUpdate && newCmapUpdate)
            {
                CookColormap();
                DetectMonochromeMode();
                _invalidFlags |= FLAG_INVALID_DISPLAYED;
            }
        }

        // ════════════════════════════════════════════════════════════════
        //  Plane mask (offset 0x30A000)
        // ════════════════════════════════════════════════════════════════

        private byte ReadPlaneMask(uint offset)
        {
            // 16-bit register, only low 8 bits used, aliased across 4KB page
            if ((offset & 1) == 0)
                return 0;
            else
                return _planeMask;
        }

        private void WritePlaneMask(uint offset, byte value)
        {
            if ((offset & 1) != 0)
                _planeMask = value;
        }

        // ════════════════════════════════════════════════════════════════
        //  Sun-3 specific registers (stubbed) — offsets 0x30B000 - 0x30EFFF
        // ════════════════════════════════════════════════════════════════

        private byte ReadSun3Register(uint offset)
        {
            // offset is already relative to board base (address - StartAddress)
            // Each register is a 16-bit value aliased across its 4KB page
            uint page = offset & 0xFFF000;
            if (page == DOUBLEBUF_OFFSET)
                return (byte)((offset & 1) == 0 ? (_doubleBuffer >> 8) : (_doubleBuffer & 0xFF));
            if (page == DMA_BASE_OFFSET)
                return (byte)((offset & 1) == 0 ? (_dmaBase >> 8) : (_dmaBase & 0xFF));
            if (page == DMA_WIDTH_OFFSET)
                return (byte)((offset & 1) == 0 ? (_dmaWidth >> 8) : (_dmaWidth & 0xFF));
            if (page == FRAMECOUNT_OFFSET)
                return (byte)((offset & 1) == 0 ? (_frameCountReg >> 8) : (_frameCountReg & 0xFF));
            return 0;
        }

        private void WriteSun3Register(uint offset, byte value)
        {
            // offset is already relative to board base. Sun-3 regs are stubbed (write-only).
            uint page = offset & 0xFFF000;

            if (page == DOUBLEBUF_OFFSET)
            {
                if ((offset & 1) == 0)
                    _doubleBuffer = (ushort)((value << 8) | (_doubleBuffer & 0xFF));
                else
                    _doubleBuffer = (ushort)((_doubleBuffer & 0xFF00) | value);
            }
            else if (page == DMA_BASE_OFFSET)
            {
                if ((offset & 1) == 0)
                    _dmaBase = (ushort)((value << 8) | (_dmaBase & 0xFF));
                else
                    _dmaBase = (ushort)((_dmaBase & 0xFF00) | value);
            }
            else if (page == DMA_WIDTH_OFFSET)
            {
                if ((offset & 1) == 0)
                    _dmaWidth = (ushort)((value << 8) | (_dmaWidth & 0xFF));
                else
                    _dmaWidth = (ushort)((_dmaWidth & 0xFF00) | value);
            }
            else if (page == FRAMECOUNT_OFFSET)
            {
                if ((offset & 1) == 0)
                    _frameCountReg = (ushort)((value << 8) | (_frameCountReg & 0xFF));
                else
                    _frameCountReg = (ushort)((_frameCountReg & 0xFF00) | value);
            }
        }

        // ════════════════════════════════════════════════════════════════
        //  Interrupt vector (offset 0x30F000)
        // ════════════════════════════════════════════════════════════════

        private byte ReadInterruptVector(uint offset)
        {
            if ((offset & 1) == 0)
                return (byte)(_interruptVector >> 8);
            else
                return (byte)(_interruptVector & 0xFF);
        }

        private void WriteInterruptVector(uint offset, byte value)
        {
            if ((offset & 1) == 0)
                _interruptVector = (ushort)((value << 8) | (_interruptVector & 0xFF));
            else
                _interruptVector = (ushort)((_interruptVector & 0xFF00) | value);
        }

        // ════════════════════════════════════════════════════════════════
        //  Colormap (offsets 0x310000 - 0x3105FF)
        // ════════════════════════════════════════════════════════════════

        private byte ReadColormap(uint offset)
        {
            // Colormap entries are 16-bit big-endian words
            int cmapByteIndex = (int)(offset - COLORMAP_OFFSET);
            if (cmapByteIndex < 0 || cmapByteIndex >= 256 * 3 * 2)
                return 0xFF;

            int entryIndex = cmapByteIndex / 2;
            ushort rawVal = _colormapRaw[entryIndex];

            if ((cmapByteIndex & 1) == 0)
                return (byte)(rawVal >> 8);
            else
                return (byte)(rawVal & 0xFF);
        }

        private void WriteColormap(uint offset, byte value)
        {
            int cmapByteIndex = (int)(offset - COLORMAP_OFFSET);
            if (cmapByteIndex < 0 || cmapByteIndex >= 256 * 3 * 2)
                return;

            int entryIndex = cmapByteIndex / 2;
            ushort current = _colormapRaw[entryIndex];

            if ((cmapByteIndex & 1) == 0)
                _colormapRaw[entryIndex] = (ushort)((value << 8) | (current & 0xFF));
            else
                _colormapRaw[entryIndex] = (ushort)((current & 0xFF00) | value);

            // If CMAP_UPDATE is set in CSR, recook colormap on write
            if ((_csr & (ushort)CgTwoCsr.CMAP_UPDATE) != 0)
            {
                CookColormap();
                DetectMonochromeMode();
                _invalidFlags |= FLAG_INVALID_DISPLAYED;
            }
        }

        // ════════════════════════════════════════════════════════════════
        //  Colormap processing
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// Convert raw 16-bit colormap entries to precomputed ARGB lookup table.
        /// Raw layout: entries 0-255 = Red, 256-511 = Green, 512-767 = Blue.
        /// Each entry is big-endian 16-bit, only low 8 bits are the intensity.
        /// </summary>
        private void CookColormap()
        {
            for (int i = 0; i < 256; i++)
            {
                byte r = (byte)(_colormapRaw[i] & 0xFF);
                byte g = (byte)(_colormapRaw[256 + i] & 0xFF);
                byte b = (byte)(_colormapRaw[512 + i] & 0xFF);
                _colormapArgb[i] = 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
            }
        }

        /// <summary>
        /// Detect if the colormap contains only two distinct colors (monochrome optimization).
        /// If so, find the single bitmap plane that distinguishes pixel 0 from pixel 255.
        /// </summary>
        private void DetectMonochromeMode()
        {
            uint color0 = _colormapArgb[0];
            uint color255 = _colormapArgb[255];

            // Check all 256 entries: each must match either color0 or color255
            int monoMask = 0xFF; // Candidate bits that distinguish the two groups

            for (int i = 1; i < 255; i++)
            {
                uint color = _colormapArgb[i];
                if (color == color0)
                {
                    // Pixel i maps to same color as 0 — clear bits that are set in i
                    monoMask &= ~i;
                }
                else if (color == color255)
                {
                    // Pixel i maps to same color as 255 — clear bits that are NOT set in i
                    monoMask &= i;
                }
                else
                {
                    // More than 2 colors: full color mode
                    _monoPlaneIndex = MONO_PLANE_NONE;
                    return;
                }
            }

            // monoMask should be a power of 2 (single bit) to identify the distinguishing plane
            if (monoMask != 0 && (monoMask & (monoMask - 1)) == 0)
            {
                // Find which bit is set
                int plane = 0;
                int mask = monoMask;
                while ((mask & 1) == 0)
                {
                    plane++;
                    mask >>= 1;
                }
                _monoPlaneIndex = plane;
            }
            else
            {
                _monoPlaneIndex = MONO_PLANE_NONE;
            }
        }

        // ════════════════════════════════════════════════════════════════
        //  Bitmap/Pixmap synchronization
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// Reconstruct pixmap from 8 bitmap planes.
        /// Each pixel byte is assembled from bit N of each plane N.
        /// </summary>
        private void ValidatePixmapFromBitmaps()
        {
            if ((_invalidFlags & FLAG_INVALID_PIXMAP) == 0) return;

            int pixelCount = _screenWidth * _screenHeight;
            if (pixelCount == 0)
            {
                _invalidFlags &= ~FLAG_INVALID_PIXMAP;
                return;
            }

            int bitmapBytes = _scanlineBytes * _screenHeight;

            for (int byteIdx = 0; byteIdx < bitmapBytes; byteIdx++)
            {
                // Gather bits from all 8 planes at this byte position
                byte b0 = _rawMemory[0 * BITMAP_PLANE_SIZE + byteIdx];
                byte b1 = _rawMemory[1 * BITMAP_PLANE_SIZE + byteIdx];
                byte b2 = _rawMemory[2 * BITMAP_PLANE_SIZE + byteIdx];
                byte b3 = _rawMemory[3 * BITMAP_PLANE_SIZE + byteIdx];
                byte b4 = _rawMemory[4 * BITMAP_PLANE_SIZE + byteIdx];
                byte b5 = _rawMemory[5 * BITMAP_PLANE_SIZE + byteIdx];
                byte b6 = _rawMemory[6 * BITMAP_PLANE_SIZE + byteIdx];
                byte b7 = _rawMemory[7 * BITMAP_PLANE_SIZE + byteIdx];

                // Each bitmap byte holds 8 pixels (MSB first)
                int pixmapBase = PIXMAP_OFFSET + byteIdx * 8;

                for (int bit = 7; bit >= 0; bit--)
                {
                    int pixelIdx = pixmapBase + (7 - bit);
                    if (pixelIdx >= PIXMAP_OFFSET + PIXMAP_SIZE) break;

                    byte pixel = 0;
                    if ((b0 & (1 << bit)) != 0) pixel |= 0x01;
                    if ((b1 & (1 << bit)) != 0) pixel |= 0x02;
                    if ((b2 & (1 << bit)) != 0) pixel |= 0x04;
                    if ((b3 & (1 << bit)) != 0) pixel |= 0x08;
                    if ((b4 & (1 << bit)) != 0) pixel |= 0x10;
                    if ((b5 & (1 << bit)) != 0) pixel |= 0x20;
                    if ((b6 & (1 << bit)) != 0) pixel |= 0x40;
                    if ((b7 & (1 << bit)) != 0) pixel |= 0x80;

                    _rawMemory[pixelIdx] = pixel;
                }
            }

            _invalidFlags &= ~FLAG_INVALID_PIXMAP;
        }

        /// <summary>
        /// Decompose pixmap into 8 bitmap planes.
        /// Each pixel byte's bit N goes to plane N.
        /// </summary>
        private void ValidateBitmapsFromPixmap()
        {
            if ((_invalidFlags & FLAG_INVALID_BITMAPS) == 0) return;

            int bitmapBytes = _scanlineBytes * _screenHeight;
            if (bitmapBytes == 0)
            {
                _invalidFlags &= ~FLAG_INVALID_BITMAPS;
                return;
            }

            for (int byteIdx = 0; byteIdx < bitmapBytes; byteIdx++)
            {
                byte p0 = 0, p1 = 0, p2 = 0, p3 = 0, p4 = 0, p5 = 0, p6 = 0, p7 = 0;
                int pixmapBase = PIXMAP_OFFSET + byteIdx * 8;

                for (int bit = 7; bit >= 0; bit--)
                {
                    int pixelIdx = pixmapBase + (7 - bit);
                    if (pixelIdx >= PIXMAP_OFFSET + PIXMAP_SIZE) break;

                    byte pixel = _rawMemory[pixelIdx];
                    int bitMask = 1 << bit;

                    if ((pixel & 0x01) != 0) p0 |= (byte)bitMask;
                    if ((pixel & 0x02) != 0) p1 |= (byte)bitMask;
                    if ((pixel & 0x04) != 0) p2 |= (byte)bitMask;
                    if ((pixel & 0x08) != 0) p3 |= (byte)bitMask;
                    if ((pixel & 0x10) != 0) p4 |= (byte)bitMask;
                    if ((pixel & 0x20) != 0) p5 |= (byte)bitMask;
                    if ((pixel & 0x40) != 0) p6 |= (byte)bitMask;
                    if ((pixel & 0x80) != 0) p7 |= (byte)bitMask;
                }

                _rawMemory[0 * BITMAP_PLANE_SIZE + byteIdx] = p0;
                _rawMemory[1 * BITMAP_PLANE_SIZE + byteIdx] = p1;
                _rawMemory[2 * BITMAP_PLANE_SIZE + byteIdx] = p2;
                _rawMemory[3 * BITMAP_PLANE_SIZE + byteIdx] = p3;
                _rawMemory[4 * BITMAP_PLANE_SIZE + byteIdx] = p4;
                _rawMemory[5 * BITMAP_PLANE_SIZE + byteIdx] = p5;
                _rawMemory[6 * BITMAP_PLANE_SIZE + byteIdx] = p6;
                _rawMemory[7 * BITMAP_PLANE_SIZE + byteIdx] = p7;
            }

            _invalidFlags &= ~FLAG_INVALID_BITMAPS;
        }

        // ════════════════════════════════════════════════════════════════
        //  Display rendering
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// Render pixmap through colormap to ARGB display buffer.
        /// </summary>
        private void RenderColorPixmap()
        {
            // Ensure pixmap is up to date
            if ((_invalidFlags & FLAG_INVALID_PIXMAP) != 0)
                ValidatePixmapFromBitmaps();

            int totalPixels = _screenWidth * _screenHeight;
            for (int i = 0; i < totalPixels; i++)
            {
                byte pixelIndex = _rawMemory[PIXMAP_OFFSET + i];
                _screen[i] = _colormapArgb[pixelIndex];
            }

            _invalidFlags &= ~FLAG_INVALID_DISPLAYED;
        }

        /// <summary>
        /// Render a single bitmap plane as monochrome using colors from the colormap.
        /// Uses color0 and color255 from the precomputed ARGB table.
        /// </summary>
        private void RenderMonoPlane(int planeIndex)
        {
            // Ensure bitmaps are up to date
            if ((_invalidFlags & FLAG_INVALID_BITMAPS) != 0)
                ValidateBitmapsFromPixmap();

            uint color0 = _colormapArgb[0];
            uint color255 = _colormapArgb[255];
            int planeBase = planeIndex * BITMAP_PLANE_SIZE;
            int pixelIdx = 0;

            for (int y = 0; y < _screenHeight; y++)
            {
                for (int x = 0; x < _screenWidth / 8; x++)
                {
                    byte planeByte = _rawMemory[planeBase + y * _scanlineBytes + x];

                    for (int bit = 7; bit >= 0; bit--)
                    {
                        bool isSet = (planeByte & (1 << bit)) != 0;
                        _screen[pixelIdx++] = isSet ? color255 : color0;
                    }
                }
            }

            _invalidFlags &= ~FLAG_INVALID_DISPLAYED;
        }

        // ────────────────────────────────────────────────────────────────
        // Known limitations / legacy preservation notes:
        //
        // - Path C DEVIATION: SunCgTwoBoard is a single contiguous
        //   IMemoryDevice spanning the full 4 MB VME address window. The
        //   bitmap, pixmap, and rasterop data surfaces are tightly
        //   coupled via the FLAG_INVALID_PIXMAP / FLAG_INVALID_BITMAPS
        //   invalidation state machine. Splitting them would require
        //   per-access side-channel callbacks and risks divergence from
        //   legacy behaviour. See the port-note at the top of this file.
        //
        // - The rasterop unit implements only two operations verbatim
        //   from the legacy chip: ROP_OP_SRC (0xCC, copy source) and
        //   ROP_OP_NOT_DST (0x55, invert destination). All other rasterop
        //   codes default to SRC copy. This is what the legacy code did
        //   and what PROM/SunOS were observed to tolerate. Do NOT extend.
        //
        // - The rasterop write to the data port BUFFERS the value
        //   written as the NEW source for the NEXT write. This means the
        //   first ROP write in a sequence uses the previous source
        //   buffer, the second uses the byte written by the first, etc.
        //   This is the model used here.
        //
        // - CSR RETRACE bit (vertical retrace) is faked by setting it
        //   every 10th CSR read. Real hardware drives it from the
        //   display logic; the legacy fake is sufficient for PROM
        //   diagnostic loops that wait for retrace before refreshing.
        //
        // - The DetectMonochromeMode optimization picks a single bitmap
        //   plane when the colormap collapses to two colours. Preserved
        //   verbatim; do NOT replace with a brute-force per-pixel check.
        //
        // - Sun-3 specific registers (DOUBLEBUF / DMA / FRAMECOUNT) are
        //   stubbed — writes are stored, reads return last-written value.
        //   The legacy chip never modelled DMA or double-buffering.
        // ────────────────────────────────────────────────────────────────
    }
}
