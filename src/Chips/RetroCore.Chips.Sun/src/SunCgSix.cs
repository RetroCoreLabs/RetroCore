//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Sun CG6 (GX/Lego) — Accelerated 8-bit indexed color P4 framebuffer.
//
// Reference: SunOS 4.1.4 sys/sundev/cg6reg.h, cgsix.c, p4reg.h
//            SunOS 4.1.4 usr.lib/libpixrect/cg6/cg6fbc.h, cg6thc.h
//
// The CG6 is the accelerated color option for Sun-3x/80 (P4 bus) and
// SPARCstation (SBus). It provides 256-color indexed display at 1152x900
// with hardware 2D acceleration (FBC rasterop engine + TEC transform engine).
//
// For initial boot and SunOS driver probe/attach, only the dumb framebuffer
// mode is needed: Bt458 RAMDAC, P4/FHC register, THC timing, direct VRAM access.
//
// Memory map (offsets from device base, from cg6reg.h):
//   +0x200000  Bt458 RAMDAC (addr +0, cmap +4, ctrl +8, omap +12)  CG6_ADDR_CMAP
//   +0x240000  DHC (ASSUMPTION: a second view of the Bt458 registers; see below)  CG6_ADDR_DHC
//              The LX PROM programs the whole palette (about 800 word writes: command
//              registers, the colour map and the overlay map) here and writes nothing at
//              +0x200000. Treating this region as a write-sink left the PROM logo in the
//              default grey ramp. That the hardware decodes the Bt458 at both offsets is
//              NOT confirmed by a document; it is the reading that makes the PROM's writes
//              coherent. BUGS.md has the row.
//   +0x280000  ALT (Alternate registers — unused, write-sink)       CG6_ADDR_ALT
//   +0x300000  FHC (FBC Hardware Config — single 32-bit register)   CG6_ADDR_FHC
//   +0x301000  THC (Timing/Hardware Cursor)                         CG6_ADDR_THC
//   +0x700000  FBC (Frame Buffer Controller — rasterop engine)      CG6_ADDR_FBC
//   +0x701000  TEC (Transform Engine Chip)                          CG6_ADDR_TEC
//   +0x800000  Color VRAM (8-bit indexed, 1 MB)                     CG6_ADDR_COLOR
//
// For Sun-3x/80 (P4 bus): base is 0x50000000, display at PA 0x50200000-0x50FFFFFF.
// The OBMEM alias 0xFF→0x50 is handled by the machine memory map, not here.
//
// ──────────────────────────────────────────────────────────────────────
// The CG6 has SEVEN register sub-regions clustered in the
// 0x200000..0x701FFF window (RAMDAC, DHC, ALT, FHC, THC, FBC, TEC) plus
// the 1 MB color VRAM at 0x800000. The chip itself owns the
// combined register window (with internal offset dispatch) and the color
// VRAM is exposed as a separate IMemoryDevice property. This preserves the
// non-contiguous machine bus
// layout (the 0xFE...FF gap between TEC and color VRAM stays open-bus).
//
// The FBC (drawing engine) follows Sun's FBC Reference Manual v3.0 (January
// 1988): rectangle DRAW, BLIT, FONT and the boolean rasterops are modelled, and the
// parts that are not (other polygons, HRMONO, LINEAR, PICK) throw
// NotSupportedException; see the FBC section. The legacy stub it replaced kept
// the registers as storage only, so the Sun-3 PROM's console never reached VRAM.
// The THC raster counters follow Sun's TEC manual v3.0 chapter 7. The TEC
// (transform engine) is still a storage stub.

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Sun CG6 (GX/Lego) accelerated 8-bit color framebuffer.
    /// </summary>
    /// <remarks>
    /// P4 bus version for Sun-3x/80, Bt458 RAMDAC, FHC/THC/FBC/TEC.
    /// The FHC register at offset <c>0x300000</c> reports type byte
    /// <c>0x61</c> (<c>P4_ID_FASTCOLOR + 1152x900</c>) so PROM and SunOS
    /// recognize the card as a CG6. SunOS framebuffer type:
    /// <c>FBTYPE_SUNFAST_COLOR</c> (12).
    ///
    /// Path C composition. The chip itself owns the combined register
    /// window (RAMDAC + DHC + ALT + FHC + THC + FBC + TEC,
    /// <c>0x200000..0x701FFF</c>). The 1 MB color VRAM at offset
    /// <c>0x800000</c> is exposed as a separate <see cref="IMemoryDevice"/>
    /// via <see cref="Vram"/>.
    ///
    /// References: SunOS 4.1.4 <c>sys/sundev/cg6reg.h</c>, <c>cgsix.c</c>,
    /// <c>p4reg.h</c>; <c>usr.lib/libpixrect/cg6/cg6fbc.h</c>,
    /// <c>cg6thc.h</c>.
    /// </remarks>
    [Chip(66,
        Name = "CGSIX",
        Manufacturer = "Sun Microsystems",
        Description = "Color Frame Buffer, 8-bit indexed, 1152x900, Bt458 RAMDAC + FBC/TEC accel",
        PartNumber = "CG6 (GX/Lego)",
        Year = 1990)]
    // The offsets count from StartAddress, which is the colour chip at 0x200000 of the card.
    [ChipRegisterMap(typeof(SunCgFourDacPort), RegionName = "Colour chip")]
    [ChipRegisterMap(typeof(SunCgSixFhcRegister), BaseOffset = 0x10_0000, RegionName = "FHC, set-up", RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipRegisterMap(typeof(SunCgSixThcRegister), BaseOffset = 0x10_1000, RegionName = "THC, timing and cursor", RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipRegisterMap(typeof(SunCgSixFbcRegister), BaseOffset = 0x50_0000, RegionName = "FBC, drawing", RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipRegisterMap(typeof(SunCgSixTecRegister), BaseOffset = 0x50_1000, RegionName = "TEC, transforms", RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipIndirectRegisterMap(typeof(SunRamdacRegister), RegionName = "Colour chip registers")]
    public sealed class SunCgSix : ChipBase, IDisplayChip, IMemoryDevice, IIndirectRegisterFile
    {
        // ── Region offsets from device base (cg6reg.h) ──
        private const uint OFF_CMAP = 0x200000;
        private const uint OFF_DHC = 0x240000;
        private const uint OFF_ALT = 0x280000;
        private const uint OFF_FHC = 0x300000;
        private const uint OFF_THC = 0x301000;
        private const uint OFF_FBC = 0x700000;
        private const uint OFF_TEC = 0x701000;
        private const uint OFF_COLOR = 0x800000;

        private const uint REGION_CMAP_SIZE = 0x2000;
        private const uint REGION_DHC_SIZE = 0x2000;
        private const uint REGION_ALT_SIZE = 0x1000;
        private const uint REGION_FHC_SIZE = 4;
        private const uint REGION_THC_SIZE = 0x1000;
        private const uint REGION_FBC_SIZE = 0x1000;
        private const uint REGION_TEC_SIZE = 0x1000;
        private const uint COLOR_SIZE = 0x100000;
        // Register window spans CMAP base through end of TEC region.
        private const uint REG_WINDOW_SIZE = OFF_TEC + REGION_TEC_SIZE - OFF_CMAP;

        // ── P4 register bits (p4reg.h) ──
        private const byte P4_REG_VIDEO = 0x20;
        private const byte P4_REG_INTEN = 0x02;
        private const byte P4_REG_INTCLR = 0x04;
        private const byte P4_REG_INT = 0x04;

        /// <summary>P4 type byte for accelerated color (CG6 family).</summary>
        public const byte P4_ID_FASTCOLOR = 0x60;

        /// <summary>P4 resolution byte for 1152x900.</summary>
        public const byte P4_ID_1152X900 = 0x01;

        // ── FHC register bits (cg6fbc.h) ──
        private const uint FHC_CONFIG_FBID_SHIFT = 24;
        private const uint FHC_CONFIG_REV_SHIFT = 20;
        private const uint FHC_CONFIG_RES_1152 = 0x00000800;
        private const uint FHC_CONFIG_CPU_68020 = 0x00000200;
        private const uint FHC_CONFIG_CPU_SPARC = 0x00000000;
        private const uint FHC_RO_MASK = 0xFFF01800;

        // ── THC HCMISC bits (cg6thc.h) ──
        private const uint THC_HCMISC_REVISION_MASK = 0x000F0000;
        private const uint THC_HCMISC_RESET = 0x00001000;
        private const uint THC_HCMISC_VIDEO = 0x00000400;
        private const uint THC_HCMISC_SYNC = 0x00000200;
        private const uint THC_HCMISC_VSYNC = 0x00000100;
        private const uint THC_HCMISC_SYNCEN = 0x00000080;
        private const uint THC_HCMISC_CURSOR_RES = 0x00000040;
        private const uint THC_HCMISC_INTEN = 0x00000020;
        private const uint THC_HCMISC_INT = 0x00000010;

        // ── THC raster counters (Sun TEC manual v3.0, Jan 1988, chapter 7) ──
        //
        // Pixel clock of the 1152x900 monitor, Table 7-1: 92.9405 MHz. It comes from the
        // board's oscillator, not from a register, so it is a constant of this card.
        private const long THC_PIXEL_CLOCK_HZ = 92_940_500;

        // Horizontal registers count in units of 16 pixels at 1152 and 32 pixels at 1600
        // (Figures 7-2 to 7-4, "16/32 Pixels"); HCMISC bit 6 picks which (Figure 7-8).
        private const long THC_HCOUNT_PIXELS_1152 = 16;
        private const long THC_HCOUNT_PIXELS_1600 = 32;

        // Field masks, Figures 7-2 to 7-6.
        private const uint THC_HFIELD_MASK = 0x7F;
        private const uint THC_VFIELD_MASK = 0x7FF;
        private const uint THC_HCHSDVS_CVLINE_MASK = 0x7FF;

        // ── FBC status bits (cg6fbc.h) ──
        private const uint FBC_BUSY = 0x10000000;
        private const uint FBC_FULL = 0x20000000;

        // ── THC sub-offsets (relative to OFF_THC) ──
        private const uint THC_HCHS = 0x800;
        private const uint THC_HCHSDVS = 0x804;
        private const uint THC_HCHD = 0x808;
        private const uint THC_HCVS = 0x80C;
        private const uint THC_HCVD = 0x810;
        private const uint THC_HCR = 0x814;
        private const uint THC_HCMISC = 0x818;
        private const uint THC_CURSOR = 0x8FC;
        private const uint THC_CURSORA = 0x900;
        private const uint THC_CURSORB = 0x980;

        // The cursor is 32 pixels wide and high (TEC manual v3.0, chapter 6). (2000,2000) is outside
        // the screen.
        private const int CURSOR_SIZE = 32;
        private const uint CURSOR_OFF_SCREEN = (2000u << 16) | 2000u;

        // Bt458 command register: control register 6, bits 1 and 0 show the overlay planes OL1 and OL0.
        private const int BT_COMMAND = 6;
        private const int BT_CR_OL_DISPLAY = 0x03;

        private const int SCREEN_W = 1152;
        private const int SCREEN_H = 900;

        // ── Configuration ──
        private uint _registerBaseAddress;
        private readonly CgSixVram _vram;
        // Whole lines of 1152 pixels in the video memory. The FBC draws in all of them; the picture shows
        // the first 900. Table 6-2 of the FBC manual ends a BLIT at line 899, but the server of OpenWindows
        // on the LX (2 MB) keeps what lies under a menu from line 1024 on and copies it back from there.
        private readonly int _memoryLines;
        private readonly uint[] _displayBuffer = new uint[SCREEN_W * SCREEN_H];
        private DisplayCapabilities _capabilities;
        private DisplayStatistics _stats;
        private bool _hasNewFrame;
        private long _frameCount;

        // ── FHC register (32-bit, at offset 0x300000) ──
        private uint _fhcConfig;

        // ── THC registers ──
        private uint _thcHchs;
        private uint _thcHchsdvs;
        private uint _thcHchd;
        private uint _thcHcvs;
        private uint _thcHcvd;
        private uint _thcHcr;
        private uint _thcHcmisc;
        private uint _thcCursorPos;
        private readonly uint[] _thcCursorA = new uint[32];
        private readonly uint[] _thcCursorB = new uint[32];
        // Where the cursor is shown: the address register as it was at the last vertical blanking.
        private uint _cursorShownAt = CURSOR_OFF_SCREEN;
        private bool _irqLine;

        // THC raster position: horizontal count (in 16- or 32-pixel units) and line.
        // Advanced from TimeSource before every access to a THC register or to the FBC's MISC; see
        // AdvanceThcCounters.
        private long _thcHCount;
        private long _thcLine;
        private long _thcPixelRemainder;
        private long _thcLastPixels;

        // ── FBC state (Sun FBC Reference Manual v3.0; see the FBC section below) ──
        private readonly int[] _fbcX = new int[4];
        private readonly int[] _fbcY = new int[4];
        private readonly int[] _fbcZ = new int[4];
        private readonly uint[] _fbcPattern = new uint[8];
        private int _fbcIndex;
        private uint _fbcAccStatus;
        private int _fbcRasterOffX;
        private int _fbcRasterOffY;
        private int _fbcAutoIncX;
        private int _fbcAutoIncY;
        private int _fbcClipMinX;
        private int _fbcClipMinY;
        private int _fbcClipMaxX;
        private int _fbcClipMaxY;
        private uint _fbcFColor;
        private uint _fbcBColor;
        private uint _fbcRasterOp;
        private uint _fbcPlaneMask;
        private uint _fbcPixelMask;
        private uint _fbcPattAlign;
        private uint _fbcMiscBlitSrcChk;
        private uint _fbcMiscMode;
        private uint _fbcMiscRender;
        private uint _fbcMiscBuf0Write = BUF_WRITE_ENABLE;   // after reset: see ResetFbc
        private uint _fbcMiscBuf1Write;
        private uint _fbcMiscBufRead;
        private uint _fbcMiscBufDisplay;
        private bool _fbcVblankOccured;

        // 32-bit access assembly from the byte-wide bus (see the FBC section).
        private uint _fbcReadLatch;
        private uint _fbcReadLatchReg = uint.MaxValue;
        private uint _fbcWriteLatch;
        private uint _fbcWriteLatchReg = uint.MaxValue;

        // Per-render tables built by FbcPrepareRender.
        private byte _fbcRopS0D0;
        private byte _fbcRopS0D1;
        private byte _fbcRopS1D0;
        private byte _fbcRopS1D1;
        private byte _fbcPlaneMaskNow;
        private uint _fbcPixelMaskSelectNow;

        // ── TEC transformation registers ──
        private readonly SunGxTec _tec;
        // 32-bit access assembly from the byte-wide bus, as for the FBC.
        private uint _tecWriteLatch;

        // ── Bt458 RAMDAC state ──
        private byte _btAddr;
        private int _btCmapComponent;
        private readonly byte[] _cmapR = new byte[256];
        private readonly byte[] _cmapG = new byte[256];
        private readonly byte[] _cmapB = new byte[256];
        private int _btOmapComponent;
        private readonly byte[] _omapR = new byte[4];
        private readonly byte[] _omapG = new byte[4];
        private readonly byte[] _omapB = new byte[4];
        private readonly byte[] _btCtrlRegs = new byte[16];

        // ── Events ──

        /// <summary>IRQ line state.</summary>
        public delegate void BoolOutput(bool state);

        /// <summary>
        /// Raised when the vertical blanking interrupt line changes. A card drives SBus level 5 with it.
        /// </summary>
        public event BoolOutput? OnIRQ;

        /// <summary>Sync-signal callback shape.</summary>
        public delegate void SyncSignalHandler(bool isActive);

        /// <summary>Raised once per emulated frame (one <see cref="Tick"/> call).</summary>
        public event SyncSignalHandler? OnVsync;

        /// <summary>
        /// Shape of the emulated clock the THC raster counters run from.
        /// </summary>
        /// <returns>
        /// The machine's emulated time in nanoseconds. It must never go backwards.
        /// </returns>
        public delegate long EmulatedNanosecondsSource();

        /// <summary>
        /// The machine's emulated clock, read on every THC register access so the line
        /// counter, CVLINE and the VSYNC_ bit follow the programmed timing.
        /// </summary>
        /// <remarks>
        /// Left null, the counters do not run: VSYNC_ and CVLINE then read back as stored,
        /// and a program that waits for vertical sync (the Sun-3 PROM does, sixteen times,
        /// before it turns the video on) waits for ever.
        /// </remarks>
        public EmulatedNanosecondsSource? TimeSource { get; set; }

        /// <summary>
        /// Construct a CG6 accelerated color framebuffer.
        /// </summary>
        /// <param name="cpuType">
        /// CPU bits for the FHC config register — <c>0</c> for SPARC,
        /// <c>1</c> for MC68020. Sun-3x/80 uses <c>1</c>; SBus SPARC variants use <c>0</c>.
        /// </param>
        /// <param name="name">Chip instance name for diagnostics.</param>
        /// <param name="vramBytes">
        /// Frame buffer size in bytes. The default is the 1 MB of the GX card and of the Sun-3
        /// and Sun-4c boards; the SPARCstation LX's on-board GX takes 2 MB with its optional
        /// VSIMM. The picture is always the first 1152x900 bytes.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="vramBytes"/> is smaller than one 1152x900 picture.
        /// </exception>
        public SunCgSix(int cpuType = 1, string name = "CGSIX", uint vramBytes = COLOR_SIZE)
        {
            if (vramBytes < SCREEN_W * SCREEN_H)
            {
                throw new ArgumentOutOfRangeException(nameof(vramBytes), vramBytes,
                    "the frame buffer must hold one 1152x900 picture");
            }
            Name = name;
            _vram = new CgSixVram(vramBytes, $"{name}_VRAM");
            _memoryLines = (int)(vramBytes / SCREEN_W);
            _tec = new SunGxTec(FbcIndexedWrite);

            // Initialize FHC config register (cg6fbc.h):
            // FBID=0x61 (FASTCOLOR + 1152x900 resolution code), REV=0xB, RES=1152x900, CPU per parameter
            //
            // cgsixprobe() reads byte 0 (bits 31:24) of this register:
            //   (id >> 24) & 0xF0 must equal 0x60 (P4_ID_FASTCOLOR) → 0x61 & 0xF0 = 0x60 ✓
            //   (id >> 24) & 0x0F is the resolution index → 0x61 & 0x0F = 1 → 1152x900 ✓
            uint cpuBits = cpuType == 1 ? FHC_CONFIG_CPU_68020 : FHC_CONFIG_CPU_SPARC;
            _fhcConfig = (0x61u << (int)FHC_CONFIG_FBID_SHIFT)
                       | (0x0Bu << (int)FHC_CONFIG_REV_SHIFT)
                       | FHC_CONFIG_RES_1152
                       | cpuBits;

            // Initialize THC misc: video enabled, sync enabled, revision 4 (board 501-2325)
            _thcHcmisc = THC_HCMISC_VIDEO | THC_HCMISC_SYNCEN
                       | (0x4u << 16);

            // SunOS attach defaults (1152x900 @ 66Hz from cgsixattach())
            _thcHchs = 0x010009;
            _thcHchsdvs = 0x570000;
            _thcHchd = 0x15005D;
            _thcHcvs = 0x010005;
            _thcHcvd = 0x2403A8;
            _thcHcr = 0x00016B;

            // Cursor off-screen (cgsixattach: (2000,2000))
            _thcCursorPos = CURSOR_OFF_SCREEN;

            // Default colormap = grayscale ramp
            for (int i = 0; i < 256; i++)
            {
                _cmapR[i] = (byte)i;
                _cmapG[i] = (byte)i;
                _cmapB[i] = (byte)i;
            }
            // Overlay colormap: 0=black, 1=white (SunOS cgsix_reset_cmap)
            _omapR[0] = 0; _omapG[0] = 0; _omapB[0] = 0;
            _omapR[1] = 255; _omapG[1] = 255; _omapB[1] = 255;

            _capabilities = new DisplayCapabilities
            {
                Width = SCREEN_W,
                Height = SCREEN_H,
                ScaleFactor = 1,
                RefreshRate = 66.0,
                ColorDepth = 8,
                DisplayName = "Sun CG6 Color (GX/Lego)",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = "Color 1152x900 @ 66 Hz 8-bit indexed (CG6, Bt458)",
                RenderingMode = DisplayRenderingMode.Frame,
            };
        }

        // ── Public accessors ──────────────────────────────────────────

        /// <summary>The 1 MB color VRAM exposed as a separate <see cref="IMemoryDevice"/>.</summary>
        public IMemoryDevice Vram => _vram;

        /// <summary>The current FHC configuration register value.</summary>
        public uint FhcConfig => _fhcConfig;

        /// <summary>The current THC HCMISC register value.</summary>
        public uint ThcHcmisc => _thcHcmisc;

        /// <summary>True when video output is currently enabled (THC HCMISC <c>VIDEO</c> bit).</summary>
        public bool IsVideoEnabled => (_thcHcmisc & THC_HCMISC_VIDEO) != 0;

        /// <summary>
        /// Read a colormap entry for tests / diagnostics.
        /// </summary>
        /// <param name="index">Palette entry index 0–255.</param>
        /// <returns>Tuple of (R, G, B) bytes.</returns>
        public (byte R, byte G, byte B) GetColormapEntry(int index)
            => (_cmapR[index], _cmapG[index], _cmapB[index]);

        /// <summary>
        /// Read an overlay-colormap entry for tests / diagnostics.
        /// </summary>
        /// <param name="index">Overlay palette index 0–3.</param>
        /// <returns>Tuple of (R, G, B) bytes.</returns>
        public (byte R, byte G, byte B) GetOverlayEntry(int index)
            => (_omapR[index], _omapG[index], _omapB[index]);

        /// <summary>
        /// Set the combined register-window base address. On Sun-3x/80
        /// pass <c>0x50200000</c> (the RAMDAC base); the chip computes
        /// each sub-region offset internally.
        /// </summary>
        /// <param name="cmapBase">Physical address of the Bt458 RAMDAC.</param>
        public void SetRegisterBaseAddress(uint cmapBase)
        {
            _registerBaseAddress = cmapBase;
            OnAddressesChanged();
        }

        /// <summary>Set the color VRAM's physical base address (typically <c>cmapBase + 0x600000</c>).</summary>
        public void SetVramBaseAddress(uint vramBase) => _vram.SetBaseAddress(vramBase);

        // ── IMemoryDevice — register window ───────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _registerBaseAddress;

        /// <inheritdoc/>
        public uint EndAddress => _registerBaseAddress + REG_WINDOW_SIZE - 1;

        /// <inheritdoc/>
        public uint Size => REG_WINDOW_SIZE;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
            => address >= _registerBaseAddress && address < _registerBaseAddress + REG_WINDOW_SIZE;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => ReadImpl(address, peek: false);

        /// <summary>
        /// Reads a byte for a debugger: the RAMDAC does not step on, the FBC draws nothing, and a register
        /// that is not modelled shows 0 instead of stopping the machine.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte the register holds.
        /// </returns>
        public override byte PeekByte(uint address) => ReadImpl(address, peek: true);

        // A look at the THC still brings its counters up to the present time: they are worked out from
        // the time alone, so the number of reads makes no difference to them.
        private byte ReadImpl(uint address, bool peek)
        {
            // Offsets in the legacy code are measured from device base
            // (0x50000000 on Sun-3x), starting from CG6_ADDR_CMAP (+0x200000).
            // The Path C register window starts at the RAMDAC base, so the
            // effective legacy offset is windowOffset + OFF_CMAP.
            uint offset = (address - _registerBaseAddress) + OFF_CMAP;

            if (offset >= OFF_CMAP && offset < OFF_CMAP + REGION_CMAP_SIZE)
                return ReadBt458(offset - OFF_CMAP, peek);

            if (offset >= OFF_DHC && offset < OFF_DHC + REGION_DHC_SIZE)
                return ReadBt458(offset - OFF_DHC, peek);

            if (offset >= OFF_ALT && offset < OFF_ALT + REGION_ALT_SIZE)
                return 0;

            if (offset >= OFF_FHC && offset < OFF_FHC + 4)
                return ReadFhc(offset - OFF_FHC);

            if (offset >= OFF_THC && offset < OFF_THC + REGION_THC_SIZE)
                return ReadThc(offset - OFF_THC);

            if (offset >= OFF_FBC && offset < OFF_FBC + REGION_FBC_SIZE)
                return peek ? ReadBE32(ReadFbcWord((offset - OFF_FBC) & ~3u, peek: true), (offset - OFF_FBC) & 3) : ReadFbc(offset - OFF_FBC);

            if (offset >= OFF_TEC && offset < OFF_TEC + REGION_TEC_SIZE)
                return ReadTec(offset - OFF_TEC);

            return 0xFF;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = (address - _registerBaseAddress) + OFF_CMAP;

            if (offset >= OFF_CMAP && offset < OFF_CMAP + REGION_CMAP_SIZE)
            {
                WriteBt458(offset - OFF_CMAP, value);
                return;
            }

            if (offset >= OFF_DHC && offset < OFF_DHC + REGION_DHC_SIZE)
            {
                WriteBt458(offset - OFF_DHC, value);
                return;
            }

            if (offset >= OFF_ALT && offset < OFF_ALT + REGION_ALT_SIZE)
                return;

            if (offset >= OFF_FHC && offset < OFF_FHC + 4)
            {
                WriteFhc(offset - OFF_FHC, value);
                return;
            }

            if (offset >= OFF_THC && offset < OFF_THC + REGION_THC_SIZE)
            {
                WriteThc(offset - OFF_THC, value);
                return;
            }

            if (offset >= OFF_FBC && offset < OFF_FBC + REGION_FBC_SIZE)
            {
                WriteFbc(offset - OFF_FBC, value);
                return;
            }

            if (offset >= OFF_TEC && offset < OFF_TEC + REGION_TEC_SIZE)
            {
                WriteTec(offset - OFF_TEC, value);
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

        /// <summary>
        /// True if a new frame was rendered since the last
        /// <see cref="GetDisplayBuffer"/> call. Reading clears the flag.
        /// </summary>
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
        /// <remarks>
        /// Render VRAM to ARGB via colormap lookup, with the hardware cursor on top.
        /// </remarks>
        public uint[]? GetDisplayBuffer()
        {
            // Check video enable — THC HCMISC bit 10
            if ((_thcHcmisc & THC_HCMISC_VIDEO) == 0)
            {
                Array.Fill(_displayBuffer, 0xFF000000u);
                return _displayBuffer;
            }

            int pixels = SCREEN_W * SCREEN_H;
            for (int i = 0; i < pixels; i++)
            {
                byte colorIdx = _vram.ReadDirect((uint)i);
                _displayBuffer[i] = 0xFF000000u
                                 | ((uint)_cmapR[colorIdx] << 16)
                                 | ((uint)_cmapG[colorIdx] << 8)
                                 | _cmapB[colorIdx];
            }
            DrawCursor();
            return _displayBuffer;
        }

        /// <summary>
        /// Puts the hardware cursor on the picture (TEC manual v3.0, chapter 6).
        /// </summary>
        /// <remarks>
        /// The two planes go to the overlay inputs of the RAMDAC: 00 shows the screen, any other pair
        /// that overlay colour (Figure 6-1). Bit 31 is the left-most pixel (Figures 6-2 and 6-3), and
        /// X and Y are signed, so the cursor can stick out on every side.
        /// Only the 1152 pixel form is here; the picture of this chip is always 1152x900.
        /// </remarks>
        private void DrawCursor()
        {
            int planes = _btCtrlRegs[BT_COMMAND] & BT_CR_OL_DISPLAY;
            int left = (short)(_cursorShownAt >> 16);
            int top = (short)_cursorShownAt;
            int firstColumn = Math.Max(0, -left);
            int endColumn = Math.Min(CURSOR_SIZE, SCREEN_W - left);
            int firstRow = Math.Max(0, -top);
            int endRow = Math.Min(CURSOR_SIZE, SCREEN_H - top);
            for (int row = firstRow; row < endRow; row++)
            {
                uint planeA = _thcCursorA[row];
                uint planeB = _thcCursorB[row];
                if ((planeA | planeB) == 0) continue;
                int line = ((top + row) * SCREEN_W) + left;
                for (int column = firstColumn; column < endColumn; column++)
                {
                    int bit = CURSOR_SIZE - 1 - column;
                    int color = (int)((((planeA >> bit) & 1) << 1) | ((planeB >> bit) & 1)) & planes;
                    if (color == 0) continue;
                    _displayBuffer[line + column] = 0xFF000000u
                                                  | ((uint)_omapR[color] << 16)
                                                  | ((uint)_omapG[color] << 8)
                                                  | _omapB[color];
                }
            }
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

            // "The ADDRESS register is read by the TEC's cursor control logic only at the beginning of
            // every vertical blanking period" (TEC manual 6.2).
            _cursorShownAt = _thcCursorPos;
            if ((_thcHcmisc & THC_HCMISC_INTEN) != 0)
            {
                _thcHcmisc |= THC_HCMISC_INT;
                UpdateIrqLine();
            }
        }

        // The line follows the two bits of HCMISC, and the event tells only of a change.
        private void UpdateIrqLine()
        {
            const uint both = THC_HCMISC_INTEN | THC_HCMISC_INT;
            bool line = (_thcHcmisc & both) == both;
            if (line == _irqLine) return;
            _irqLine = line;
            OnIRQ?.Invoke(line);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _vram.Reset();
            _btAddr = 0;
            _btCmapComponent = 0;
            _btOmapComponent = 0;
            _thcHcmisc |= THC_HCMISC_VIDEO;
            _thcHcmisc &= ~(THC_HCMISC_INTEN | THC_HCMISC_INT);
            UpdateIrqLine();
            _thcCursorPos = CURSOR_OFF_SCREEN;
            _cursorShownAt = CURSOR_OFF_SCREEN;
            _thcHCount = 0;
            _thcLine = 0;
            _thcPixelRemainder = 0;
            EmulatedNanosecondsSource? source = TimeSource;
            _thcLastPixels = source == null ? 0 : (long)((Int128)source() * THC_PIXEL_CLOCK_HZ / 1_000_000_000);
            ResetFbc();
            _tec.Reset();
            _tecWriteLatch = 0;
            _hasNewFrame = false;
            _frameCount = 0;
        }

        // ════════════════════════════════════════════════════════════════
        //  FHC — FBC Hardware Configuration Register
        // ════════════════════════════════════════════════════════════════
        //
        // Single 32-bit register at offset 0x300000. Big-endian.
        // Bits 31:24 = FBID, 23:20 = REV (read-only), 12:11 = RES (read-only).
        // This register also serves as the P4 register for Sun-3x probe.
        //
        // cgsixprobe() reads bits 31:24 and checks (id >> 24) & 0xF0 == 0x60.
        // The probe also extracts resolution from (id >> 24) & 0x0F.
        // FBID=0x61 → (0x61 & 0xF0)=0x60 ✓, (0x61 & 0x0F)=0x01 → 1152x900 ✓

        private byte ReadFhc(uint regOff)
        {
            int shift = (int)(3 - regOff) * 8;
            return (byte)((_fhcConfig >> shift) & 0xFF);
        }

        private void WriteFhc(uint regOff, byte value)
        {
            int shift = (int)(3 - regOff) * 8;
            uint mask = 0xFFu << shift;
            uint newVal = (_fhcConfig & ~mask) | ((uint)value << shift);
            _fhcConfig = (newVal & ~FHC_RO_MASK) | (_fhcConfig & FHC_RO_MASK);
        }

        // ════════════════════════════════════════════════════════════════
        //  THC — Timing/Hardware Cursor
        // ════════════════════════════════════════════════════════════════
        //
        // Register block at offset 0x301000 from device base.
        // Timing registers start at sub-offset 0x800 within THC block.
        // (struct thc has 512 u_int padding = 0x800 bytes before registers)

        //
        // Raster counters (TEC manual v3.0 chapter 7). The THC keeps a horizontal counter
        // clocked every 16 pixels (32 at 1600) and a line counter. Each timing register holds
        // "the state of the counter in which the signal should change, minus one", wrapped by
        // the count per line or per screen when it would go below zero (Table 7-2 text).
        //
        // Where the counters wrap: no register holds the totals, but for all five monitors of
        // Table 7-2 the display-end value is the total minus one (1152x900: HDE 93 for 1504/16
        // = 94 counts, VDE 936 for 937 lines; the same holds for 1024x768, 1024x1024,
        // 1152x870 and 1600x1280). So the horizontal counter runs 0..HDE and the line
        // counter 0..VDE.
        //
        // What a counter does when HDE or VDE is moved below its current value is not in the
        // manual; this model wraps it at once.

        /// <summary>
        /// Bring the THC raster counters up to the current emulated time.
        /// </summary>
        private void AdvanceThcCounters()
        {
            EmulatedNanosecondsSource? source = TimeSource;
            if (source == null) return;

            // Int128: nanoseconds times 92,940,500 passes long.MaxValue after about 99 s.
            long pixels = (long)((Int128)source() * THC_PIXEL_CLOCK_HZ / 1_000_000_000);
            long elapsed = pixels - _thcLastPixels;
            _thcLastPixels = pixels;
            if (elapsed <= 0) return;

            long unit = (_thcHcmisc & THC_HCMISC_CURSOR_RES) != 0 ? THC_HCOUNT_PIXELS_1600 : THC_HCOUNT_PIXELS_1152;
            long total = _thcPixelRemainder + elapsed;
            long counts = total / unit;
            _thcPixelRemainder = total % unit;

            long countsPerLine = (_thcHchd & THC_HFIELD_MASK) + 1;
            long linesPerScreen = (_thcHcvd & THC_VFIELD_MASK) + 1;
            long h = _thcHCount + counts;
            long lines = h / countsPerLine;
            _thcHCount = h % countsPerLine;
            // The FBC's MISC VBLANK_OCCURED "is set every time the display reaches the
            // vertical blanking" (FBC manual chapter 10): the line counter passing VDE.
            if (_thcLine + lines >= linesPerScreen) _fbcVblankOccured = true;
            _thcLine = (_thcLine + lines % linesPerScreen) % linesPerScreen;
        }

        /// <summary>
        /// True while the line counter is inside the vertical sync pulse.
        /// </summary>
        /// <remarks>
        /// The pulse starts when the counter steps past VSS and ends when it steps past VSE
        /// (HCVS, Figure 7-5), so it covers lines VSS+1..VSE, wrapping through zero when VSS
        /// is the larger. 1152x900 (VSS 1, VSE 5) gives lines 2..5, the four lines of
        /// Table 7-1; 1024x768 (VSS 812, VSE 5) gives lines 0..5, its six.
        /// </remarks>
        private bool ThcInVerticalSync()
        {
            long vss = (_thcHcvs >> 16) & THC_VFIELD_MASK;
            long vse = _thcHcvs & THC_VFIELD_MASK;
            if (vss < vse) return _thcLine > vss && _thcLine <= vse;
            return _thcLine > vss || _thcLine <= vse;
        }

        /// <summary>
        /// HCMISC as the CPU reads it, with the live VSYNC_ bit.
        /// </summary>
        /// <remarks>
        /// VSYNC_ (bit 8) shows the state of the active-low vertical sync signal, so it reads 0
        /// inside the pulse and 1 outside it (Figure 7-8).
        /// Not modelled: SYNC_ (bit 9), the composite sync, reads back as stored. How the
        /// serration pulses set by HSEDVS and HFSEDVS build it is not in the manual.
        /// </remarks>
        private uint ThcHcmiscRead()
        {
            if (TimeSource == null) return _thcHcmisc;
            uint value = _thcHcmisc & ~THC_HCMISC_VSYNC;
            if (!ThcInVerticalSync()) value |= THC_HCMISC_VSYNC;
            return value;
        }

        /// <summary>
        /// HCHSDVS as the CPU reads it, with the live CVLINE field.
        /// </summary>
        /// <remarks>
        /// CVLINE (bits 10-0) is the current vertical line (Figure 7-3). Not modelled: HFSEDVS
        /// (bits 29-24, read only) reads back as stored, because what it is computed from is
        /// not in the manual.
        /// </remarks>
        private uint ThcHchsdvsRead()
        {
            if (TimeSource == null) return _thcHchsdvs;
            return (_thcHchsdvs & ~THC_HCHSDVS_CVLINE_MASK) | ((uint)_thcLine & THC_HCHSDVS_CVLINE_MASK);
        }

        private byte ReadThc(uint thcOff)
        {
            AdvanceThcCounters();

            if (thcOff >= THC_HCHS && thcOff < THC_HCHS + 4)
                return ReadBE32(_thcHchs, thcOff - THC_HCHS);
            if (thcOff >= THC_HCHSDVS && thcOff < THC_HCHSDVS + 4)
                return ReadBE32(ThcHchsdvsRead(), thcOff - THC_HCHSDVS);
            if (thcOff >= THC_HCHD && thcOff < THC_HCHD + 4)
                return ReadBE32(_thcHchd, thcOff - THC_HCHD);
            if (thcOff >= THC_HCVS && thcOff < THC_HCVS + 4)
                return ReadBE32(_thcHcvs, thcOff - THC_HCVS);
            if (thcOff >= THC_HCVD && thcOff < THC_HCVD + 4)
                return ReadBE32(_thcHcvd, thcOff - THC_HCVD);
            if (thcOff >= THC_HCR && thcOff < THC_HCR + 4)
                return ReadBE32(_thcHcr, thcOff - THC_HCR);
            if (thcOff >= THC_HCMISC && thcOff < THC_HCMISC + 4)
                return ReadBE32(ThcHcmiscRead(), thcOff - THC_HCMISC);
            if (thcOff >= THC_CURSOR && thcOff < THC_CURSOR + 4)
                return ReadBE32(_thcCursorPos, thcOff - THC_CURSOR);

            // Cursor plane A: 32 words at THC+0x900
            if (thcOff >= THC_CURSORA && thcOff < THC_CURSORA + 128)
            {
                uint idx = (thcOff - THC_CURSORA) >> 2;
                uint byteOff = (thcOff - THC_CURSORA) & 3;
                return ReadBE32(_thcCursorA[idx], byteOff);
            }

            // Cursor plane B: 32 words at THC+0x980
            if (thcOff >= THC_CURSORB && thcOff < THC_CURSORB + 128)
            {
                uint idx = (thcOff - THC_CURSORB) >> 2;
                uint byteOff = (thcOff - THC_CURSORB) & 3;
                return ReadBE32(_thcCursorB[idx], byteOff);
            }

            // Padding / unmapped THC space
            return 0;
        }

        private void WriteThc(uint thcOff, byte value)
        {
            // Count up to now under the old settings, so a new timing value only acts from
            // the moment it is written.
            AdvanceThcCounters();

            if (thcOff >= THC_HCHS && thcOff < THC_HCHS + 4)
            { _thcHchs = WriteBE32(_thcHchs, thcOff - THC_HCHS, value); return; }
            if (thcOff >= THC_HCHSDVS && thcOff < THC_HCHSDVS + 4)
            { _thcHchsdvs = WriteBE32(_thcHchsdvs, thcOff - THC_HCHSDVS, value); return; }
            if (thcOff >= THC_HCHD && thcOff < THC_HCHD + 4)
            { _thcHchd = WriteBE32(_thcHchd, thcOff - THC_HCHD, value); return; }
            if (thcOff >= THC_HCVS && thcOff < THC_HCVS + 4)
            { _thcHcvs = WriteBE32(_thcHcvs, thcOff - THC_HCVS, value); return; }
            if (thcOff >= THC_HCVD && thcOff < THC_HCVD + 4)
            { _thcHcvd = WriteBE32(_thcHcvd, thcOff - THC_HCVD, value); return; }
            if (thcOff >= THC_HCR && thcOff < THC_HCR + 4)
            { _thcHcr = WriteBE32(_thcHcr, thcOff - THC_HCR, value); return; }
            if (thcOff >= THC_HCMISC && thcOff < THC_HCMISC + 4)
            {
                // THC HCMISC: revision bits (19:16) are read-only, and "the driver clears the
                // interrupt by setting the VBLANK IRQ OCCURED bit" (TEC manual 7.2), so a write can
                // only take that bit away. WriteBE32 leaves it as it is in the bytes not written.
                uint before = _thcHcmisc;
                uint written = WriteBE32(0, thcOff - THC_HCMISC, value);
                uint newVal = WriteBE32(_thcHcmisc, thcOff - THC_HCMISC, value);
                _thcHcmisc = (newVal & ~(THC_HCMISC_REVISION_MASK | THC_HCMISC_INT))
                           | (_thcHcmisc & (THC_HCMISC_REVISION_MASK | (THC_HCMISC_INT & ~written)));
                UpdateIrqLine();
                // "When the RESET bit is set all state machines except for the CPU interface are
                // reset" (TEC manual 7.2). The manual does not say whether the counters stay at zero
                // while the bit is set. That they run on rests on what the SPARCstation LX shows, not on
                // a manual: SunOS leaves RESET, video and sync all set (HCMISC 0x00041584) and has a
                // picture.
                if ((~before & _thcHcmisc & THC_HCMISC_RESET) != 0)
                {
                    _thcHCount = 0;
                    _thcLine = 0;
                    _thcPixelRemainder = 0;
                }
                return;
            }
            if (thcOff >= THC_CURSOR && thcOff < THC_CURSOR + 4)
            { _thcCursorPos = WriteBE32(_thcCursorPos, thcOff - THC_CURSOR, value); return; }

            if (thcOff >= THC_CURSORA && thcOff < THC_CURSORA + 128)
            {
                uint idx = (thcOff - THC_CURSORA) >> 2;
                uint byteOff = (thcOff - THC_CURSORA) & 3;
                _thcCursorA[idx] = WriteBE32(_thcCursorA[idx], byteOff, value);
                return;
            }

            if (thcOff >= THC_CURSORB && thcOff < THC_CURSORB + 128)
            {
                uint idx = (thcOff - THC_CURSORB) >> 2;
                uint byteOff = (thcOff - THC_CURSORB) & 3;
                _thcCursorB[idx] = WriteBE32(_thcCursorB[idx], byteOff, value);
                return;
            }
        }

        // ════════════════════════════════════════════════════════════════
        //  FBC — Frame Buffer Controller
        // ════════════════════════════════════════════════════════════════
        //
        // Source: Sun "FBC Reference Manual", version 3.0, January 21 1988 (Curtis Priem).
        // Chapter and figure numbers below are from that manual.
        //
        // What is modelled: the register file, the indexed address registers (Table 3-1),
        // DRAW of points, lines, triangles, quadrilaterals and aligned rectangles started by a
        // DRAWSTATUS read (chapter 5), BLIT started by a
        // BLITSTATUS read (chapter 6), FONT writes in COLOR1 and COLOR8 mode (chapter 7), and
        // the BOOLEAN rasterops with COLOR, PLANEMASK, PIXELMASK and PATTERN (chapter 9). The
        // Sun-3 v3.0.1 PROM paints its console with rectangle fills and FONT writes; the
        // SPARCstation LX PROM also scrolls its console with BLIT.
        //
        // What is not, and throws NotSupportedException so a program that needs it stops
        // where it needs it, instead of getting a register value that only looks right:
        //  - HRMONO mode, LINEAR rasterops and PICK mode.
        //  - Reading FONT.
        //  - Offsets the scan does not list: 0x020..0x07C and the spare word of each vertex
        //    (page 3 of the register list is missing).
        //
        // Pieces the manual does not state and that are derived here, each said where used:
        //  - The address register offsets (X0 at 0x080, see FBC_VERTEX_BASE), and those of
        //    IPOINT and ILINE (see FBC_IPOINT).
        //  - That the clip window edges are inclusive (chapter 4 is missing).
        //  - The test window of 5.1, which chapter 4 gives: see FbcIsDrawnByHardware.
        //  - How the autoincrement registers move the FONT registers (section 3.4 missing).
        //
        // All FBC registers are 32 bits and the manual allows only 32-bit aligned access
        // (chapter 2). The bus hands this chip one byte at a time, most significant first, so
        // a write takes effect when its fourth byte arrives and a read does its work (a
        // DRAWSTATUS read draws, a BLITSTATUS read copies) when its first byte is read.

        // ── Register offsets: chapter 2 register summary ──
        private const uint FBC_CONFIG = 0x000;
        private const uint FBC_MISC = 0x004;
        private const uint FBC_CLIPCHECK = 0x008;
        private const uint FBC_STATUS = 0x010;
        private const uint FBC_DRAWSTATUS = 0x014;
        private const uint FBC_BLITSTATUS = 0x018;
        private const uint FBC_FONT = 0x01C;

        // Address registers X0,Y0,Z0 .. X3,Y3,Z3 (Figure 3-2). The page of the register list
        // that gives their offsets is missing from the scan. Derived: the indexed registers
        // on the next page come in 16-byte groups of X, Y, Z and one spare word (ITRIABSX at
        // 0x880, ITRIRELX at 0x890), and RASTEROFFX follows at 0x0C0, so the four vertices
        // fill 0x080..0x0BF in that shape. The PROM agrees: it loads a FONT line through
        // 0x080 (X0), 0x084 (Y0) and 0x090 (X1).
        private const uint FBC_VERTEX_BASE = 0x080;
        private const uint FBC_VERTEX_END = 0x0C0;

        private const uint FBC_RASTEROFFX = 0x0C0;
        private const uint FBC_RASTEROFFY = 0x0C4;
        private const uint FBC_AUTOINCX = 0x0D0;
        private const uint FBC_AUTOINCY = 0x0D4;
        private const uint FBC_CLIPMINX = 0x0E0;
        private const uint FBC_CLIPMINY = 0x0E4;
        private const uint FBC_CLIPMAXX = 0x0F0;
        private const uint FBC_CLIPMAXY = 0x0F4;
        private const uint FBC_FCOLOR = 0x100;
        private const uint FBC_BCOLOR = 0x104;
        private const uint FBC_RASTEROP = 0x108;
        private const uint FBC_PLANEMASK = 0x10C;
        private const uint FBC_PIXELMASK = 0x110;
        private const uint FBC_PATTALIGN = 0x11C;
        private const uint FBC_PATTERN0 = 0x120;
        private const uint FBC_PATTERN_END = 0x140;

        // Indexed address registers (page 4 of the register list). Each object has ABS X,Y,Z
        // at +0, +4, +8 and REL X,Y,Z at +0x10, +0x14, +0x18.
        // IPOINT and ILINE are on the missing page 3. Derived: Table 3-1 lists the objects
        // as POINT, LINE, TRI, QUAD, RECT, and the three on page 4 are 0x40 apart (0x880,
        // 0x8C0, 0x900), which puts POINT at 0x800 and LINE at 0x840. The PROM writes 0x800
        // and 0x804 while it sets the FBC up.
        private const uint FBC_IPOINT = 0x800;
        private const uint FBC_ILINE = 0x840;
        private const uint FBC_ITRI = 0x880;
        private const uint FBC_IQUAD = 0x8C0;
        private const uint FBC_IRECT = 0x900;
        private const uint FBC_INDEXED_END = 0x91C;

        // ── MISC (Figure 10-2) ──
        private const uint MISC_BLIT_SRC_CHK_SHIFT = 20;
        private const uint MISC_VBLANK_OCCURED = 1u << 19;
        private const uint MISC_MODE_SHIFT = 17;
        private const uint MISC_RENDER_SHIFT = 15;
        private const uint MISC_BUF0_WRITE_SHIFT = 13;
        private const uint MISC_BUF1_WRITE_SHIFT = 11;
        private const uint MISC_BUF_READ_SHIFT = 9;
        private const uint MISC_BUF_DISPLAY_SHIFT = 7;
        private const uint MISC_MODIFY_INDEX = 1u << 6;
        private const uint MISC_INDEX_SHIFT = 4;
        private const uint MODE_COLOR8 = 1;
        private const uint MODE_COLOR1 = 2;
        private const uint MODE_HRMONO = 3;
        private const uint RENDER_RENDER = 1;
        private const uint RENDER_PICK = 2;
        private const uint BUF_WRITE_ENABLE = 1;
        private const uint BUF_WRITE_DISABLE = 2;
        private const uint BLIT_SRC_EXCLUDE = 1;
        private const uint BLIT_SRC_INCLUDE = 2;

        // ── RASTEROP (Figure 9-4) ──
        private const int ROP_PLANEMASK_SHIFT = 30;
        private const int ROP_PIXELMASK_SHIFT = 28;
        private const int ROP_PATTERN_SHIFT = 26;
        private const int ROP_POLYGON_SHIFT = 24;
        private const int ROP_UNSUPPORTED_SHIFT = 22;
        private const uint ROP_LINEAR = 1u << 17;
        private const uint ROP_SELECT_ZEROS = 1;
        private const uint ROP_SELECT_ONES = 2;
        private const uint ROP_SELECT_REGISTER = 3;
        private const uint ROP_POLYGON_OVERLAPPING = 1;
        private const uint ROP_POLYGON_NONOVERLAPPING = 2;
        private const uint ROP_ATTR_UNSUPPORTED = 1;

        // ── DRAWSTATUS / BLITSTATUS / STATUS bits (Figures 5-1, 6-1 and 8-1) ──
        private const uint ST_EXCEPTION = 1u << 31;
        private const uint ST_ACC_CLEAR = 1u << 31;
        private const uint ST_UNSUPPORTED_ATTR = 1u << 25;
        private const uint ST_HRMONO = 1u << 24;
        private const uint ST_ACC_OVERFLOW = 1u << 21;
        private const uint ST_ACC_PICK = 1u << 20;
        private const uint ST_ACC_MASK = ST_ACC_OVERFLOW | ST_ACC_PICK;
        // TEC EXCEPTION (bit 30) and TEC HIDDEN, INTERSECT and VISIBLE (18-16), in the order they have in
        // CLIPCHECK, where they are bits 31 and 30-28.
        private const uint ST_TEC_EXCEPTION = 1u << 30;
        private const uint ST_TEC_INTERSECT = 1u << 17;
        private const uint CLIPCHECK_EXCEPTION = 1u << 31;
        private const int CLIPCHECK_RESULT_SHIFT = 28;
        private const int ST_TEC_RESULT_SHIFT = 16;
        private const uint ST_BLIT_HARDWARE = 1u << 15;
        private const uint ST_BLIT_SOFTWARE = 1u << 14;
        private const int ST_BLIT_SRC_SHIFT = 11;
        private const int ST_BLIT_DST_SHIFT = 8;
        // One rectangle against the clip window: the three bits of the source and of the
        // destination in Figure 6-1, bits 13-11 and 10-8.
        private const uint WINDOW_VISIBLE = 1;
        private const uint WINDOW_INTERSECT = 2;
        private const uint WINDOW_HIDDEN = 4;
        private const uint ST_DRAW_HARDWARE = 1u << 4;
        private const uint ST_DRAW_SOFTWARE = 1u << 3;
        private const uint ST_DRAW_HIDDEN = 1u << 2;
        private const uint ST_DRAW_INTERSECT = 1u << 1;
        private const uint ST_DRAW_VISIBLE = 1u << 0;

        // CONFIG bits 10-9: the byte order of FONT, PIXELMASK and PATTERN (Figure 11-1).
        private const uint CONFIG_CPU_MASK = 0x600;
        private const uint CONFIG_CPU_80386 = 0x400;

        // DRAW_HARDWARE needs every vertex in -2**14 .. 2**14-1 (5.1, rule C3).
        private const int FBC_VERTEX_MIN = -16384;
        private const int FBC_VERTEX_MAX = 16383;

        // Table 3-1: how many consecutive vertices one indexed write fills, starting at INDEX.
        private const int IDX_POINT_COUNT = 4;
        private const int IDX_LINE_COUNT = 3;
        private const int IDX_TRI_COUNT = 2;
        private const int IDX_QUAD_COUNT = 1;
        private const int IDX_RECT_COUNT = 2;

        /// <summary>
        /// Read one 32-bit FBC register.
        /// </summary>
        /// <param name="reg">
        /// Word offset of the register in the FBC page.
        /// </param>
        /// <param name="peek">
        /// True for a debugger's look: nothing is drawn, and a register that is not modelled gives 0.
        /// </param>
        /// <returns>
        /// The register value. A DRAWSTATUS read also draws the loaded object when it has
        /// no exception (5.1), and a BLITSTATUS read copies the loaded rectangle (6.1).
        /// </returns>
        private uint ReadFbcWord(uint reg, bool peek)
        {
            if (reg == FBC_CONFIG) return _fhcConfig;
            if (reg == FBC_MISC) return FbcMiscRead();
            // "TEC Clip Check Register" in the FBC's register summary: the same register as the TEC's.
            if (reg == FBC_CLIPCHECK) return _tec.ClipCheck;
            if (reg == FBC_STATUS) return FbcStatusRead();
            // Reading these two starts the drawing. A look shows the status as it stands.
            if (peek && (reg == FBC_DRAWSTATUS || reg == FBC_BLITSTATUS)) return FbcStatusRead();
            if (reg == FBC_DRAWSTATUS) return FbcDrawStatusReadAndDraw();
            if (reg == FBC_BLITSTATUS) return FbcBlitStatusReadAndBlit();
            if (peek && reg == FBC_FONT) return 0;
            if (reg == FBC_FONT)
                throw new NotSupportedException("CG6 FBC: reading FONT is not modelled (FBC manual 7.1).");

            if (reg >= FBC_VERTEX_BASE && reg < FBC_VERTEX_END)
            {
                int vertex = (int)((reg - FBC_VERTEX_BASE) >> 4);
                uint field = (reg - FBC_VERTEX_BASE) & 0xF;
                if (field == 0x0) return (uint)_fbcX[vertex];
                if (field == 0x4) return (uint)_fbcY[vertex];
                if (peek) return 0;
                // Z is write only (Figure 3-2) and the fourth word is not in the manual.
                throw new NotSupportedException("CG6 FBC: read of offset 0x" + reg.ToString("X3") + " (write-only Z or an unlisted word).");
            }

            switch (reg)
            {
                case FBC_RASTEROFFX: return (uint)_fbcRasterOffX;
                case FBC_RASTEROFFY: return (uint)_fbcRasterOffY;
                case FBC_AUTOINCX: return (uint)_fbcAutoIncX;
                case FBC_AUTOINCY: return (uint)_fbcAutoIncY;
                case FBC_CLIPMINX: return (uint)_fbcClipMinX;
                case FBC_CLIPMINY: return (uint)_fbcClipMinY;
                case FBC_CLIPMAXX: return (uint)_fbcClipMaxX;
                case FBC_CLIPMAXY: return (uint)_fbcClipMaxY;
                case FBC_FCOLOR: return _fbcFColor;
                case FBC_BCOLOR: return _fbcBColor;
                case FBC_RASTEROP: return _fbcRasterOp;
                case FBC_PLANEMASK: return _fbcPlaneMask;
                case FBC_PIXELMASK: return _fbcPixelMask;
                case FBC_PATTALIGN: return _fbcPattAlign;
            }

            if (reg >= FBC_PATTERN0 && reg < FBC_PATTERN_END)
                return _fbcPattern[(reg - FBC_PATTERN0) >> 2];

            if (peek) return 0;
            throw new NotSupportedException("CG6 FBC: read of offset 0x" + reg.ToString("X3") + ", which the scanned FBC manual does not describe.");
        }

        /// <summary>
        /// Write one 32-bit FBC register.
        /// </summary>
        /// <param name="reg">
        /// Word offset of the register in the FBC page.
        /// </param>
        /// <param name="value">
        /// The 32-bit value written.
        /// </param>
        private void WriteFbcWord(uint reg, uint value)
        {
            // CONFIG "will not change if it is written to in the FBC address space" (chapter 11).
            if (reg == FBC_CONFIG) return;
            if (reg == FBC_MISC) { FbcMiscWrite(value); return; }
            if (reg == FBC_CLIPCHECK) { _tec.ClipCheck = value; return; }
            if (reg == FBC_STATUS) { FbcStatusWrite(value); return; }
            if (reg == FBC_DRAWSTATUS || reg == FBC_BLITSTATUS)
                throw new NotSupportedException("CG6 FBC: write to the read-only register at 0x" + reg.ToString("X3") + ".");
            if (reg == FBC_FONT) { FbcFontWrite(value); return; }

            if (reg >= FBC_VERTEX_BASE && reg < FBC_VERTEX_END)
            {
                int vertex = (int)((reg - FBC_VERTEX_BASE) >> 4);
                uint field = (reg - FBC_VERTEX_BASE) & 0xF;
                if (field == 0x0) { _fbcX[vertex] = (int)value; return; }
                if (field == 0x4) { _fbcY[vertex] = (int)value; return; }
                if (field == 0x8) { _fbcZ[vertex] = (int)value; return; }
                throw new NotSupportedException("CG6 FBC: write to offset 0x" + reg.ToString("X3") + ", the unlisted fourth word of a vertex.");
            }

            switch (reg)
            {
                case FBC_RASTEROFFX: _fbcRasterOffX = (int)value; return;
                case FBC_RASTEROFFY: _fbcRasterOffY = (int)value; return;
                case FBC_AUTOINCX: _fbcAutoIncX = (int)value; return;
                case FBC_AUTOINCY: _fbcAutoIncY = (int)value; return;
                case FBC_CLIPMINX: _fbcClipMinX = (int)value; return;
                case FBC_CLIPMINY: _fbcClipMinY = (int)value; return;
                case FBC_CLIPMAXX: _fbcClipMaxX = (int)value; return;
                case FBC_CLIPMAXY: _fbcClipMaxY = (int)value; return;
                // COLOR registers hold 8 bits (Figure 9-1), PLANEMASK too (Figure 9-5).
                case FBC_FCOLOR: _fbcFColor = value & 0xFF; return;
                case FBC_BCOLOR: _fbcBColor = value & 0xFF; return;
                case FBC_RASTEROP: FbcRasterOpWrite(value); return;
                case FBC_PLANEMASK: _fbcPlaneMask = value & 0xFF; return;
                case FBC_PIXELMASK: _fbcPixelMask = value; return;
                // PATTALIGN holds ALIGNX in bits 19-16 and ALIGNY in bits 3-0 (Figure 9-10).
                case FBC_PATTALIGN: _fbcPattAlign = value & 0x000F000F; return;
            }

            if (reg >= FBC_PATTERN0 && reg < FBC_PATTERN_END)
            {
                _fbcPattern[(reg - FBC_PATTERN0) >> 2] = value;
                return;
            }

            if (reg >= FBC_IPOINT && reg < FBC_INDEXED_END)
            {
                FbcIndexedWrite(reg, (int)value);
                return;
            }

            throw new NotSupportedException("CG6 FBC: write to offset 0x" + reg.ToString("X3") + ", which the scanned FBC manual does not describe.");
        }

        private byte ReadFbc(uint fbcOff)
        {
            uint reg = fbcOff & ~3u;
            uint lane = fbcOff & 3;
            // The register is read, with its side effects, once per 32-bit access: on the
            // first byte. The other three come from that same value.
            if (lane == 0 || reg != _fbcReadLatchReg)
            {
                _fbcReadLatch = ReadFbcWord(reg, peek: false);
                _fbcReadLatchReg = reg;
            }
            return ReadBE32(_fbcReadLatch, lane);
        }

        private void WriteFbc(uint fbcOff, byte value)
        {
            uint reg = fbcOff & ~3u;
            uint lane = fbcOff & 3;
            if (lane == 0)
            {
                _fbcWriteLatch = 0;
                _fbcWriteLatchReg = reg;
            }
            else if (reg != _fbcWriteLatchReg)
            {
                throw new NotSupportedException("CG6 FBC: byte write to 0x" + fbcOff.ToString("X3")
                    + " without the rest of its 32-bit word; the FBC takes 32-bit accesses only (FBC manual chapter 2).");
            }
            _fbcWriteLatch = WriteBE32(_fbcWriteLatch, lane, value);
            if (lane == 3)
            {
                _fbcWriteLatchReg = uint.MaxValue;
                WriteFbcWord(reg, _fbcWriteLatch);
            }
        }

        // ── MISC (chapter 10) ──

        private uint FbcMiscRead()
        {
            AdvanceThcCounters();
            return (_fbcMiscBlitSrcChk << (int)MISC_BLIT_SRC_CHK_SHIFT)
                 | (_fbcVblankOccured ? MISC_VBLANK_OCCURED : 0)
                 | (_fbcMiscMode << (int)MISC_MODE_SHIFT)
                 | (_fbcMiscRender << (int)MISC_RENDER_SHIFT)
                 | (_fbcMiscBuf0Write << (int)MISC_BUF0_WRITE_SHIFT)
                 | (_fbcMiscBuf1Write << (int)MISC_BUF1_WRITE_SHIFT)
                 | (_fbcMiscBufRead << (int)MISC_BUF_READ_SHIFT)
                 | (_fbcMiscBufDisplay << (int)MISC_BUF_DISPLAY_SHIFT)
                 | ((uint)_fbcIndex << (int)MISC_INDEX_SHIFT);
        }

        /// <summary>
        /// Write MISC. A two-bit field written as 00 keeps its value ("00=ignore").
        /// </summary>
        private void FbcMiscWrite(uint value)
        {
            _fbcMiscBlitSrcChk = KeepUnlessIgnore(_fbcMiscBlitSrcChk, value >> (int)MISC_BLIT_SRC_CHK_SHIFT);
            _fbcMiscMode = KeepUnlessIgnore(_fbcMiscMode, value >> (int)MISC_MODE_SHIFT);
            _fbcMiscRender = KeepUnlessIgnore(_fbcMiscRender, value >> (int)MISC_RENDER_SHIFT);
            _fbcMiscBuf0Write = KeepUnlessIgnore(_fbcMiscBuf0Write, value >> (int)MISC_BUF0_WRITE_SHIFT);
            _fbcMiscBuf1Write = KeepUnlessIgnore(_fbcMiscBuf1Write, value >> (int)MISC_BUF1_WRITE_SHIFT);
            _fbcMiscBufRead = KeepUnlessIgnore(_fbcMiscBufRead, value >> (int)MISC_BUF_READ_SHIFT);
            _fbcMiscBufDisplay = KeepUnlessIgnore(_fbcMiscBufDisplay, value >> (int)MISC_BUF_DISPLAY_SHIFT);
            // "Writing a one to the VBLANK_OCCURED bit will clear VBLANK_OCCURED." A blanking up to
            // now counts as before the write.
            if ((value & MISC_VBLANK_OCCURED) != 0)
            {
                AdvanceThcCounters();
                _fbcVblankOccured = false;
            }
            if ((value & MISC_MODIFY_INDEX) != 0) _fbcIndex = (int)((value >> (int)MISC_INDEX_SHIFT) & 3);
        }

        private static uint KeepUnlessIgnore(uint current, uint field)
        {
            field &= 3;
            return field == 0 ? current : field;
        }

        // ── RASTEROP (9.2) ──

        /// <summary>
        /// Write RASTEROP. The five two-bit select fields keep their value when written as 00
        /// ("00=Ignore", Figure 9-4); bits 17-0 are always loaded.
        /// </summary>
        private void FbcRasterOpWrite(uint value)
        {
            uint result = value & 0x0003FFFF;
            int shift = ROP_UNSUPPORTED_SHIFT;
            while (shift <= ROP_PLANEMASK_SHIFT)
            {
                uint field = (value >> shift) & 3;
                if (field == 0) field = (_fbcRasterOp >> shift) & 3;
                result |= field << shift;
                shift += 2;
            }
            _fbcRasterOp = result;
        }

        // ── STATUS (chapter 8) ──

        /// <summary>
        /// STATUS as read.
        /// </summary>
        /// <remarks>
        /// Drawing here finishes inside the DRAWSTATUS read, so FULL and BUSY read 0.
        /// Not modelled: the DRAW and BLIT classification bits (15-8, 4-0) that STATUS also
        /// carries. They read 0. The PROM only tests BUSY here, and computing them needs, for
        /// anything but a rectangle, chapter 4.
        /// </remarks>
        private uint FbcStatusRead()
        {
            uint value = _fbcAccStatus | FbcTecStatus();
            if (_fbcMiscMode == MODE_HRMONO) value |= ST_HRMONO;
            if (((_fbcRasterOp >> ROP_UNSUPPORTED_SHIFT) & 3) == ROP_ATTR_UNSUPPORTED) value |= ST_UNSUPPORTED_ATTR;
            return value;
        }

        // The four bits of the TEC's CLIPCHECK that the FBC's status registers repeat.
        private uint FbcTecStatus()
        {
            uint clipCheck = _tec.ClipCheck;
            uint status = ((clipCheck >> CLIPCHECK_RESULT_SHIFT) & 7) << ST_TEC_RESULT_SHIFT;
            if ((clipCheck & CLIPCHECK_EXCEPTION) != 0) status |= ST_TEC_EXCEPTION;
            return status;
        }

        /// <summary>
        /// Write STATUS: only the accumulated flags change (chapter 8).
        /// </summary>
        private void FbcStatusWrite(uint value)
        {
            if ((value & ST_ACC_CLEAR) != 0) _fbcAccStatus &= ~(value & ST_ACC_MASK);
            else _fbcAccStatus = value & ST_ACC_MASK;
        }

        // ── Indexed address registers (3.2, Table 3-1) ──

        /// <summary>
        /// Load a coordinate through an indexed address register.
        /// </summary>
        /// <remarks>
        /// Absolute registers add RASTEROFFX or RASTEROFFY; relative ones add X[INDEX-1] or
        /// Y[INDEX-1]. The value goes into as many consecutive vertices from INDEX as Table
        /// 3-1 lists. INDEX steps after every X write, and after a Y write only for aligned
        /// rectangles.
        /// The Z rows of Table 3-1 print Y register names; the value is kept in Z here, which
        /// nothing reads. The TEC loads its results through the same registers.
        /// </remarks>
        private void FbcIndexedWrite(uint reg, int value)
        {
            uint group;
            int count;
            bool yStepsIndex;
            if (reg >= FBC_IRECT) { group = FBC_IRECT; count = IDX_RECT_COUNT; yStepsIndex = true; }
            else if (reg >= FBC_IQUAD) { group = FBC_IQUAD; count = IDX_QUAD_COUNT; yStepsIndex = false; }
            else if (reg >= FBC_ITRI) { group = FBC_ITRI; count = IDX_TRI_COUNT; yStepsIndex = false; }
            else if (reg >= FBC_ILINE) { group = FBC_ILINE; count = IDX_LINE_COUNT; yStepsIndex = false; }
            else { group = FBC_IPOINT; count = IDX_POINT_COUNT; yStepsIndex = false; }

            uint field = reg - group;
            if (field >= 0x20)
                throw new NotSupportedException("CG6 FBC: write to offset 0x" + reg.ToString("X3") + ", which the scanned FBC manual does not describe.");
            bool relative = field >= 0x10;
            uint axis = field & 0xF;
            if (axis > 0x8 || (field & 3) != 0)
                throw new NotSupportedException("CG6 FBC: write to offset 0x" + reg.ToString("X3") + ", which the scanned FBC manual does not describe.");

            int previous = (_fbcIndex + 3) & 3;
            int[] target = axis == 0x0 ? _fbcX : axis == 0x4 ? _fbcY : _fbcZ;
            int baseValue;
            if (axis == 0x0) baseValue = relative ? _fbcX[previous] : _fbcRasterOffX;
            else if (axis == 0x4) baseValue = relative ? _fbcY[previous] : _fbcRasterOffY;
            else baseValue = relative ? _fbcZ[previous] : 0;

            int loaded = baseValue + value;
            for (int i = 0; i < count; i++)
                target[(_fbcIndex + i) & 3] = loaded;

            if (axis == 0x0 || (axis == 0x4 && yStepsIndex))
                _fbcIndex = (_fbcIndex + 1) & 3;
        }

        // ── DRAW (chapter 5) ──

        /// <summary>
        /// Read DRAWSTATUS, and draw the loaded object if it has no exception (5.1).
        /// </summary>
        private uint FbcDrawStatusReadAndDraw()
        {
            int[] x = _fbcX;
            int[] y = _fbcY;
            bool aligned = FbcIsAlignedRectangle();

            uint polygon = (_fbcRasterOp >> ROP_POLYGON_SHIFT) & 3;
            if (polygon != ROP_POLYGON_OVERLAPPING && polygon != ROP_POLYGON_NONOVERLAPPING)
                throw new NotSupportedException("CG6 FBC: DRAW with RASTEROP polygon select " + polygon + " (never set, or illegal).");

            int minX = Math.Min(Math.Min(x[0], x[1]), Math.Min(x[2], x[3]));
            int maxX = Math.Max(Math.Max(x[0], x[1]), Math.Max(x[2], x[3]));
            int minY = Math.Min(Math.Min(y[0], y[1]), Math.Min(y[2], y[3]));
            int maxY = Math.Max(Math.Max(y[0], y[1]), Math.Max(y[2], y[3]));
            // Overlapping polygons include their bounding lines; nonoverlapping ones leave out
            // the right-most pixels and the bottom line (5.2).
            if (polygon == ROP_POLYGON_NONOVERLAPPING)
            {
                maxX--;
                maxY--;
            }

            uint status = 0;
            bool empty = maxX < minX || maxY < minY;
            // The clip window edges are taken as inclusive: chapter 4 is missing, but the
            // PROM sets CLIPMAX to 1151,899 (0x47F,0x383) for its 1152x900 screen, which only
            // works if the last column and line are inside.
            bool hidden = empty || maxX < _fbcClipMinX || minX > _fbcClipMaxX || maxY < _fbcClipMinY || minY > _fbcClipMaxY;
            bool visible = !hidden && minX >= _fbcClipMinX && maxX <= _fbcClipMaxX && minY >= _fbcClipMinY && maxY <= _fbcClipMaxY;
            // Only looked at for rectangles: how the hardware tells that a slanted object covers the
            // whole window is not in the scan.
            bool surrounds = aligned && !hidden && minX <= _fbcClipMinX && maxX >= _fbcClipMaxX && minY <= _fbcClipMinY && maxY >= _fbcClipMaxY;
            if (hidden) status |= ST_DRAW_HIDDEN;
            else if (visible) status |= ST_DRAW_VISIBLE;
            else status |= ST_DRAW_INTERSECT;

            bool hardware = hidden || surrounds || FbcIsDrawnByHardware();
            status |= hardware ? ST_DRAW_HARDWARE : ST_DRAW_SOFTWARE;

            if (_fbcMiscMode == MODE_HRMONO) status |= ST_HRMONO;
            bool unsupported = ((_fbcRasterOp >> ROP_UNSUPPORTED_SHIFT) & 3) == ROP_ATTR_UNSUPPORTED;
            if (unsupported) status |= ST_UNSUPPORTED_ATTR;
            status |= _fbcAccStatus | FbcTecStatus();

            // DRAW_EXCEPTION: DRAW_SOFTWARE, FULL, TEC_EXCEPTION, UNSUPPORTED_ATTR,
            // ACC_OVERFLOW or TEC_INTERSECT. FULL is always 0 here.
            if (!hardware || unsupported || (status & (ST_ACC_OVERFLOW | ST_TEC_EXCEPTION | ST_TEC_INTERSECT)) != 0)
                status |= ST_EXCEPTION;

            if ((status & ST_EXCEPTION) == 0 && !hidden)
            {
                if (aligned) FbcFillRectangle(minX, minY, maxX, maxY);
                else FbcFillPolygon(minY, maxY, polygon == ROP_POLYGON_OVERLAPPING);
            }
            return status;
        }

        /// <summary>
        /// Whether the four vertices form an aligned rectangle, in either vertex order. The IRECT
        /// order (Table 3-1) gives Y0=Y1, X1=X2, Y2=Y3, X3=X0.
        /// </summary>
        private bool FbcIsAlignedRectangle()
        {
            int[] x = _fbcX;
            int[] y = _fbcY;
            return (y[0] == y[1] && x[1] == x[2] && y[2] == y[3] && x[3] == x[0])
                || (x[0] == x[1] && y[1] == y[2] && x[2] == x[3] && y[3] == y[0]);
        }

        /// <summary>
        /// Rule C of DRAW_HARDWARE (5.1): two active edges, and every vertex between -2**14 and
        /// 2**14-1.
        /// </summary>
        /// <remarks>
        /// Two active edges: going round the object, Y turns twice at most, so every line of the
        /// screen crosses two edges.
        /// Assumption: rule C4 also wants the vertices inside the "test window" unless the object is
        /// an aligned rectangle, and that window is in chapter 4, missing from the scan. It is taken
        /// to hold every vertex in range. It only decides who draws: a driver that is told
        /// DRAW_SOFTWARE has to put the same object on the screen itself.
        /// </remarks>
        private bool FbcIsDrawnByHardware()
        {
            int turns = 0;
            int direction = 0;
            int first = 0;
            for (int i = 0; i < 4; i++)
            {
                if (_fbcX[i] < FBC_VERTEX_MIN || _fbcX[i] > FBC_VERTEX_MAX || _fbcY[i] < FBC_VERTEX_MIN || _fbcY[i] > FBC_VERTEX_MAX)
                    return false;
                int step = Math.Sign(_fbcY[(i + 1) & 3] - _fbcY[i]);
                if (step == 0) continue;
                if (direction == 0) first = step;
                else if (step != direction) turns++;
                direction = step;
            }
            if (direction != first) turns++;
            return turns <= 2;
        }

        // ── BLIT (chapter 6) ──

        /// <summary>
        /// Read BLITSTATUS, and copy the source rectangle to the destination if there is no
        /// exception (6.1).
        /// </summary>
        /// <returns>
        /// BLITSTATUS (Figure 6-1). The copy is done when the read ends, so FULL and BUSY are 0;
        /// the DRAW bits read 0 (see <see cref="FbcStatusRead"/>).
        /// </returns>
        /// <remarks>
        /// Vertex 0 and 1 are the upper left and lower right corners of the source, 2 and 3 those
        /// of the destination (Table 6-1). MISC BLIT_SRC_CHK says whether the source counts:
        /// included, a source partly outside the clip window is left to the software (rule C1);
        /// excluded, only the destination is clipped.
        /// </remarks>
        private uint FbcBlitStatusReadAndBlit()
        {
            uint source = FbcWindowBits(_fbcX[0], _fbcY[0], _fbcX[1], _fbcY[1]);
            uint destination = FbcWindowBits(_fbcX[2], _fbcY[2], _fbcX[3], _fbcY[3]);

            bool inRange = true;
            for (int i = 0; i < 4; i++)
            {
                if (_fbcX[i] < FBC_VERTEX_MIN || _fbcX[i] > FBC_VERTEX_MAX || _fbcY[i] < FBC_VERTEX_MIN || _fbcY[i] > FBC_VERTEX_MAX)
                    inRange = false;
            }

            // Rules A to D of 6.1. A hidden destination, or a hidden source that counts, is done
            // by the hardware by drawing nothing.
            bool included = _fbcMiscBlitSrcChk == BLIT_SRC_INCLUDE;
            bool nothingToDraw = destination == WINDOW_HIDDEN || (included && source == WINDOW_HIDDEN);
            bool hardware = nothingToDraw
                         || (included && source == WINDOW_VISIBLE && inRange)
                         || (_fbcMiscBlitSrcChk == BLIT_SRC_EXCLUDE && inRange);

            uint status = FbcStatusRead()
                        | (source << ST_BLIT_SRC_SHIFT)
                        | (destination << ST_BLIT_DST_SHIFT)
                        | (hardware ? ST_BLIT_HARDWARE : ST_BLIT_SOFTWARE);
            // BLIT_EXCEPTION: BLIT_SOFTWARE, FULL, UNSUPPORTED_ATTR, ACC_OVERFLOW or HRMONO.
            if ((status & (ST_BLIT_SOFTWARE | ST_UNSUPPORTED_ATTR | ST_ACC_OVERFLOW | ST_HRMONO)) != 0)
                return status | ST_EXCEPTION;

            if (!nothingToDraw)
                FbcCopyRectangle();
            return status;
        }

        /// <summary>
        /// Compare a rectangle with the clip window.
        /// </summary>
        /// <returns>
        /// One of WINDOW_HIDDEN, WINDOW_INTERSECT and WINDOW_VISIBLE.
        /// </returns>
        private uint FbcWindowBits(int left, int top, int right, int bottom)
        {
            if (right < left || bottom < top
                || right < _fbcClipMinX || left > _fbcClipMaxX || bottom < _fbcClipMinY || top > _fbcClipMaxY)
                return WINDOW_HIDDEN;
            if (left >= _fbcClipMinX && right <= _fbcClipMaxX && top >= _fbcClipMinY && bottom <= _fbcClipMaxY)
                return WINDOW_VISIBLE;
            return WINDOW_INTERSECT;
        }

        /// <summary>
        /// Combine the source rectangle of a BLIT with the destination rectangle.
        /// </summary>
        /// <remarks>
        /// "The source and destination can overlap in any direction" (chapter 6), so the copy runs
        /// from the side that is written first without destroying source pixels still to be read.
        /// A source pixel outside the video memory changes nothing: the manual does not say what is
        /// read there.
        /// </remarks>
        private void FbcCopyRectangle()
        {
            FbcPrepareRender();

            int stepX = _fbcX[2] - _fbcX[0];
            int stepY = _fbcY[2] - _fbcY[0];
            int left = Math.Max(_fbcX[2], Math.Max(_fbcClipMinX, Math.Max(0, stepX)));
            int right = Math.Min(_fbcX[3], Math.Min(_fbcClipMaxX, SCREEN_W - 1 + Math.Min(0, stepX)));
            int top = Math.Max(_fbcY[2], Math.Max(_fbcClipMinY, Math.Max(0, stepY)));
            int bottom = Math.Min(_fbcY[3], Math.Min(_fbcClipMaxY, _memoryLines - 1 + Math.Min(0, stepY)));
            int width = right - left + 1;
            int height = bottom - top + 1;
            bool fromBelow = stepY > 0;
            bool fromRight = stepX > 0;
            for (int line = 0; line < height; line++)
            {
                int py = fromBelow ? bottom - line : top + line;
                for (int column = 0; column < width; column++)
                {
                    int px = fromRight ? right - column : left + column;
                    FbcPlot(px, py, _vram.ReadDirect((uint)((py - stepY) * SCREEN_W + (px - stepX))));
                }
            }
        }

        /// <summary>
        /// Fill an aligned rectangle, corners inclusive, with the pattern as source.
        /// </summary>
        private void FbcFillRectangle(int minX, int minY, int maxX, int maxY)
        {
            uint patternSelect = FbcPrepareDraw();
            int y0 = Math.Max(minY, Math.Max(_fbcClipMinY, 0));
            int y1 = Math.Min(maxY, Math.Min(_fbcClipMaxY, _memoryLines - 1));
            for (int py = y0; py <= y1; py++)
                FbcFillSpan(minX, maxX, py, patternSelect);
        }

        /// <summary>
        /// Draw the point, line, triangle or quadrilateral in the four vertices (5.2).
        /// </summary>
        /// <param name="minY">
        /// The top line of the object.
        /// </param>
        /// <param name="maxY">
        /// The last line to draw; for a nonoverlapping object the one above its bottom line.
        /// </param>
        /// <param name="overlapping">
        /// True with the bounding lines, false without.
        /// </param>
        /// <remarks>
        /// Each line of the screen crosses two edges, so what is drawn on it is one run of pixels.
        /// Overlapping: from the first to the last pixel that the bounding lines have there.
        /// Nonoverlapping: from the left edge to the right one, without the right-most pixel and
        /// without the bottom line, so a point or a line draws nothing. An edge between two pixels is
        /// taken to the nearest one, as 5.2 says for "the edge of a polygon or a line"; the figures
        /// 5-3 and 5-5 only have edges on whole pixels.
        /// </remarks>
        private void FbcFillPolygon(int minY, int maxY, bool overlapping)
        {
            uint patternSelect = FbcPrepareDraw();
            int y0 = Math.Max(minY, Math.Max(_fbcClipMinY, 0));
            int y1 = Math.Min(maxY, Math.Min(_fbcClipMaxY, _memoryLines - 1));
            for (int py = y0; py <= y1; py++)
            {
                int left = int.MaxValue;
                int right = int.MinValue;
                for (int i = 0; i < 4; i++)
                {
                    int next = (i + 1) & 3;
                    if (overlapping) FbcAddLinePixels(_fbcX[i], _fbcY[i], _fbcX[next], _fbcY[next], py, ref left, ref right);
                    else FbcAddEdge(_fbcX[i], _fbcY[i], _fbcX[next], _fbcY[next], py, ref left, ref right);
                }
                FbcFillSpan(left, overlapping ? right : right - 1, py, patternSelect);
            }
        }

        /// <summary>
        /// Widen a run by the pixels a balanced line has on one line of the screen.
        /// </summary>
        /// <remarks>
        /// A line that is wider than high has one pixel in every column, at the nearest Y; any other
        /// line has one pixel on every line, at the nearest X. Half way goes to the right or down
        /// (5.2). So the same pixels come out whichever end is given first.
        /// </remarks>
        private static void FbcAddLinePixels(int xa, int ya, int xb, int yb, int py, ref int left, ref int right)
        {
            long width = Math.Abs((long)xb - xa);
            long height = Math.Abs((long)yb - ya);
            if (width <= height)
            {
                if (py < Math.Min(ya, yb) || py > Math.Max(ya, yb)) return;
                int px = height == 0 ? xa : FbcNearestX(xa, ya, xb, yb, py);
                left = Math.Min(left, px);
                right = Math.Max(right, px);
                return;
            }

            if (xa > xb)
            {
                (xa, xb) = (xb, xa);
                (ya, yb) = (yb, ya);
            }
            // Column xa + c has the pixel at floor(ya + c * (yb - ya) / width + 1/2). These are the
            // first and the last column where that is py.
            long first = 0;
            long last = width;
            long low = (2 * width * ((long)py - ya)) - width;
            long high = low + (2 * width);
            if (yb > ya)
            {
                first = FloorDivide(low + (2 * height) - 1, 2 * height);
                last = FloorDivide(high + (2 * height) - 1, 2 * height) - 1;
            }
            else if (yb < ya)
            {
                first = FloorDivide(-high, 2 * height) + 1;
                last = FloorDivide(-low, 2 * height);
            }
            else if (py != ya)
            {
                return;
            }
            first = Math.Max(first, 0);
            last = Math.Min(last, width);
            if (first > last) return;
            left = Math.Min(left, xa + (int)first);
            right = Math.Max(right, xa + (int)last);
        }

        /// <summary>
        /// Widen a run to an edge that crosses a line of the screen. The lower end of an edge
        /// belongs to the edge below it, so a line at a vertex is counted once.
        /// </summary>
        private static void FbcAddEdge(int xa, int ya, int xb, int yb, int py, ref int left, ref int right)
        {
            if (py < Math.Min(ya, yb) || py >= Math.Max(ya, yb)) return;
            int px = FbcNearestX(xa, ya, xb, yb, py);
            left = Math.Min(left, px);
            right = Math.Max(right, px);
        }

        // The pixel nearest to a line that is not horizontal, at one Y; half way goes to the right.
        private static int FbcNearestX(int xa, int ya, int xb, int yb, int py)
        {
            if (ya > yb)
            {
                (xa, xb) = (xb, xa);
                (ya, yb) = (yb, ya);
            }
            long height = (long)yb - ya;
            return xa + (int)FloorDivide((2 * ((long)xb - xa) * ((long)py - ya)) + height, 2 * height);
        }

        // Division that rounds down, also below zero. The divisor is above zero.
        private static long FloorDivide(long value, long divisor)
        {
            long result = value / divisor;
            return (value % divisor) < 0 ? result - 1 : result;
        }

        // Prepares a DRAW and gives where its source comes from (RASTEROP pattern select).
        private uint FbcPrepareDraw()
        {
            FbcPrepareRender();
            uint patternSelect = (_fbcRasterOp >> ROP_PATTERN_SHIFT) & 3;
            if (patternSelect == 0)
                throw new NotSupportedException("CG6 FBC: DRAW with RASTEROP pattern select never set.");
            return patternSelect;
        }

        // Draws one run of pixels, ends included, with the pattern as source.
        private void FbcFillSpan(int left, int right, int py, uint patternSelect)
        {
            int x0 = Math.Max(left, Math.Max(_fbcClipMinX, 0));
            int x1 = Math.Min(right, Math.Min(_fbcClipMaxX, SCREEN_W - 1));
            for (int px = x0; px <= x1; px++)
            {
                // COLOR1 and COLOR8 both expand the one-plane pattern across all eight
                // planes for DRAW (Figure 10-1).
                bool bit = patternSelect == ROP_SELECT_ONES
                        || (patternSelect == ROP_SELECT_REGISTER && FbcPatternBit(px, py));
                FbcPlot(px, py, bit ? (byte)0xFF : (byte)0x00);
            }
        }

        /// <summary>
        /// The PATTERN source bit for one pixel (9.5, Figures 9-8 and 9-9).
        /// </summary>
        private bool FbcPatternBit(int px, int py)
        {
            int alignX = (int)((_fbcPattAlign >> 16) & 0xF);
            int alignY = (int)(_fbcPattAlign & 0xF);
            int row = (py - alignY) & 15;
            int col = (px - alignX) & 15;
            uint word = _fbcPattern[row >> 1];
            bool i386 = (_fhcConfig & CONFIG_CPU_MASK) == CONFIG_CPU_80386;
            uint half;
            if (i386) half = (row & 1) == 0 ? word & 0xFFFF : word >> 16;
            else half = (row & 1) == 0 ? word >> 16 : word & 0xFFFF;
            int bit = i386 ? col : 15 - col;
            return ((half >> bit) & 1) != 0;
        }

        // ── FONT (chapter 7) ──

        /// <summary>
        /// Write FONT: put one line of source pixels from X0 to X1 (inclusive) at Y0.
        /// </summary>
        /// <remarks>
        /// After the write X0 and X1 move by AUTOINCX and Y0 by AUTOINCY. Section 3.4, which
        /// would say so, is missing from the scan; this is what both worked examples in 7.2
        /// need (a character drawn line by line with AUTOINCX=0, and an image four pixels at
        /// a time with AUTOINCX=4 and X1=X0+3).
        /// </remarks>
        private void FbcFontWrite(uint value)
        {
            FbcPrepareRender();

            int width = _fbcX[1] - _fbcX[0] + 1;
            bool i386 = (_fhcConfig & CONFIG_CPU_MASK) == CONFIG_CPU_80386;
            if (_fbcMiscMode == MODE_COLOR1)
            {
                // "should not be greater than 31": X1-X0 at most 31, so 32 pixels.
                if (width > 32)
                    throw new NotSupportedException("CG6 FBC: FONT with X1-X0 = " + (width - 1) + " in COLOR1 mode; the manual allows at most 31.");
                for (int i = 0; i < width; i++)
                {
                    // Figure 7-3 (68020/SPARC): bit 31 is pixel X0. Figure 7-4 (80386): bit 0.
                    int bit = i386 ? i : 31 - i;
                    byte source = ((value >> bit) & 1) != 0 ? (byte)0xFF : (byte)0x00;
                    FbcPlot(_fbcX[0] + i, _fbcY[0], source);
                }
            }
            else
            {
                // COLOR8 (FbcPrepareRender has refused HRMONO): one byte per pixel.
                if (width > 4)
                    throw new NotSupportedException("CG6 FBC: FONT with X1-X0 = " + (width - 1) + " in COLOR8 mode; the manual allows at most 3.");
                for (int i = 0; i < width; i++)
                {
                    // Figure 7-7 (68020/SPARC): bits 31-24 are pixel X0. Figure 7-8: bits 7-0.
                    int shift = i386 ? i * 8 : 24 - i * 8;
                    FbcPlot(_fbcX[0] + i, _fbcY[0], (byte)(value >> shift));
                }
            }

            _fbcX[0] += _fbcAutoIncX;
            _fbcX[1] += _fbcAutoIncX;
            _fbcY[0] += _fbcAutoIncY;
        }

        // ── Rendering (chapter 9) ──

        /// <summary>
        /// Check the modes a render needs and build the per-plane rasterop tables.
        /// </summary>
        /// <remarks>
        /// For each plane p the rasterop comes from RASTEROP by FCOLOR[p] and BCOLOR[p]
        /// (Figure 9-4), and is a four-bit truth table over source s and destination d where
        /// bit (2s + d) is the result (SOURCE = 1100, DESTIN = 1010, Figure 9-2). The four
        /// masks hold, for every plane at once, the result for each s,d pair.
        /// </remarks>
        private void FbcPrepareRender()
        {
            if (_fbcMiscMode == MODE_HRMONO)
                throw new NotSupportedException("CG6 FBC: HRMONO mode is not modelled.");
            if (_fbcMiscMode == 0)
                throw new NotSupportedException("CG6 FBC: render with the MISC mode never set.");
            if (_fbcMiscRender == RENDER_PICK)
                throw new NotSupportedException("CG6 FBC: PICK mode is not modelled (the pick window is in chapter 4, missing from the scan).");
            if (_fbcMiscRender != RENDER_RENDER)
                throw new NotSupportedException("CG6 FBC: render with the MISC render/pick select never set, or illegal.");
            if ((_fbcRasterOp & ROP_LINEAR) != 0)
                throw new NotSupportedException("CG6 FBC: LINEAR rasterops are not modelled.");

            byte m00 = 0, m01 = 0, m10 = 0, m11 = 0;
            for (int plane = 0; plane < 8; plane++)
            {
                uint index = (((_fbcFColor >> plane) & 1) << 1) | ((_fbcBColor >> plane) & 1);
                uint rop = (_fbcRasterOp >> (int)(index * 4)) & 0xF;
                byte planeBit = (byte)(1 << plane);
                if ((rop & 0x1) != 0) m00 |= planeBit;
                if ((rop & 0x2) != 0) m01 |= planeBit;
                if ((rop & 0x4) != 0) m10 |= planeBit;
                if ((rop & 0x8) != 0) m11 |= planeBit;
            }
            _fbcRopS0D0 = m00;
            _fbcRopS0D1 = m01;
            _fbcRopS1D0 = m10;
            _fbcRopS1D1 = m11;

            uint planeSelect = (_fbcRasterOp >> ROP_PLANEMASK_SHIFT) & 3;
            if (planeSelect == 0)
                throw new NotSupportedException("CG6 FBC: render with the RASTEROP plane mask select never set.");
            _fbcPlaneMaskNow = planeSelect == ROP_SELECT_ZEROS ? (byte)0
                             : planeSelect == ROP_SELECT_ONES ? (byte)0xFF
                             : (byte)_fbcPlaneMask;

            _fbcPixelMaskSelectNow = (_fbcRasterOp >> ROP_PIXELMASK_SHIFT) & 3;
            if (_fbcPixelMaskSelectNow == 0)
                throw new NotSupportedException("CG6 FBC: render with the RASTEROP pixel mask select never set.");

            if (_fbcMiscBuf0Write != BUF_WRITE_ENABLE && _fbcMiscBuf0Write != BUF_WRITE_DISABLE)
                throw new NotSupportedException("CG6 FBC: render with the MISC buffer 0 write enable never set, or illegal.");
        }

        /// <summary>
        /// Combine one source pixel with the frame buffer, through the clip window, the
        /// pixel mask, the rasterop and the plane mask.
        /// </summary>
        /// <param name="px">
        /// Pixel X.
        /// </param>
        /// <param name="py">
        /// Pixel Y.
        /// </param>
        /// <param name="source">
        /// The source for all eight planes, one bit per plane.
        /// </param>
        /// <remarks>
        /// Only buffer 0 exists, so a buffer 1 write has nowhere to go. Pixels outside the video
        /// memory are dropped too; the manual does not say where the address hardware would put them.
        /// </remarks>
        private void FbcPlot(int px, int py, byte source)
        {
            if (px < _fbcClipMinX || px > _fbcClipMaxX || py < _fbcClipMinY || py > _fbcClipMaxY) return;
            if ((uint)px >= SCREEN_W || (uint)py >= (uint)_memoryLines) return;
            if (_fbcMiscBuf0Write != BUF_WRITE_ENABLE) return;

            if (_fbcPixelMaskSelectNow == ROP_SELECT_ZEROS) return;
            if (_fbcPixelMaskSelectNow == ROP_SELECT_REGISTER)
            {
                // Figure 9-6 (68020/SPARC): bit 31 is x%32 == 0. Figure 9-7 (80386): bit 0.
                int col = px & 31;
                bool i386 = (_fhcConfig & CONFIG_CPU_MASK) == CONFIG_CPU_80386;
                int bit = i386 ? col : 31 - col;
                if (((_fbcPixelMask >> bit) & 1) == 0) return;
            }

            uint address = (uint)(py * SCREEN_W + px);
            byte d = _vram.ReadDirect(address);
            byte s = source;
            int result = (_fbcRopS1D1 & s & d)
                       | (_fbcRopS1D0 & s & ~d)
                       | (_fbcRopS0D1 & ~s & d)
                       | (_fbcRopS0D0 & ~s & ~d);
            byte pm = _fbcPlaneMaskNow;
            _vram.WriteDirect(address, (byte)((result & pm) | (d & ~pm)));
        }

        /// <summary>
        /// Clear the FBC to its power-on state.
        /// </summary>
        /// <remarks>
        /// The manual does not give power-on values; everything starts at zero, which leaves
        /// every select field at "ignore" until a program sets it, and a render before that
        /// throws.
        /// </remarks>
        private void ResetFbc()
        {
            Array.Clear(_fbcX);
            Array.Clear(_fbcY);
            Array.Clear(_fbcZ);
            Array.Clear(_fbcPattern);
            _fbcIndex = 0;
            _fbcAccStatus = 0;
            _fbcRasterOffX = 0;
            _fbcRasterOffY = 0;
            _fbcAutoIncX = 0;
            _fbcAutoIncY = 0;
            _fbcClipMinX = 0;
            _fbcClipMinY = 0;
            _fbcClipMaxX = 0;
            _fbcClipMaxY = 0;
            _fbcFColor = 0;
            _fbcBColor = 0;
            _fbcRasterOp = 0;
            _fbcPlaneMask = 0;
            _fbcPixelMask = 0;
            _fbcPattAlign = 0;
            _fbcMiscBlitSrcChk = 0;
            _fbcMiscMode = 0;
            _fbcMiscRender = 0;
            // Buffer 0 takes writes after reset. The FBC Reference Manual v3.0 (Jan 1988, Figure 10-2)
            // gives no reset value for any MISC field. Two shipping Sun card PROMs show the answer:
            // the TurboGX+ FCode (Sun 501-2253, "init-blit-reg") and the SPARCstation IPX on-board GX
            // FCode both write MISC only as 0x00229540, which leaves Buffer 0 Write Enable at 00
            // (ignore), and both then draw their console with FBC rectangles. So on that hardware
            // buffer 0 is written without the field ever being set. The shipping PROMs are taken as
            // the hardware's answer, as for the Sun-4c SER register. The LSI L64845 SGX manual (1992,
            // WE[1:0]) adds that the buffer write enables only reach the VRAM on double-buffered
            // boards. The other MISC fields stay at 00 until a document or a shipping PROM says more.
            _fbcMiscBuf0Write = BUF_WRITE_ENABLE;
            _fbcMiscBuf1Write = 0;
            _fbcMiscBufRead = 0;
            _fbcMiscBufDisplay = 0;
            _fbcVblankOccured = false;
            _fbcReadLatchReg = uint.MaxValue;
            _fbcWriteLatchReg = uint.MaxValue;
        }

        // ════════════════════════════════════════════════════════════════
        //  TEC — Transform Engine Chip (see SunGxTec)
        // ════════════════════════════════════════════════════════════════

        private byte ReadTec(uint tecOff)
        {
            return ReadBE32(_tec.Read(tecOff & ~3u), tecOff & 3);
        }

        private void WriteTec(uint tecOff, byte value)
        {
            // An X coordinate and a command start a calculation, so the register is written once, with
            // the last byte of the word.
            _tecWriteLatch = WriteBE32(_tecWriteLatch, tecOff & 3, value);
            if ((tecOff & 3) == 3) _tec.Write(tecOff & ~3u, _tecWriteLatch);
        }

        // ════════════════════════════════════════════════════════════════
        //  Bt458 RAMDAC
        // ════════════════════════════════════════════════════════════════
        //
        // Same Brooktree Bt458 as CG4 Type B (see SunCgFour.cs).
        // Register layout from cg6reg.h (struct cg6_cmap):
        //   +0x00: addr (address register)
        //   +0x04: cmap (color map data)
        //   +0x08: ctrl (control register)
        //   +0x0C: omap (overlay map data)
        //
        // CG6 accesses via 32-bit writes with data in MSB (bits 31:24).
        // But we handle byte-level access here — the machine bus adapter
        // will do the byte selection. For 32-bit access, byte 0 (big-endian)
        // contains the data value.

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
        public byte PeekIndirectRegister(int channel, int registerIndex) => _btCtrlRegs[registerIndex & 0x0F];

        private byte ReadBt458(uint cmapOff, bool peek)
        {
            uint reg = cmapOff & 0x0F;
            switch (reg)
            {
                case 0x00:
                    return _btAddr;
                case 0x04:
                {
                    byte val;
                    if (_btCmapComponent == 0) val = _cmapR[_btAddr];
                    else if (_btCmapComponent == 1) val = _cmapG[_btAddr];
                    else val = _cmapB[_btAddr];
                    if (peek) return val;
                    _btCmapComponent = (_btCmapComponent + 1) % 3;
                    if (_btCmapComponent == 0) _btAddr++;
                    return val;
                }
                case 0x08:
                    return _btCtrlRegs[_btAddr & 0x0F];
                case 0x0C:
                {
                    int oIdx = _btAddr & 3;
                    byte val;
                    if (_btOmapComponent == 0) val = _omapR[oIdx];
                    else if (_btOmapComponent == 1) val = _omapG[oIdx];
                    else val = _omapB[oIdx];
                    if (peek) return val;
                    _btOmapComponent = (_btOmapComponent + 1) % 3;
                    if (_btOmapComponent == 0) _btAddr++;
                    return val;
                }
            }
            return 0;
        }

        private void WriteBt458(uint cmapOff, byte value)
        {
            uint reg = cmapOff & 0x0F;
            switch (reg)
            {
                case 0x00:
                    _btAddr = value;
                    _btCmapComponent = 0;
                    _btOmapComponent = 0;
                    break;
                case 0x04:
                    if (_btCmapComponent == 0) _cmapR[_btAddr] = value;
                    else if (_btCmapComponent == 1) _cmapG[_btAddr] = value;
                    else _cmapB[_btAddr] = value;
                    _btCmapComponent = (_btCmapComponent + 1) % 3;
                    if (_btCmapComponent == 0) _btAddr++;
                    break;
                case 0x08:
                    _btCtrlRegs[_btAddr & 0x0F] = value;
                    break;
                case 0x0C:
                {
                    int oIdx = _btAddr & 3;
                    if (_btOmapComponent == 0) _omapR[oIdx] = value;
                    else if (_btOmapComponent == 1) _omapG[oIdx] = value;
                    else _omapB[oIdx] = value;
                    _btOmapComponent = (_btOmapComponent + 1) % 3;
                    if (_btOmapComponent == 0) _btAddr++;
                    break;
                }
            }
        }

        // ════════════════════════════════════════════════════════════════
        //  Big-endian byte helpers
        // ════════════════════════════════════════════════════════════════

        /// <summary>Read a byte from a 32-bit big-endian register value.</summary>
        /// <param name="regValue">The 32-bit register value.</param>
        /// <param name="byteOffset">Byte offset 0 (MSB) through 3 (LSB).</param>
        /// <returns>The byte at <paramref name="byteOffset"/> within <paramref name="regValue"/>.</returns>
        private static byte ReadBE32(uint regValue, uint byteOffset)
        {
            int shift = (int)(3 - byteOffset) * 8;
            return (byte)((regValue >> shift) & 0xFF);
        }

        /// <summary>Write a byte into a 32-bit big-endian register value, returning the updated value.</summary>
        /// <param name="regValue">The current 32-bit register value.</param>
        /// <param name="byteOffset">Byte offset 0 (MSB) through 3 (LSB).</param>
        /// <param name="value">The byte to write.</param>
        /// <returns>The updated 32-bit register value.</returns>
        private static uint WriteBE32(uint regValue, uint byteOffset, byte value)
        {
            int shift = (int)(3 - byteOffset) * 8;
            uint mask = 0xFFu << shift;
            return (regValue & ~mask) | ((uint)value << shift);
        }

        // ════════════════════════════════════════════════════════════════
        //  Nested IMemoryDevice — Path C compose pattern
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// 1 MB color VRAM, exposed as a separate <see cref="IMemoryDevice"/>
        /// so the machine installs it at the VRAM physical base address.
        /// </summary>
        // A part of the memory map, not one chip: no maker, part number or year is stated.
        // 1 MB at offset 0x800000 of the card: SunOS sundev/cg6reg.h 1.10 (90/07/19), CG6_ADDR_COLOR and CG6_FB_SZ, in the copy
        // of the file that Sun sent to the news group comp.sys.sun in February 1991 ("cg6reg.h missing from SunOS 4.1.1").
        [Chip(0,
            Name = "cgsix video memory",
            Description = "The 1 MB colour video memory of the cgsix frame buffer.")]
        private sealed class CgSixVram : IMemoryDevice, IMovableDevice
        {
            public event AddressesChangedHandler? AddressesChanged;

            private readonly byte[] _bytes;
            private readonly string _name;
            private uint _startAddress;

            internal CgSixVram(uint size, string name)
            {
                _bytes = new byte[size];
                _name = name;
            }

            public void SetBaseAddress(uint baseAddress)
            {
                _startAddress = baseAddress;
                AddressesChanged?.Invoke();
            }

            public string Name { get => _name; set { /* read-only */ } }
            public string ChipType => "CGSIX_VRAM";
            public bool IsEnabled { get; set; } = true;

            public uint StartAddress => _startAddress;
            public uint EndAddress => _startAddress + (uint)_bytes.Length - 1;
            public uint Size => (uint)_bytes.Length;

            public bool IsMappedAddress(uint address)
                => address >= _startAddress && address < _startAddress + (uint)_bytes.Length;

            public ushort MemoryType { get; set; }

            public byte ReadByte(uint address)
            {
                uint offset = address - _startAddress;
                return offset < (uint)_bytes.Length ? _bytes[offset] : (byte)0;
            }

            /// <inheritdoc/>
            /// <remarks>
            /// A read of this part changes nothing, so the debug read gives what the real read gives.
            /// </remarks>
            public byte PeekByte(uint address) => ReadByte(address);

            public void WriteByte(uint address, byte value)
            {
                uint offset = address - _startAddress;
                if (offset < (uint)_bytes.Length)
                    _bytes[offset] = value;
            }

            public void Reset() => Array.Clear(_bytes);

            internal byte ReadDirect(uint offset)
                => offset < (uint)_bytes.Length ? _bytes[offset] : (byte)0;

            internal void WriteDirect(uint offset, byte value)
            {
                if (offset < (uint)_bytes.Length) _bytes[offset] = value;
            }
        }

        // ────────────────────────────────────────────────────────────────
        // Known limitations / legacy preservation notes:
        //
        // - The FBC is modelled from Sun's FBC Reference Manual v3.0 (see the
        //   FBC section for what is and is not). It replaced a storage-only
        //   stub whose status reads were always 0; the Sun-3 v3.0.1 PROM
        //   draws its console through the FBC, so with the stub its screen
        //   stayed empty.
        //
        // - The Bt458 control-register array (`_btCtrlRegs[16]`) is
        //   indexed by `_btAddr & 0x0F` rather than the full 8-bit
        //   address — this matches the legacy chip exactly and reflects
        //   the Bt458's 16-register internal control bank.
        //
        // - THC HCMISC revision bits (19:16) are read-only at value 4
        //   (matching board 501-2325). Writes to those bits are dropped
        //   so SunOS cgsix_thc_init reads back the same revision it
        //   wrote.
        //
        // - The Bt458 `_btOmapComponent` / `_btAddr` coupling re-uses
        //   the same address pointer as the main colormap (legacy
        //   behaviour) — toggling between cmap and omap writes without
        //   an intervening address-pointer reset interleaves their
        //   effects. Preserved verbatim.
        //
        // - cpuType=1 (MC68020) is the Sun-3x/80 default; cpuType=0
        //   (SPARC) is used on SBus variants. The FHC bits 10:9 encode
        //   this and SunOS uses it to switch between byte-swap modes.
        //
        // - The 1 MB color VRAM is a Path C separate IMemoryDevice
        //   property; the legacy chip mapped it as part of its single
        //   contiguous region. The observable bus layout is preserved
        //   when the machine installs both surfaces at the canonical
        //   absolute addresses.
        // ────────────────────────────────────────────────────────────────
    }
}
