//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Sun CG4 Type B — 8-bit indexed color P4 framebuffer for Sun-3/60.
//
// Reference: SunOS 4.1.4 sys/sundev/cg4reg.h, sys/sundev/p4reg.h, sys/sundev/cgfour.c
//
// The CG4 is the color option for the Sun-3/60, plugging into the P4 bus connector
// in place of the monochrome bwtwo. It provides 256-color indexed display at 1152x900.
//
// There are two hardware variants:
//   Type A (AMD DAC): overlay at 0xFF000000, enable at 0xFE400000, color at 0xFE800000,
//                     colormap at OBIO 0x0E0000. Older, less common.
//   Type B (Bt458):   RAMDAC at 0xFF200000, overlay at 0xFF400000, enable at 0xFF600000,
//                     color at 0xFF800000. More common, same DAC as cgthree/cgsix.
//
// This implements Type B only. The P4 register at 0xFF300000 reports type ID 0x41
// (P4_ID_COLOR8P1 | P4_ID_1152X900) so the PROM/SunOS recognizes it as a CG4.
// The Sun-3 cg4 driver match accepts exactly P4_ID(reg) == P4_ID_COLOR8P1 (0x40),
// and the bw2 driver attaches a bwtwo to the same P4 register in "CG overlay plane"
// mode for that ID. SunOS 4.1.1 GENERIC lists both "cgfour0 at obmem 7 csr
// 0xff300000" and "bwtwo1 at obmem 7 csr 0xff300000" ("3/60 P4 color frame
// buffer overlay plane"), so a bwtwo1 on a CG4 is normal.
//
// Memory map (OBMEM, absolute addresses for Sun-3):
//   0xFF200000  Bt458 RAMDAC (addr +0, cmap +4, ctrl +8, omap +12)
//   0xFF300000  P4 register (32-bit, type ID in bits 31:24)
//   0xFF400000  Overlay plane (1-bit per pixel, 128 KB)
//   0xFF600000  Enable plane (1-bit per pixel, 128 KB)
//   0xFF800000  Color planes (8-bit per pixel, 1 MB)
//
// CRITICAL: Device base is 0xFF200000, NOT 0xFF000000. Address 0xFF000000
// must be unmapped (bus error) so bwtwoprobe's peek at that address fails.
// If 0xFF000000 responds, SunOS creates a false bwtwo0 instead of cgfour0.
//
// Display logic (how a pixel reaches the screen):
//   The board feeds the Bt458 ten bits per pixel: P[7:0] from the 8-bit color
//   planes and the two overlay-select inputs OL[1:0] from the two 1-bit planes:
//     OL0 = enable plane bit
//     OL1 = overlay plane bit
//   The Bt458 then picks the output colour by its own truth table (Bt457/Bt458
//   data sheet L45801 Rev. N, Table 1-4 "Palette and Overlay Select Truth
//   Table" and Table 2-1 "Command Registers"):
//     OL' = OL[1:0] AND command CR1:CR0 (OL1/OL0 display enable force 0)
//     OL' != 0             -> overlay colour register OL' (1..3)
//     OL' == 0, CR6 == 1   -> colour palette RAM[P[7:0] AND read mask]
//     OL' == 0, CR6 == 0   -> overlay colour register 0
//
//   The OL0 = enable / OL1 = overlay wiring is an INFERENCE, not read from a
//   CG4 schematic. It is the only wiring under which both of these known
//   programs get the picture they ask for:
//   - The Sun-3/60 v3.0.1 PROM (measured, Sun3_60_ColorDisplayTests) writes
//     command 0x73, overlay colours 0 = yellow, 1 = white, 2 = cyan,
//     3 = black, sets every enable-plane bit and draws the banner and the Sun
//     logo as overlay-plane 1 bits: black on white, the usual Sun console.
//     With OL0 = overlay / OL1 = enable the background would be cyan.
//   - Sprite's sun4 devGraphics.c (cg4 InitCmap) sets the overlay colours to
//     0 = black, 1 = blue, 2 = black, 3 = white with the comment
//     "bg: blue, fg: white", which again needs enable on OL0, overlay on OL1.
//   Not known: whether the board gates the overlay bit with the enable bit
//   (here enable = 0, overlay = 1 shows overlay colour 2, as the raw wiring
//   would).
//
// Bt458 RAMDAC register layout (from cg4reg.h struct cg4b_cmap):
//   +0x00: addr  (address register, C1C0 = 00)
//   +0x04: cmap  (colour palette RAM, C1C0 = 01: write R then G then B, auto-increment)
//   +0x08: ctrl  (control registers, C1C0 = 10: address 4 read mask,
//                 5 blink mask, 6 command, 7 test)
//   +0x0C: omap  (overlay colour registers, C1C0 = 11: address 0..3, same R/G/B cycle)
//
// ──────────────────────────────────────────────────────────────────────
// Port note (2026-05): lifted verbatim from
// Emulated.HW/Sun/Display/SunCgFour.cs using the "Path C compose pattern"
// per retrocore-machine-integration §"Layer 7 — Multi-window chip composition"
// and the CG4 address fix history documented in memory `sun3_cg4_address_fix`.
// The Bt458 control registers, the shared R/G/B counter and the per-pixel
// overlay select were added later from the data sheet; the legacy chip ignored
// the control port and chose overlay colour 0 or 1 from the overlay bit alone,
// which painted the PROM banner white on yellow.
//
// The CG4 has FIVE non-contiguous memory windows. Per Path C, the chip
// itself is the Bt458 RAMDAC + P4 register cluster (covers offsets 0x000000
// through 0x100003 with a 1 MB gap that returns open-bus). The three pixel
// planes are exposed as separate IMemoryDevice properties:
//
//   SunCgFour          ← Bt458 RAMDAC + P4 register (the chip itself)
//   SunCgFour.Overlay  ← 128 KB 1-bit overlay plane
//   SunCgFour.Enable   ← 128 KB 1-bit enable plane
//   SunCgFour.Color    ← 1 MB 8-bit color plane
//
// The machine installs all four independently via MachineBuilder.Memory().
//
// CRITICAL preservation: the legacy chip was mapped as ONE contiguous
// 0x700000-byte region starting at 0xFF200000 with INTERNAL offset
// dispatch. SunOS's cgfourprobe touches each region at its absolute
// address and bus-faults if the device does not respond. The Path C
// split here preserves the absolute physical addresses verbatim — the
// machine sets each window's base via the dedicated setter so the
// overall observable address layout matches the legacy device exactly.

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Register map of the CG4 register window (Bt458 RAMDAC ports plus the
    /// P4 register) for the Cli chip browser.
    /// </summary>
    /// <remarks>
    /// Offsets are from the window base (<c>0xFF200000</c> on the Sun-3/60).
    /// The four Bt458 ports repeat every 0x10 bytes up to 0x2000; the rows
    /// name the first copy. The palette, overlay and address ports step or
    /// reset the hidden R/G/B counter on a live read, so the chip browser
    /// peeks by default.
    /// </remarks>
    public enum SunCgFourRegister
    {
        /// <summary>
        /// Bt458 address register.
        /// </summary>
        [System.ComponentModel.Description("Bt458 address register (C1C0 = 00) -- palette / overlay / control index; a read resets the R/G/B counter")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        BtAddress = 0x00,

        /// <summary>
        /// Bt458 colour palette port.
        /// </summary>
        [System.ComponentModel.Description("Bt458 colour palette (C1C0 = 01) -- R, G, B of the addressed entry in turn; a read steps the R/G/B counter")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        BtPalette = 0x04,

        /// <summary>
        /// Bt458 control register port.
        /// </summary>
        [System.ComponentModel.Description("Bt458 control register (C1C0 = 10) -- address 4 read mask, 5 blink mask, 6 command, 7 test")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        BtControl = 0x08,

        /// <summary>
        /// Bt458 overlay colour port.
        /// </summary>
        [System.ComponentModel.Description("Bt458 overlay colours (C1C0 = 11) -- R, G, B of overlay colour 0-3 in turn; a read steps the R/G/B counter")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        BtOverlay = 0x0C,

        /// <summary>
        /// P4 register byte 0 -- board type.
        /// </summary>
        [System.ComponentModel.Description("P4 register bits 31-24 -- board type, always 0x41 (8-bit colour plus overlay, 1152x900)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        P4Type = 0x10_0000,

        /// <summary>
        /// P4 register byte 1.
        /// </summary>
        [System.ComponentModel.Description("P4 register bits 23-16 -- reads 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        P4Byte1 = 0x10_0001,

        /// <summary>
        /// P4 register byte 2.
        /// </summary>
        [System.ComponentModel.Description("P4 register bits 15-8 -- reads 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        P4Byte2 = 0x10_0002,

        /// <summary>
        /// P4 register byte 3 -- control bits.
        /// </summary>
        [System.ComponentModel.Description("P4 register bits 7-0 -- video enable, interrupt enable and the interrupt latch")]
        [ChipRegisterBits(typeof(SunCgFourP4ControlBits), Access = RegisterAccess.ReadWrite)]
        P4Control = 0x10_0003,
    }

    /// <summary>
    /// Bits of the CG4 P4 register low byte, from the <c>P4_REG_*</c>
    /// constants in <see cref="SunCgFour"/> (SunOS <c>p4reg.h</c>).
    /// </summary>
    [Flags]
    public enum SunCgFourP4ControlBits : byte
    {
        /// <summary>
        /// Bit 0 -- first half of vertical retrace.
        /// </summary>
        [System.ComponentModel.Description("FIRSTHALF: first half of vertical retrace (p4reg.h); here it reads back as written")]
        FirstHalf = 1 << 0,

        /// <summary>
        /// Bit 1 -- interrupt enable.
        /// </summary>
        [System.ComponentModel.Description("INTEN: vertical retrace interrupt enabled")]
        InterruptEnable = 1 << 1,

        /// <summary>
        /// Bit 2 -- interrupt latch (read) / interrupt clear (write).
        /// </summary>
        [System.ComponentModel.Description("INT on read: retrace interrupt latched. INTCLR on write: 1 clears the latch")]
        Interrupt = 1 << 2,

        /// <summary>
        /// Bit 5 -- video enable.
        /// </summary>
        [System.ComponentModel.Description("VIDEO: video output enabled")]
        VideoEnable = 1 << 5,
    }

    /// <summary>
    /// Sun CG4 Type B color framebuffer — 8-bit indexed, 1152x900, Bt458 RAMDAC.
    /// </summary>
    /// <remarks>
    /// Plugs into the Sun-3/60 P4 bus connector, replacing the bwtwo
    /// monochrome card. The P4 register reports type <c>0x41</c>
    /// (<c>P4_ID_COLOR8P1 | P4_ID_1152X900</c>) so PROM and SunOS recognize
    /// the card as a CG4.
    ///
    /// Path C composition. The chip itself is the Bt458 RAMDAC + P4
    /// register window. <see cref="Overlay"/>, <see cref="Enable"/> and
    /// <see cref="Color"/> expose the three pixel planes as separate
    /// <see cref="IMemoryDevice"/>s.
    ///
    /// Each pixel goes through the Bt458 select logic: the enable-plane bit
    /// drives OL0, the overlay-plane bit drives OL1 and the colour byte drives
    /// P[7:0]; see the file header for the truth table and where the wiring
    /// comes from.
    ///
    /// Reference: SunOS 4.1.4 <c>sys/sundev/cg4reg.h</c>,
    /// <c>p4reg.h</c>, <c>cgfour.c</c>; Bt457/Bt458 data sheet L45801 Rev. N.
    /// </remarks>
    [Chip(66,
        Name = "CGFOUR",
        Manufacturer = "Sun Microsystems",
        Description = "Color Frame Buffer, 8-bit indexed, 1152x900, Bt458 RAMDAC, P4 bus",
        PartNumber = "CG4B",
        Year = 1988)]
    [ChipRegisterMap(typeof(SunCgFourRegister))]
    public sealed class SunCgFour : ChipBase, IDisplayChip, IMemoryDevice
    {
        // ── P4 register bit definitions ───────────────────────────────
        // Source: SunOS sys/sundev/p4reg.h
        private const byte P4_REG_VIDEO = 0x20;       // bit 5: video enable
        private const byte P4_REG_INTEN = 0x02;       // bit 1: interrupt enable
        private const byte P4_REG_INTCLR = 0x04;      // bit 2: interrupt clear (write)
        private const byte P4_REG_INT = 0x04;         // bit 2: interrupt detect (read)
        private const byte P4_REG_FIRSTHALF = 0x01;   // bit 0: first half of vtrace

        /// <summary>P4 type byte for 8-bit color + overlay (CG4 / CG8).</summary>
        public const byte P4_ID_COLOR8P1 = 0x40;

        /// <summary>P4 resolution byte for 1152x900.</summary>
        public const byte P4_ID_1152X900 = 0x01;

        // ── Bt458 port and register numbers ───────────────────────────
        // Port = CPU offset within the 16-byte register group (C1C0 * 4).
        // Data sheet Table 1-3 "Address Register (ADDR) Operation".
        private const uint BT_PORT_ADDR = 0x00;        // C1C0 = 00
        private const uint BT_PORT_CMAP = 0x04;        // C1C0 = 01
        private const uint BT_PORT_CTRL = 0x08;        // C1C0 = 10
        private const uint BT_PORT_OMAP = 0x0C;        // C1C0 = 11
        private const byte BT_REG_READ_MASK = 0x04;
        private const byte BT_REG_BLINK_MASK = 0x05;
        private const byte BT_REG_COMMAND = 0x06;
        private const byte BT_REG_TEST = 0x07;

        // Command register bits (data sheet Table 2-1).
        private const byte BT_CR6_RAM_ENABLE = 0x40;   // OL == 00: 1 = palette RAM, 0 = overlay colour 0
        private const byte BT_CR_OL_DISPLAY = 0x03;    // CR1 = OL1 display enable, CR0 = OL0 display enable

        // ── Sizes ─────────────────────────────────────────────────────
        private const int PLANE_1BIT_SIZE = 128 * 1024;    // 1152*900/8 rounded up to 128 KB
        private const int COLOR_PLANE_SIZE = 1152 * 900;    // 1 byte per pixel
        private const int SCREEN_W = 1152;
        private const int SCREEN_H = 900;

        // ── Register-window layout (Bt458 + P4) ──
        // Bt458 occupies offset 0x000000..0x001FFF (mirrors every 0x10 bytes in legacy).
        // P4 register lives at the window's +0x100000 offset (one 8 KB page).
        // The window's effective size spans the gap so a single IMemoryDevice
        // claims both — matching legacy layout exactly. Reads/writes outside
        // the Bt458 and P4 sub-regions return open-bus / are ignored.
        private const uint REG_BT_END = 0x002000;      // exclusive
        private const uint REG_P4_START = 0x100000;
        private const uint REG_P4_END = 0x102000;      // exclusive
        private const uint REG_WINDOW_SIZE = REG_P4_END; // 0x102000

        // ── State ─────────────────────────────────────────────────────
        private uint _registerBaseAddress;
        private byte _p4RegLow;         // P4 register low byte (control bits as written, INTCLR excluded)

        // P4 interrupt: the detect latch is set at every vertical retrace and cleared by a
        // write with INTCLR set; the line to the CPU is the latch gated by INTEN. p4reg.h:
        // "P4_REG_INTCLR clear the current interrupt so that we won't get interrupt
        // immediately after we enable it", so the latch sets whether or not INTEN is on.
        private bool _intDetect;
        private bool _irqLine;

        private readonly PlaneRam _overlay;
        private readonly PlaneRam _enable;
        private readonly PlaneRam _color;
        private readonly uint[] _displayBuffer = new uint[SCREEN_W * SCREEN_H];
        private DisplayCapabilities _capabilities;
        private DisplayStatistics _stats;
        private bool _hasNewFrame;
        private long _frameCount;

        // ── Bt458 RAMDAC state ────────────────────────────────────────
        // ADDR[7:0] plus the two hidden bits that count R, G, B modulo three.
        // The data sheet (section 1.3) describes ONE such counter for both the
        // palette RAM and the overlay registers, reset by any access to the
        // address register.
        private byte _btAddr;
        private int _btRgb;
        private readonly byte[] _cmapR = new byte[256];
        private readonly byte[] _cmapG = new byte[256];
        private readonly byte[] _cmapB = new byte[256];
        private readonly byte[] _omapR = new byte[4];
        private readonly byte[] _omapG = new byte[4];
        private readonly byte[] _omapB = new byte[4];

        // Control registers. The data sheet says they are "not initialized" at
        // power-up; zero is this model's power-on value. The PROM programs all
        // four before it draws anything.
        private byte _btReadMask;
        private byte _btBlinkMask;
        private byte _btCommand;
        private byte _btTest;

        // Per-frame colour lookup built from the palette and the overlay registers.
        private readonly uint[] _paletteArgb = new uint[256];
        private readonly uint[] _overlayArgb = new uint[4];

        // ── Events ────────────────────────────────────────────────────

        /// <summary>IRQ line state — true = asserted, false = released.</summary>
        public delegate void BoolOutput(bool state);

        /// <summary>
        /// Raised whenever the IRQ line state changes (level-sensitive).
        /// </summary>
        public event BoolOutput? OnIRQ;

        /// <summary>Sync-signal callback shape — matches other Sun display chips.</summary>
        public delegate void SyncSignalHandler(bool isActive);

        /// <summary>Raised once per emulated frame (one <see cref="Tick"/> call).</summary>
        public event SyncSignalHandler? OnVsync;

        /// <summary>
        /// Construct a CG4 Type B color framebuffer. The machine sets each
        /// of the four memory windows' base addresses via the dedicated
        /// setters before installing the four <see cref="IMemoryDevice"/>s
        /// on its bus.
        /// </summary>
        /// <param name="name">Chip instance name for diagnostics.</param>
        public SunCgFour(string name = "CGFOUR")
        {
            Name = name;
            _overlay = new PlaneRam(PLANE_1BIT_SIZE, $"{name}_OVERLAY", "CGFOUR_OVERLAY");
            _enable = new PlaneRam(PLANE_1BIT_SIZE, $"{name}_ENABLE", "CGFOUR_ENABLE");
            _color = new PlaneRam(COLOR_PLANE_SIZE, $"{name}_COLOR", "CGFOUR_COLOR");
            _p4RegLow = P4_REG_VIDEO; // video enabled by default

            // Default main colormap = grayscale ramp.
            for (int i = 0; i < 256; i++)
            {
                _cmapR[i] = (byte)i;
                _cmapG[i] = (byte)i;
                _cmapB[i] = (byte)i;
            }

            // Overlay colormap defaults: 0=black, 1=white, 2/3=black.
            _omapR[0] = 0; _omapG[0] = 0; _omapB[0] = 0;
            _omapR[1] = 255; _omapG[1] = 255; _omapB[1] = 255;

            _capabilities = new DisplayCapabilities
            {
                Width = SCREEN_W,
                Height = SCREEN_H,
                ScaleFactor = 1,
                RefreshRate = 66.0,
                ColorDepth = 8,
                DisplayName = "Sun CG4 Color (P4 Bus)",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = "Color 1152x900 @ 66 Hz 8-bit indexed (CG4 Type B, Bt458)",
                RenderingMode = DisplayRenderingMode.Frame,
            };
        }

        // ── Accessors ─────────────────────────────────────────────────

        /// <summary>The overlay plane (128 KB, 1-bit per pixel).</summary>
        public IMemoryDevice Overlay => _overlay;

        /// <summary>The enable plane (128 KB, 1-bit per pixel).</summary>
        public IMemoryDevice Enable => _enable;

        /// <summary>The 8-bit color plane (1 MB, 1 byte per pixel).</summary>
        public IMemoryDevice Color => _color;

        /// <summary>The P4 control register low byte (diagnostic).</summary>
        public byte P4ControlByte => _p4RegLow;

        /// <summary>Bt458 read mask register (control address 4), for diagnostics.</summary>
        public byte Bt458ReadMask => _btReadMask;

        /// <summary>Bt458 blink mask register (control address 5), for diagnostics.</summary>
        public byte Bt458BlinkMask => _btBlinkMask;

        /// <summary>Bt458 command register (control address 6), for diagnostics.</summary>
        public byte Bt458Command => _btCommand;

        /// <summary>
        /// One Bt458 overlay colour register as 0xFFRRGGBB, for diagnostics.
        /// </summary>
        /// <param name="index">Overlay colour number, 0 to 3.</param>
        /// <returns>The colour the register holds, opaque ARGB.</returns>
        public uint GetOverlayColor(int index)
            => Argb(_omapR[index & 3], _omapG[index & 3], _omapB[index & 3]);

        /// <summary>
        /// One Bt458 colour palette RAM entry as 0xFFRRGGBB, for diagnostics.
        /// </summary>
        /// <param name="index">Palette entry, 0 to 255.</param>
        /// <returns>The colour the entry holds, opaque ARGB.</returns>
        public uint GetPaletteColor(int index)
            => Argb(_cmapR[index & 0xFF], _cmapG[index & 0xFF], _cmapB[index & 0xFF]);

        /// <summary>
        /// Set the Bt458 + P4 register-window's base address. On Sun-3 this
        /// is <c>0xFF200000</c>; on Sun-3x <c>0x50200000</c>; on Sun-4
        /// <c>0xFB200000</c>.
        /// </summary>
        /// <param name="regBase">
        /// Physical address of the Bt458 RAMDAC; the P4 register lives at
        /// <paramref name="regBase"/> + <c>0x100000</c>.
        /// </param>
        public void SetRegisterBaseAddress(uint regBase) => _registerBaseAddress = regBase;

        /// <summary>Set the overlay plane's base address (typically <c>regBase + 0x200000</c>).</summary>
        public void SetOverlayBaseAddress(uint baseAddress) => _overlay.SetBaseAddress(baseAddress);

        /// <summary>Set the enable plane's base address (typically <c>regBase + 0x400000</c>).</summary>
        public void SetEnableBaseAddress(uint baseAddress) => _enable.SetBaseAddress(baseAddress);

        /// <summary>Set the color plane's base address (typically <c>regBase + 0x600000</c>).</summary>
        public void SetColorBaseAddress(uint baseAddress) => _color.SetBaseAddress(baseAddress);

        // ── IMemoryDevice — Bt458 + P4 register window ───────────────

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
        public byte ReadByte(uint address) => Read(address, true);

        /// <inheritdoc/>
        /// <remarks>
        /// Reads of the palette and overlay ports step the R/G/B counter;
        /// a peek returns the same byte without stepping it.
        /// </remarks>
        public byte PeekByte(uint address) => Read(address, false);

        private byte Read(uint address, bool sideEffects)
        {
            uint offset = address - _registerBaseAddress;

            // Bt458 RAMDAC at +0x000000 (mirrors every 0x10 bytes per legacy)
            if (offset < REG_BT_END)
            {
                uint port = offset & 0x0F;
                switch (port)
                {
                    case BT_PORT_ADDR:
                        // Reading the address register also resets the R/G/B
                        // counter (data sheet section 1.3).
                        if (sideEffects) _btRgb = 0;
                        return _btAddr;

                    case BT_PORT_CMAP:
                        {
                            byte val = _btRgb switch
                            {
                                0 => _cmapR[_btAddr],
                                1 => _cmapG[_btAddr],
                                _ => _cmapB[_btAddr]
                            };
                            if (sideEffects) StepRgb();
                            return val;
                        }

                    case BT_PORT_CTRL:
                        // The address register does not step after control
                        // register accesses (data sheet section 1.3).
                        switch (_btAddr)
                        {
                            case BT_REG_READ_MASK: return _btReadMask;
                            case BT_REG_BLINK_MASK: return _btBlinkMask;
                            case BT_REG_COMMAND: return _btCommand;
                            // Test register: D[3:0] read back as written.
                            // D[7:4] are the live DAC inputs on the real part;
                            // not modelled, see Nuget/BUGS.md.
                            case BT_REG_TEST: return (byte)(_btTest & 0x0F);
                        }
                        // Invalid address: the data sheet says "invalid data
                        // is read" without saying what it is.
                        return 0;

                    case BT_PORT_OMAP:
                        if (_btAddr < 4)
                        {
                            byte val = _btRgb switch
                            {
                                0 => _omapR[_btAddr],
                                1 => _omapG[_btAddr],
                                _ => _omapB[_btAddr]
                            };
                            if (sideEffects) StepRgb();
                            return val;
                        }
                        return 0;
                }
                return 0;
            }

            // P4 register at +0x100000
            if (offset >= REG_P4_START && offset < REG_P4_END)
            {
                uint regOff = offset - REG_P4_START;
                if (regOff == 0)
                    return (byte)(P4_ID_COLOR8P1 | P4_ID_1152X900); // type ID byte: 0x41
                if (regOff == 3)
                {
                    // Bit 2 reads as INT, the interrupt detect latch, not the INTCLR bit
                    // that shares its position (p4reg.h).
                    byte low = (byte)(_p4RegLow & ~P4_REG_INT);
                    return _intDetect ? (byte)(low | P4_REG_INT) : low;
                }
                return 0;
            }

            return 0;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _registerBaseAddress;

            // Bt458 RAMDAC at +0x000000
            if (offset < REG_BT_END)
            {
                uint port = offset & 0x0F;
                switch (port)
                {
                    case BT_PORT_ADDR:
                        _btAddr = value;
                        _btRgb = 0;
                        break;

                    case BT_PORT_CMAP:
                        switch (_btRgb)
                        {
                            case 0: _cmapR[_btAddr] = value; break;
                            case 1: _cmapG[_btAddr] = value; break;
                            case 2: _cmapB[_btAddr] = value; break;
                        }
                        StepRgb();
                        break;

                    case BT_PORT_CTRL:
                        switch (_btAddr)
                        {
                            case BT_REG_READ_MASK: _btReadMask = value; break;
                            case BT_REG_BLINK_MASK: _btBlinkMask = value; break;
                            case BT_REG_COMMAND: _btCommand = value; break;
                            // "When writing to the register, the upper 4 bits
                            // (D[7:4]) are ignored" (data sheet section 2.4).
                            case BT_REG_TEST: _btTest = (byte)(value & 0x0F); break;
                        }
                        // Any other address: "data written to the device is
                        // ignored" (data sheet section 1.3).
                        break;

                    case BT_PORT_OMAP:
                        // Overlay colours live at addresses 0..3 only; a write
                        // with any other address is ignored. Whether the hidden
                        // R/G/B counter still steps on such a write is not in
                        // the data sheet; here it does not.
                        if (_btAddr < 4)
                        {
                            switch (_btRgb)
                            {
                                case 0: _omapR[_btAddr] = value; break;
                                case 1: _omapG[_btAddr] = value; break;
                                case 2: _omapB[_btAddr] = value; break;
                            }
                            StepRgb();
                        }
                        break;
                }
                return;
            }

            // P4 register at +0x100000
            if (offset >= REG_P4_START && offset < REG_P4_END)
            {
                uint regOff = offset - REG_P4_START;
                if (regOff == 3)
                {
                    // INTCLR is an action, not a stored bit: it clears the detect latch.
                    _p4RegLow = (byte)(value & ~P4_REG_INTCLR);
                    if ((value & P4_REG_INTCLR) != 0)
                        _intDetect = false;
                    UpdateIrqLine();
                }
                return;
            }
        }

        /// <summary>
        /// Step the hidden R/G/B counter; after blue the address register
        /// moves to the next entry. It wraps from $FF to $00 after the palette
        /// and goes from $03 to $04 after overlay colour 3 (data sheet
        /// section 1.3), which a plain 8-bit increment gives for both.
        /// </summary>
        private void StepRgb()
        {
            _btRgb++;
            if (_btRgb == 3)
            {
                _btRgb = 0;
                _btAddr++;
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
        /// Render to ARGB through the Bt458 select logic: the enable-plane bit
        /// is OL0, the overlay-plane bit is OL1, the colour byte is P[7:0].
        /// OL is masked by the command register's display enables; a non-zero
        /// result picks that overlay colour register, zero picks the palette
        /// entry P AND read mask when CR6 is set, else overlay colour 0.
        /// Blinking (blink mask, CR5:CR2) is not modelled; see Nuget/BUGS.md.
        /// </remarks>
        public uint[]? GetDisplayBuffer()
        {
            // CG4 video is controlled by the P4 register (written by PROM at PA base+0x100003).
            // Unlike bwtwo which uses the System Enable register, CG4 manages its own video state.
            // Constructor and Reset() set P4_REG_VIDEO by default; PROM confirms via P4 write.
            if ((_p4RegLow & P4_REG_VIDEO) == 0)
            {
                Array.Fill(_displayBuffer, 0xFF000000u);
                return _displayBuffer;
            }

            for (int i = 0; i < 256; i++)
            {
                _paletteArgb[i] = Argb(_cmapR[i], _cmapG[i], _cmapB[i]);
            }
            for (int i = 0; i < 4; i++)
            {
                _overlayArgb[i] = Argb(_omapR[i], _omapG[i], _omapB[i]);
            }

            int olEnable = _btCommand & BT_CR_OL_DISPLAY;
            bool ramEnable = (_btCommand & BT_CR6_RAM_ENABLE) != 0;
            byte readMask = _btReadMask;
            uint overlayZero = _overlayArgb[0];

            int pixels = SCREEN_W * SCREEN_H;
            for (int i = 0; i < pixels; i++)
            {
                int byteIdx = i >> 3;
                int bitIdx = 7 - (i & 7);

                // OL0 = enable plane, OL1 = overlay plane (see the file header).
                int ol0 = (_enable.ReadDirect((uint)byteIdx) >> bitIdx) & 1;
                int ol1 = (_overlay.ReadDirect((uint)byteIdx) >> bitIdx) & 1;
                int ol = ((ol1 << 1) | ol0) & olEnable;

                if (ol != 0)
                {
                    _displayBuffer[i] = _overlayArgb[ol];
                }
                else if (ramEnable)
                {
                    byte p = _color.ReadDirect((uint)i);
                    _displayBuffer[i] = _paletteArgb[p & readMask];
                }
                else
                {
                    _displayBuffer[i] = overlayZero;
                }
            }
            return _displayBuffer;
        }

        private static uint Argb(byte r, byte g, byte b)
            => 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;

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

            // Vertical retrace: set the detect latch; INTEN decides whether the CPU sees it.
            _intDetect = true;
            UpdateIrqLine();
        }

        /// <summary>
        /// Drive <see cref="OnIRQ"/> from the detect latch and INTEN, raising the event only when
        /// the line changes, so the machine sees the line drop on INTCLR or when INTEN goes off.
        /// </summary>
        private void UpdateIrqLine()
        {
            bool line = _intDetect && (_p4RegLow & P4_REG_INTEN) != 0;
            if (line == _irqLine) return;
            _irqLine = line;
            OnIRQ?.Invoke(line);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The Bt458 has no reset input, so its palette, overlay colours and
        /// control registers keep their contents; only the CPU-side address
        /// pointer and the board's planes and P4 control byte are reset, as
        /// before.
        /// </remarks>
        public override void Reset()
        {
            _overlay.Reset();
            _enable.Reset();
            _color.Reset();
            _p4RegLow = P4_REG_VIDEO;
            _intDetect = false;
            UpdateIrqLine();
            _btAddr = 0;
            _btRgb = 0;
            _hasNewFrame = false;
            _frameCount = 0;
        }

        // ════════════════════════════════════════════════════════════════
        //  Nested IMemoryDevice implementations — Path C compose pattern
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// A single pixel plane (overlay, enable, or color), exposed as a
        /// separate <see cref="IMemoryDevice"/> so the machine installs it
        /// at the plane's physical base address.
        /// </summary>
        private sealed class PlaneRam : IMemoryDevice
        {
            private readonly byte[] _bytes;
            private readonly string _name;
            private readonly string _chipType;
            private uint _startAddress;

            internal PlaneRam(int size, string name, string chipType)
            {
                _bytes = new byte[size];
                _name = name;
                _chipType = chipType;
            }

            internal int Length => _bytes.Length;

            public void SetBaseAddress(uint baseAddress) => _startAddress = baseAddress;

            public string Name { get => _name; set { /* read-only */ } }
            public string ChipType => _chipType;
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

            public void WriteByte(uint address, byte value)
            {
                uint offset = address - _startAddress;
                if (offset < (uint)_bytes.Length)
                    _bytes[offset] = value;
            }

            public void Reset() => Array.Clear(_bytes);

            internal byte ReadDirect(uint offset)
                => offset < (uint)_bytes.Length ? _bytes[offset] : (byte)0;
        }

        // ────────────────────────────────────────────────────────────────
        // Known limitations / legacy preservation notes:
        //
        // - Device base MUST be set to 0xFF200000 (Sun-3), 0x50200000
        //   (Sun-3x) or 0xFB200000 (Sun-4) and NOT to 0xFF000000. The
        //   absolute physical addresses of every CG4 sub-region come from
        //   SunOS cg4reg.h and are detected via peekc / peekl by the
        //   cgfourprobe driver. Memory `sun3_cg4_address_fix` documents
        //   the history of this address fix. Leaving 0xFF000000 unmapped
        //   is what causes the SunOS bwtwoprobe to fail (and the
        //   cgfourprobe to succeed) — the address dispatch lives in the
        //   MACHINE, not in this chip. This chip simply does not respond
        //   to addresses outside the four windows configured by the
        //   machine.
        //
        // - The legacy chip was mapped as a single contiguous 0x700000
        //   byte region starting at the Bt458 RAMDAC base. The Path C
        //   port splits it into four IMemoryDevice surfaces — the chip
        //   itself for Bt458 + P4 plus three pixel-plane properties.
        //   Open-bus addresses between the windows return 0 (or are
        //   simply not installed on the bus) which matches legacy
        //   behaviour where every read in the unused range fell through
        //   the offset-dispatch switch and returned 0.
        //
        // - Byte lanes: each CPU byte access at port offset 0, 4, 8 or C is
        //   one Bt458 access; the other three bytes of each 4-byte port are
        //   ignored, as in the legacy chip. The Sun-3/60 PROM uses byte
        //   accesses at those offsets (measured). A cg4 driver source says the
        //   3/60 "wants 32-bit access, packed" for the palette and Sprite's
        //   devGraphics.c says a 32-bit write to cmap/omap on the (sun4) CG4
        //   becomes four byte writes, top byte first; that path is not
        //   modelled here.
        //
        // - The default overlay colormap (entry 0 = black, 1 = white,
        //   2/3 = unset/black) and the grey palette ramp are this model's
        //   power-on contents; on the real part the RAM is not initialised.
        //   The PROM replaces both before the first user-visible frame.
        //
        // - VSYNC interrupt, per SunOS sundev/p4reg.h: every Tick (one
        //   vertical retrace) sets the INT detect latch, which reads back
        //   in P4 bit 2; a write with INTCLR (also bit 2) clears it; OnIRQ
        //   is the latch AND INTEN, raised on each change of the line.
        //   SunOS loads the colour map from this interrupt (measured: with
        //   no interrupt, sunview's colour map never reached the Bt458).
        //   VTRACE (bit 3) and FIRSTHALF (bit 0) still read back what was
        //   written, not the live retrace timing.
        // ────────────────────────────────────────────────────────────────
    }
}
