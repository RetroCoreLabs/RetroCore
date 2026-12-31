//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Sun bwtwo monochrome framebuffer — all variants.
//
// Reference: TME tme-0.8/machine/sun/sun-bwtwo.c
// See also: docs\Sun_Framebuffers.md
//
// Five hardware variants, one class with a type parameter (same pattern as TME):
//
//   Multibus (1)    — Sun-2/120. CSR at offset 0x81800. FB at 0x00000.
//   OldOnboard (2)  — Sun-3 Carrera. CSR at offset 0x20000. FB at 0x00000.
//   Onboard (3)     — Some Sun-2/3. No CSR. FB at 0x00000.
//   P4 (4)          — Sun-3/50, Sun-3/60. P4 reg at 0x00000. FB at 0x100000.
//   SBus (5)        — Sun-4c. S4-Video registers at 0x400000. FB at 0x800000.
//
// The SCC (keyboard/mouse) is NOT part of the bwtwo. On Sun-2 it was
// physically on the same PCB but logically a separate device on the bus.
// TME models them as separate elements (sun2/bwtwo + sun2/zs at 0x780000).
//
// Display options per machine (bwtwo variants):
//   ┌──────────────────────┬──────────────────────────────────────────────┬─────────┐
//   │       Machine        │                Valid Displays                │ Default │
//   ├──────────────────────┼──────────────────────────────────────────────┼─────────┤
//   │ Sun-2/120 (Multibus) │ bwtwo (Multibus) at obmem 0x700000          │ bwtwo   │
//   │ Sun-2/50 (VME)       │ bwtwo (Multibus) at obmem 0x000000          │ bwtwo   │
//   │ Sun-3/50             │ bwtwo (P4) at obmem 0xFF000000              │ bwtwo   │
//   │ Sun-3/60             │ bwtwo (P4) at obmem 0xFF000000              │ bwtwo   │
//   │ Sun-3/75,140,150,160 │ bwtwo (OldOnboard) at obmem 0xFF000000     │ bwtwo   │
//   │ Sun-3/260,280        │ bwtwo (OldOnboard) at obmem 0xFF000000     │ bwtwo   │
//   │ Sun-4/60,75 (SBus)   │ bwtwo (SBus) in SBus slot                  │ opt.    │
//   └──────────────────────┴──────────────────────────────────────────────┴─────────┘
//
// Memory layout per variant:
//   Multibus:    FB at base+0x00000 (128KB), CSR at base+0x81800 (16-bit)
//   OldOnboard:  FB at base+0x00000 (128KB), CSR at base+0x20000 (16-bit)
//   Onboard:     FB at base+0x00000 (128KB), no CSR
//   P4:          P4 reg at base+0x00000 (32-bit), FB at base+0x100000 (128KB)
//   SBus:        S4-Video regs at base+0x400000 (32 bytes), FB at base+0x800000 (128KB).
//                Source: the FCode driver of the "SUNW,501-1561" bwtwo that the boot PROM of
//                the SPARCstation IPC carries (PROM offset 0x1C5C). It maps those two, reads the
//                monitor sense at register 0x11 and writes registers 0x10 and 0x14-0x1F: the
//                S4-Video chip's registers (SunS4Video).
//
// ──────────────────────────────────────────────────────────────────────
// Port note (2026-05): lifted from Emulated.HW/Sun/Display/SunBwTwo.cs
// using the "Path C compose pattern" per
// retrocore-machine-integration §"Layer 7 — Multi-window chip composition".
//
// Legacy class inherited DisplayChipBase which is single-contiguous-region
// (extends MemoryBase). Sun bwtwo has a SMALL register window (4 bytes for
// P4, 256 bytes for CSR mirror) at one base address and a 128 KB VRAM
// window at a different base address — non-contiguous. Path C splits the
// chip into THREE IMemoryDevice surfaces:
//
//   SunBwTwo            ← CSR/P4 register window (this class itself)
//   SunBwTwo.Vram       ← 128 KB framebuffer RAM
//   SunBwTwo.MonitorSense ← 4-byte monitor sense register (P4 variant only)
//
// Machine installs all three independently via MachineBuilder.Memory().
// Plus RegisterScheduledChip for the 66 Hz VSYNC tick.

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Sun bwtwo monochrome framebuffer (1-bit per pixel, 1152x900 @ 66 Hz).
    /// Supports five hardware variants via <see cref="BwTwoType"/>.
    ///
    /// <para><b>Path C composition.</b> This class is the CSR / P4 register
    /// window. <see cref="Vram"/> exposes the 128 KB framebuffer as a
    /// separate <see cref="IMemoryDevice"/>; <see cref="MonitorSense"/>
    /// exposes the P4 monitor-sense byte (P4 variant only). The machine
    /// installs all three independently via <c>MachineBuilder.Memory()
    /// .AttachMemoryDevice(...)</c> at the variant-specific bus addresses.</para>
    ///
    /// <para><b>Scheduling.</b> Register at the framebuffer's VSYNC rate
    /// (66 Hz, set via <c>[Chip(66)]</c> below). One <see cref="Tick"/>
    /// call = one emulated frame: <see cref="HasNewFrame"/> goes true,
    /// <see cref="OnVsync"/> fires, and an interrupt is raised on
    /// variants whose CSR / P4 has interrupt-enable set. The framebuffer
    /// is rendered lazily inside <see cref="GetDisplayBuffer"/>, NOT
    /// inside <see cref="Tick"/>, so a UI loop that polls
    /// <see cref="HasNewFrame"/> at sub-frame intervals incurs no
    /// rendering work between frames.</para>
    ///
    /// <para><b>Generic UI integration.</b> The UI loop reads
    /// <see cref="Capabilities"/> once to learn dimensions / scale /
    /// refresh, then on each redraw cycle:
    /// <list type="number">
    ///   <item><description>Poll <see cref="HasNewFrame"/> — clears on read.</description></item>
    ///   <item><description>If true, call <see cref="GetDisplayBuffer"/> (or <see cref="IDisplayChip.GetDisplayBufferSpan"/>) and blit the returned ARGB pixels.</description></item>
    ///   <item><description>If false, skip the redraw.</description></item>
    /// </list>
    /// No machine-specific knowledge required. The same pattern works for
    /// MacVDC, Apple II video, terminal displays, and every future Sun
    /// framebuffer that follows this Path C compose shape.</para>
    ///
    /// <para><b>HSYNC.</b> Legacy bwtwo never emitted horizontal sync
    /// events because no software (OS, application, or test fixture)
    /// polls them — Sun framebuffers are address-based DMA, not raster
    /// chips. <see cref="OnHsync"/> is declared for uniform-interface
    /// reasons but never fires. Don't subscribe to it.</para>
    /// </summary>
    // NOTE on chip browser metadata (retrocore-chip-cli-decoration):
    // One [ChipRegisterMap] for each board variant. What the register window holds
    // depends on the board variant picked in the constructor: a 32-bit P4
    // register (4 bytes) on P4 boards, a 16-bit CSR mirrored across 256
    // bytes on Multibus / OldOnboard boards, nothing at all on Onboard
    // boards, and the S4-Video registers on SBus boards.
    // An attribute is fixed per class, so HasRegisterRegion picks the table of
    // the variant at hand. A raw `chip.read BWTWO <offset>` works and
    // is side-effect free (ReadByte changes no state). On the Sun-3/60 the
    // P4 window is not installed on the bus at all (see Sun3Machine), but
    // chip.read still reaches the chip directly.
    [Chip(66,                                      // 66 Hz refresh — MachineBuilder auto-schedules at this frequency
        Name = "BWTWO",
        Manufacturer = "Sun Microsystems",
        Description = "Monochrome Frame Buffer, 1-bit per pixel, 1152x900 @ 66 Hz",
        PartNumber = "501-1102",
        Year = 1983)]
    [ChipRegisterMap(typeof(SunP4Register), RegionName = P4Region, RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipRegisterMap(typeof(SunBwTwoCsrRegister), RegionName = CsrRegion, RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipRegisterMap(typeof(SunS4VideoRegister), RegionName = SbusRegion)]
    public sealed class SunBwTwo : ChipBase, IDisplayChip, IMemoryDevice, IRegisterRegionFilter
    {
        /// <summary>Hardware variant per TME <c>sun-bwtwo.c</c> lines 48-53.</summary>
        public enum BwTwoType
        {
            /// <summary>Sun-2/120: CSR at offset 0x81800, framebuffer at 0x00000.</summary>
            Multibus = 1,
            /// <summary>Sun-3 Carrera (3/75/140/150/160/260/280): CSR at offset 0x20000, framebuffer at 0x00000.</summary>
            OldOnboard = 2,
            /// <summary>Some Sun-2/3 variants: no CSR window, framebuffer at 0x00000.</summary>
            Onboard = 3,
            /// <summary>Sun-3/50 + 3/60: 32-bit P4 register at offset 0x300000, framebuffer at 0x00000.</summary>
            P4 = 4,
            /// <summary>Sun-4 / Ultra-1 (future): S4 registers + Bt458 RAMDAC, framebuffer at 0x800000.</summary>
            SBus = 5,
        }

        // ── Names of the register maps ──
        private const string P4Region = "P4 card";
        private const string CsrRegion = "Multibus or on-board";
        private const string SbusRegion = "SBus card";

        // ── P4 register type IDs (from TME sun-fb.h) ──
        // TME: P4_ID_MASK = 0xF0000000. ID is in bits 31:28.
        // TME_SUNFB_P4_ID_BWTWO = 0x00000000 (bwtwo type ID is 0).

        /// <summary>P4-bus type identifier for the bwtwo framebuffer (bits 31:28 of the P4 register).</summary>
        public const uint P4_ID_BWTWO = 0x00000000;
        /// <summary>P4-bus type identifier for the cgfour color framebuffer.</summary>
        public const uint P4_ID_CGFOUR = 0x40000000;
        /// <summary>P4-bus type identifier for the cgsix accelerated framebuffer.</summary>
        public const uint P4_ID_CGSIX = 0x60000000;

        // ── P4 register bits (from TME sun-fb.h, verified against real hardware) ──
        // TME: control bits are in bits 5:0, NOT bits 23:16.
        //   bit 5 = VIDEO_ENABLE, bit 4 = SYNC_RAMDAC, bit 3 = IN_VTRACE (ro),
        //   bit 2 = INT_ACTIVE (ro), bit 1 = INT_ENABLE, bit 0 = RESET
        // Bits 31:28 = type ID, bits 27:24 = size/resolution:
        //   size 0x0 = 1600x1280, 0x1 = 1152x900, 0x2 = 1024x1024, 0x3 = 1280x1024
        private const uint P4_VIDEO_ENABLE = 0x00000020; // bit 5
        private const uint P4_INT_ACTIVE   = 0x00000004; // bit 2 (read-only)
        private const uint P4_INT_ENABLE   = 0x00000002; // bit 1
        private const uint P4_INT_RESET    = 0x00000004; // bit 2 (write clears interrupt)
        private const uint P4_ID_MASK      = 0xF0000000; // bits 31:28 = type ID
        private const uint P4_SIZE_MASK    = 0x0F000000; // bits 27:24 = resolution
        private const uint P4_SIZE_1152x900 = 0x01000000; // size field for 1152x900
        private const uint P4_RO_MASK     = P4_ID_MASK | P4_SIZE_MASK | P4_INT_ACTIVE; // read-only bits

        // ── Monitor sense register (PA base+0x1C0000 on P4 boards) ──
        // Bit 7 = 1: standard monitor (1152x900). Bit 7 = 0: hires (1600x1280).
        private const byte MONSENSE_1152x900 = 0x80;

        // ── Multibus & OldOnboard CSR bits (TME sun-bwtwo.c — SHARED layout) ──
        // TME uses the SAME CSR bits for both Multibus and OldOnboard variants.
        private const ushort CSR_VIDEO_ENABLE = 0x8000;  // bit 15 — enable video
        private const ushort CSR_COPY_ENABLE = 0x4000;  // bit 14 — enable copy mode
        private const ushort CSR_INT_ENABLE = 0x2000;  // bit 13 — interrupt enable
        private const ushort CSR_INT_ACTIVE = 0x1000;  // bit 12 — interrupt is active (read-only)
        private const ushort CSR_JUMPER_B = 0x0800;  // bit 11 — jumper B (read-only)
        private const ushort CSR_JUMPER_A = 0x0400;  // bit 10 — jumper A (read-only)
        private const ushort CSR_JUMPER_COLOR = 0x0200;  // bit 9  — jumper color (read-only)
        private const ushort CSR_JUMPER_HIRES = 0x0100;  // bit 8  — jumper hires (read-only)
        private const ushort CSR_COPYBASE_MASK = 0x007E;  // bits 6:1 — copybase mask
        private const ushort CSR_RO_BITS = CSR_INT_ACTIVE | CSR_JUMPER_B | CSR_JUMPER_A
                                       | CSR_JUMPER_COLOR | CSR_JUMPER_HIRES;

        // ── Framebuffer + display constants ──
        private const uint FB_SIZE = 128 * 1024;   // 128 KB (1152*900/8 = 129600 bytes, rounded up)
        private const int SCREEN_W = 1152;
        private const int SCREEN_H = 900;

        // ── Window sizes per variant ──
        private const uint P4_REG_SIZE = 4;                 // 32-bit P4 register
        private const uint CSR_MIRROR_SIZE = 0x100;         // 256-byte CSR mirror window

        // What the MODE pins of the SBus board give in the status register. No source was found, and
        // the driver in the IPC's boot PROM does not use it.
        private const byte SbusMemoryType = 0;

        // ── Configuration ──
        private readonly BwTwoType _type;

        // ── Memory devices exposed for separate machine install ──
        private uint _registerBaseAddress;  // CSR/P4 register window — set via SetRegisterBaseAddress
        private readonly FramebufferRam _vram;
        private readonly MonitorSenseRegister? _monitorSense; // P4 only

        // ── Display state ──
        private readonly uint[] _displayBuffer = new uint[SCREEN_W * SCREEN_H];
        private DisplayCapabilities _capabilities;
        private DisplayStatistics _stats;
        private bool _hasNewFrame;

        // ── Chip state ──
        private bool _videoEnabled;
        private readonly SunS4Video? _s4Video;  // SBus only
        private bool _intEnabled;
        private bool _intActive;
        private uint _p4Register;               // P4 only — 32-bit P4 register
        private ushort _csrRegister;            // Multibus/OldOnboard — 16-bit CSR
        private int _fbWriteCount;              // diagnostic: total framebuffer byte writes
        private long _frameCount;               // monotonic frame counter for DisplayStatistics

        // ── Events ──
        /// <summary>IRQ line state — true = asserted, false = released.</summary>
        public delegate void BoolOutput(bool state);

        /// <summary>Raised whenever the IRQ line state changes (level-sensitive). Subscribers wire this into the machine's IRQ aggregation.</summary>
        public event BoolOutput? OnIRQ;

        /// <summary>Sync-signal callback shape — matches <c>DisplayChipBase</c>'s sync event signature for cross-chip uniformity.</summary>
        public delegate void SyncSignalHandler(bool isActive);

        /// <summary>Raised once per emulated frame (one <see cref="Tick"/> call). Machines that drive their own UI loop subscribe here; generic UIs polling <see cref="HasNewFrame"/> can ignore.</summary>
        public event SyncSignalHandler? OnVsync;

        /// <summary>Declared for uniform interface with chips that emit horizontal sync; <b>NEVER fires on Sun bwtwo</b> — Sun framebuffers are DMA-based, not raster-timed. Don't subscribe.</summary>
#pragma warning disable CS0067 // Event is intentionally never raised — present for interface uniformity, see XML doc.
        public event SyncSignalHandler? OnHsync;
#pragma warning restore CS0067

        /// <summary>
        /// Construct a bwtwo framebuffer. The machine sets the register-window
        /// base address via <see cref="SetRegisterBaseAddress"/> and the VRAM
        /// base address via <see cref="Vram"/>.<c>SetBaseAddress</c> before
        /// installing both as <see cref="IMemoryDevice"/>s on its bus.
        /// </summary>
        /// <param name="type">Hardware variant.</param>
        /// <param name="p4Id">P4 register ID value (default: P4_ID_BWTWO = 0x00000000).</param>
        /// <param name="name">Chip instance name for diagnostics.</param>
        public SunBwTwo(BwTwoType type, uint p4Id = P4_ID_BWTWO, string name = "BWTWO")
        {
            _type = type;
            Name = name;
            _vram = new FramebufferRam(FB_SIZE, $"{name}_VRAM");

            // P4 register: type ID (bits 31:28) | size (bits 27:24) | video enable (bit 5)
            // TME: initial value = ID | SIZE_1152x900 | VIDEO_ENABLE = 0x01000020
            if (type == BwTwoType.P4)
            {
                _p4Register = p4Id | P4_SIZE_1152x900 | P4_VIDEO_ENABLE;
                _videoEnabled = true; // P4 starts with video enabled
                _monitorSense = new MonitorSenseRegister($"{name}_MONSENSE");
            }

            if (type == BwTwoType.SBus)
            {
                _s4Video = new SunS4Video(SbusMemoryType);
                _s4Video.OnInterrupt += state => OnIRQ?.Invoke(state);
            }

            _capabilities = new DisplayCapabilities
            {
                Width = SCREEN_W,
                Height = SCREEN_H,
                ScaleFactor = 1,
                RefreshRate = 66.0,
                ColorDepth = 1,
                DisplayName = $"Sun BWTWO ({type})",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = "Monochrome 1152x900 @ 66 Hz",
                RenderingMode = DisplayRenderingMode.Frame,
            };
        }

        // ── Variant accessors ──────────────────────────────────────────

        /// <summary>The board type.</summary>
        public BwTwoType Type => _type;

        /// <summary>True if this is a P4 bus display (video controlled by P4 register, not System Enable).</summary>
        public bool IsP4Type => _type == BwTwoType.P4;

        /// <summary>Whether video output is currently enabled.</summary>
        public bool VideoEnabled => _videoEnabled;

        /// <summary>Total framebuffer byte writes (diagnostic).</summary>
        public int FbWriteCount => _fbWriteCount;

        // ── Path C: the 2-3 IMemoryDevice surfaces this chip exposes ───

        /// <summary>The 128 KB framebuffer RAM as a separate <see cref="IMemoryDevice"/>. Machine installs this at the framebuffer's physical base address.</summary>
        public IMemoryDevice Vram => _vram;

        /// <summary>Monitor sense register (P4 variant only — null otherwise). Machine installs at base+0x1C0000 for P4 boards.</summary>
        public IMemoryDevice? MonitorSense => _monitorSense;

        /// <summary>Set the CSR/P4 register window's base address. Machine calls this before installing the chip on its bus.</summary>
        /// <param name="csrBase">Physical address where the CSR (Multibus / OldOnboard) or P4 register (P4 variant) lives. Ignored for <see cref="BwTwoType.Onboard"/> (no register window).</param>
        public void SetRegisterBaseAddress(uint csrBase)
        {
            _registerBaseAddress = csrBase;
            OnAddressesChanged();
        }

        /// <summary>Set the VRAM window's base address. Machine calls this before installing <see cref="Vram"/> on its bus.</summary>
        /// <param name="vramBase">Physical address where the 128 KB framebuffer lives (e.g. Multibus base+0x00000, P4 base+0x100000).</param>
        public void SetVramBaseAddress(uint vramBase) => _vram.SetBaseAddress(vramBase);

        /// <summary>Set the monitor-sense register's base address (P4 variant only — no-op on other variants).</summary>
        /// <param name="senseBase">Physical address where the 4-byte monitor-sense register lives (P4 boards: base+0x1C0000).</param>
        public void SetMonitorSenseBaseAddress(uint senseBase) => _monitorSense?.SetBaseAddress(senseBase);

        // ── IMemoryDevice — register window only ───────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _registerBaseAddress;

        /// <inheritdoc/>
        public uint EndAddress => _registerBaseAddress + Size - 1;

        /// <inheritdoc/>
        public uint Size => _type switch
        {
            BwTwoType.P4 => P4_REG_SIZE,
            BwTwoType.Multibus => CSR_MIRROR_SIZE,
            BwTwoType.OldOnboard => CSR_MIRROR_SIZE,
            BwTwoType.SBus => SunS4Video.WindowSize,
            _ => 0, // Onboard has no register window
        };

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
        {
            uint sz = Size;
            return sz > 0 && address >= _registerBaseAddress && address < _registerBaseAddress + sz;
        }

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public bool HasRegisterRegion(string? regionName) => _type switch
        {
            BwTwoType.P4 => regionName == P4Region,
            BwTwoType.Multibus or BwTwoType.OldOnboard => regionName == CsrRegion,
            BwTwoType.SBus => regionName == SbusRegion,
            _ => false, // Onboard has no register window
        };

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint offset = address - _registerBaseAddress;
            switch (_type)
            {
                case BwTwoType.P4:
                    // P4 register, big-endian byte order (offset 0 = high byte).
                    if (offset < P4_REG_SIZE)
                    {
                        int shift = (int)(3 - offset) * 8;
                        return (byte)(_p4Register >> shift);
                    }
                    return 0xFF;

                case BwTwoType.OldOnboard:
                case BwTwoType.Multibus:
                    // CSR mirrors across the 256-byte page (matches reference C emulator
                    // sim68k.c cpu_read_obmem range).
                    return ((offset & 1) == 0) ? (byte)(_csrRegister >> 8) : (byte)(_csrRegister & 0xFF);

                case BwTwoType.Onboard:
                    // No CSR — register reads return open-bus.
                    return 0xFF;

                case BwTwoType.SBus:
                    // Below the registers is the place of a RAMDAC, which this board has not.
                    return offset >= SunS4Video.FirstRegister && offset < SunS4Video.WindowSize
                        ? _s4Video!.Read(offset)
                        : (byte)0xFF;

                default:
                    return 0xFF;
            }
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _registerBaseAddress;
            switch (_type)
            {
                case BwTwoType.P4:
                    if (offset < P4_REG_SIZE)
                    {
                        int shift = (int)(3 - offset) * 8;
                        uint mask = 0xFFu << shift;

                        // ID (31:28), size (27:24), and INT_ACTIVE (2) are read-only
                        uint newVal = (uint)value << shift;
                        _p4Register = (_p4Register & (P4_RO_MASK | ~mask)) | (newVal & mask & ~P4_RO_MASK);

                        _videoEnabled = (_p4Register & P4_VIDEO_ENABLE) != 0;
                        _intEnabled = (_p4Register & P4_INT_ENABLE) != 0;

                        if ((_p4Register & P4_INT_RESET) != 0)
                        {
                            _intActive = false;
                            _p4Register &= ~P4_INT_RESET;
                            EvaluateInterrupt();
                        }
                    }
                    return;

                case BwTwoType.OldOnboard:
                case BwTwoType.Multibus:
                {
                    // CSR mirrors across the 256-byte page (16-bit, big-endian, same layout
                    // for both Multibus and OldOnboard per TME).
                    ushort csrOld = _csrRegister;
                    if ((offset & 1) == 0)
                        _csrRegister = (ushort)((value << 8) | (_csrRegister & 0xFF));
                    else
                        _csrRegister = (ushort)((_csrRegister & 0xFF00) | value);

                    // Preserve read-only bits (TME: INT_ACTIVE, jumpers)
                    _csrRegister = (ushort)((_csrRegister & ~CSR_RO_BITS) | (csrOld & CSR_RO_BITS));

                    _videoEnabled = (_csrRegister & CSR_VIDEO_ENABLE) != 0;
                    _intEnabled = (_csrRegister & CSR_INT_ENABLE) != 0;

                    EvaluateInterrupt();
                    NotifyCopyModeIfChanged(csrOld);
                    return;
                }

                case BwTwoType.Onboard:
                    return; // No CSR — writes ignored.

                case BwTwoType.SBus:
                    if (offset >= SunS4Video.FirstRegister && offset < SunS4Video.WindowSize)
                    {
                        _s4Video!.Write(offset, value);
                        _videoEnabled = _s4Video.VideoEnabled;
                    }
                    return;
            }
        }

        // ── IDisplayChip ───────────────────────────────────────────────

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

        /// <summary>
        /// Span-based framebuffer accessor. Renders lazily (same as
        /// <see cref="GetDisplayBuffer"/>) and returns a stable span over the
        /// internal buffer. Generic UI loops prefer this over the array
        /// variant to avoid the array-allocation indirection.
        /// </summary>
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
        /// <remarks>Renders the 1-bit VRAM to a 32-bit ARGB buffer. Sun convention: bit=1 → black (background), bit=0 → white (foreground).</remarks>
        public uint[]? GetDisplayBuffer()
        {
            if (!_videoEnabled)
            {
                Array.Fill(_displayBuffer, 0xFF000000u); // Black
                return _displayBuffer;
            }

            const uint bgColor = 0xFF000000u; // Black (bit=1 in Sun convention)
            const uint fgColor = 0xFFFFFFFFu; // White (bit=0)
            int pixIdx = 0;
            int bytesPerLine = SCREEN_W / 8;

            for (int y = 0; y < SCREEN_H; y++)
            {
                for (int x = 0; x < bytesPerLine; x++)
                {
                    byte pixels = _vram.ReadDirect((uint)(y * bytesPerLine + x));
                    for (int bit = 7; bit >= 0; bit--)
                    {
                        _displayBuffer[pixIdx++] = ((pixels >> bit) & 1) != 0 ? bgColor : fgColor;
                    }
                }
            }
            return _displayBuffer;
        }

        // ── ChipBase ───────────────────────────────────────────────────

        /// <summary>
        /// Advance the chip by one scheduled frame. The machine registers
        /// this chip with the device scheduler at 66 Hz (read from the
        /// <c>[Chip]</c> attribute by default); each invocation
        /// corresponds to one emulated VSYNC. Sets <see cref="HasNewFrame"/>,
        /// fires <see cref="OnVsync"/>, and (when enabled) raises an IRQ.
        ///
        /// <para><b>No countdown.</b> The legacy implementation counted
        /// VSYNC_CYCLES inside <c>Clock</c> because the legacy scheduler
        /// fired every CPU cycle. The Path C scheduler fires this method
        /// at the chip's nominal frequency directly, so each call IS one
        /// frame's worth of time.</para>
        ///
        /// <para><b>No rendering here.</b> Framebuffer-to-ARGB conversion
        /// happens lazily inside <see cref="GetDisplayBuffer"/>. Hot path
        /// stays tiny: a few flag updates + one event invocation when
        /// nobody's listening.</para>
        /// </summary>
        public override void Tick()
        {
            if (!IsEnabled) return;

            _frameCount++;
            _hasNewFrame = true;
            OnVsync?.Invoke(true);
            _s4Video?.VerticalBlank();

            // VSYNC interrupt — only if the chip's interrupt-enable bit is set.
            if (_intEnabled)
            {
                _intActive = true;

                // Update status bits — CSR/P4 INT_ACTIVE goes high on VSYNC,
                // stays high until the OS handler clears it via register write.
                if (_type == BwTwoType.OldOnboard || _type == BwTwoType.Multibus)
                    _csrRegister |= CSR_INT_ACTIVE;
                else if (_type == BwTwoType.P4)
                    _p4Register |= P4_INT_ACTIVE;

                EvaluateInterrupt();
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Power-on reset: clears the frame buffer memory as well as the control state. A machine
        /// modelling its RESET line, which leaves memory alone, uses <see cref="ResetControl"/>.
        /// </remarks>
        public override void Reset()
        {
            _vram.Reset();
            ResetControl();
        }

        /// <summary>
        /// Reset the board's control state (CSR / P4 register, interrupt, frame counters) and
        /// keep the frame buffer memory, as the bus RESET line does.
        /// </summary>
        /// <remarks>
        /// The Sun-2 boot PROM shows why the memory must survive: on a reset with its warm-start
        /// pattern still in main RAM it prints "Watchdog reset!" and the monitor prompt on the
        /// line after its saved cursor position, below the text already on the screen. Clearing
        /// the frame buffer on that reset left only those two lines on an empty screen.
        /// </remarks>
        public void ResetControl()
        {
            ushort csrBeforeReset = _csrRegister;
            _csrRegister = 0;
            NotifyCopyModeIfChanged(csrBeforeReset);
            _intActive = false;
            _intEnabled = false;
            _fbWriteCount = 0;
            _frameCount = 0;
            _hasNewFrame = false;
            _s4Video?.Reset();

            if (_type == BwTwoType.P4)
            {
                // Preserve ID bits (31:28), set video enable
                _p4Register = (_p4Register & P4_ID_MASK) | P4_VIDEO_ENABLE;
                _videoEnabled = true;
            }
            else
            {
                _videoEnabled = false;
            }

            EvaluateInterrupt();
        }

        /// <summary>External hook for the machine's System Enable register (Sun-3 / Sun-2 non-P4 boards). Toggles video output without writing through CSR.</summary>
        public void SetVideoEnabled(bool enabled)
        {
            _videoEnabled = enabled;
            if (_type == BwTwoType.P4)
            {
                if (enabled)
                    _p4Register |= P4_VIDEO_ENABLE;
                else
                    _p4Register &= ~P4_VIDEO_ENABLE;
            }
        }

        /// <summary>Acknowledge a pending interrupt. Returns true when the chip had a live interrupt to clear.</summary>
        public bool InterruptAck()
        {
            if (_intActive)
            {
                _intActive = false;
                if (_type == BwTwoType.OldOnboard || _type == BwTwoType.Multibus)
                    _csrRegister &= unchecked((ushort)~CSR_INT_ACTIVE);
                EvaluateInterrupt();
                return true;
            }
            return false;
        }

        // ── Diagnostics ────────────────────────────────────────────────

        // ── Copy mode (Multibus / OldOnboard CSR bits 14 and 6:1) ──────────
        //
        // With COPY_ENABLE set the board takes every CPU write to a 128 KB block of main memory
        // and writes the same byte into the frame buffer as well, so software can keep the
        // picture in fast main memory and read it back from there. The block's base address is
        // the COPYBASE field (CSR bits 6:1) as address bits 22:17.
        //
        // Measured on the Sun-2/120 with SunOS 2.0: the kernel writes 0xC03E to this CSR (video
        // + copy, COPYBASE 0x3E = 0x3E0000), reports "mem = 3968K" (4 MB less those 128 KB) and
        // points the monitor's frame-buffer page (VA 0xEC0000) at main memory 0x3E0000. Without
        // copy mode every console line the kernel printed went into RAM and never reached the
        // screen, so the boot looked as if it stopped after the PROM's "Size:" line.

        /// <summary>Raised when copy mode is switched or its base address changes.</summary>
        /// <param name="enabled">True while copy mode is on.</param>
        /// <param name="copyBase">Physical main-memory address of the 128 KB copy block.</param>
        public delegate void CopyModeChangedHandler(bool enabled, uint copyBase);

        /// <summary>Raised when the CSR copy-enable bit or the COPYBASE field changes.</summary>
        public event CopyModeChangedHandler? CopyModeChanged;

        /// <summary>Size of the main-memory block copy mode duplicates (the whole frame buffer).</summary>
        public const uint CopyBlockSize = FB_SIZE;

        /// <summary>True while the CSR copy-enable bit is set (Multibus / OldOnboard boards only).</summary>
        public bool CopyEnabled => (_type == BwTwoType.Multibus || _type == BwTwoType.OldOnboard)
                                   && (_csrRegister & CSR_COPY_ENABLE) != 0;

        /// <summary>Main-memory address of the copy block: COPYBASE (CSR bits 6:1) as address bits 22:17.</summary>
        public uint CopyBase => (uint)(_csrRegister & CSR_COPYBASE_MASK) << 16;

        /// <summary>
        /// Duplicate one main-memory write into the frame buffer, as the board does in copy mode.
        /// The machine calls this for each CPU write that lands inside the copy block.
        /// </summary>
        /// <param name="offset">Offset of the write from <see cref="CopyBase"/>.</param>
        /// <param name="value">Byte written.</param>
        public void CopyWrite(uint offset, byte value) => _vram.WriteDirect(offset, value);

        /// <summary>Raise <see cref="CopyModeChanged"/> when the copy bits differ from <paramref name="csrOld"/>.</summary>
        /// <param name="csrOld">CSR value before the change.</param>
        private void NotifyCopyModeIfChanged(ushort csrOld)
        {
            const ushort copyBits = CSR_COPY_ENABLE | CSR_COPYBASE_MASK;
            if ((csrOld & copyBits) == (_csrRegister & copyBits)) return;
            CopyModeChanged?.Invoke(CopyEnabled, CopyBase);
        }

        /// <summary>Read raw VRAM byte (bypasses video enable, for diagnostics).</summary>
        public byte ReadVramDirect(uint offset) => _vram.ReadDirect(offset);

        /// <summary>Count non-zero bytes in VRAM (to detect if display content was written).</summary>
        public int CountNonZeroVramBytes() => _vram.CountWhere(b => b != 0);

        /// <summary>Count non-0xFF bytes in VRAM (to detect if PROM cleared the screen).</summary>
        public int CountNonFFVramBytes() => _vram.CountWhere(b => b != 0xFF);

        // ── Internal helpers ───────────────────────────────────────────

        private void EvaluateInterrupt()
        {
            bool asserted = _intEnabled && _intActive;
            OnIRQ?.Invoke(asserted);
        }

        // ════════════════════════════════════════════════════════════════
        //  Nested IMemoryDevice implementations — Path C compose pattern
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// 128 KB framebuffer RAM, exposed as a separate <see cref="IMemoryDevice"/>
        /// so the machine installs it at the VRAM physical base address
        /// (Multibus base+0x00000, P4 base+0x100000, etc.). Writes increment a
        /// counter for diagnostics. No display-side dependency — the outer
        /// chip walks this on every <see cref="GetDisplayBuffer"/>.
        /// </summary>
        private sealed class FramebufferRam : IMemoryDevice, IMovableDevice
        {
            public event AddressesChangedHandler? AddressesChanged;

            private readonly byte[] _bytes;
            private readonly string _name;
            private uint _startAddress;
            internal int WriteCount;

            internal FramebufferRam(uint size, string name)
            {
                _bytes = new byte[size];
                _name = name;
            }

            /// <summary>Set the VRAM's physical base address. Machine calls before installing on the bus.</summary>
            public void SetBaseAddress(uint baseAddress)
            {
                _startAddress = baseAddress;
                AddressesChanged?.Invoke();
            }

            public string Name { get => _name; set { /* read-only post-construction */ } }
            public string ChipType => "BWTWO_VRAM";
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
                return offset < (uint)_bytes.Length ? _bytes[offset] : (byte)0xFF;
            }

            public void WriteByte(uint address, byte value)
            {
                uint offset = address - _startAddress;
                if (offset < (uint)_bytes.Length)
                {
                    _bytes[offset] = value;
                    WriteCount++;
                }
            }

            public void Reset()
            {
                Array.Clear(_bytes);
                WriteCount = 0;
            }

            // Diagnostic helpers used by the outer chip — internal to keep
            // them off the public IMemoryDevice surface.

            internal byte ReadDirect(uint offset)
                => offset < (uint)_bytes.Length ? _bytes[offset] : (byte)0xFF;

            /// <summary>Store one byte by framebuffer offset (copy-mode duplicate of a memory write).</summary>
            /// <param name="offset">Byte offset into the framebuffer.</param>
            /// <param name="value">Byte to store.</param>
            internal void WriteDirect(uint offset, byte value)
            {
                if (offset < (uint)_bytes.Length)
                {
                    _bytes[offset] = value;
                    WriteCount++;
                }
            }

            internal int CountWhere(Func<byte, bool> predicate)
            {
                int count = 0;
                for (int i = 0; i < _bytes.Length; i++)
                {
                    if (predicate(_bytes[i])) count++;
                }
                return count;
            }
        }

        /// <summary>
        /// P4 monitor sense register — 4-byte read-only window at base+0x1C0000
        /// on P4 boards. Always returns <see cref="MONSENSE_1152x900"/> (0x80)
        /// indicating a standard 1152x900 monitor; writes ignored. Machine
        /// installs this at the P4-specific physical address.
        /// </summary>
        [ChipRegisterMap(typeof(SunP4MonitorSenseRegister))]
        private sealed class MonitorSenseRegister : IMemoryDevice, IMovableDevice
        {
            public event AddressesChangedHandler? AddressesChanged;

            private readonly string _name;
            private uint _startAddress;

            internal MonitorSenseRegister(string name) { _name = name; }

            public void SetBaseAddress(uint baseAddress)
            {
                _startAddress = baseAddress;
                AddressesChanged?.Invoke();
            }

            public string Name { get => _name; set { /* read-only post-construction */ } }
            public string ChipType => "BWTWO_MONSENSE";
            public bool IsEnabled { get; set; } = true;

            public uint StartAddress => _startAddress;
            public uint EndAddress => _startAddress + 3;
            public uint Size => 4;

            public bool IsMappedAddress(uint address)
                => address >= _startAddress && address <= _startAddress + 3;

            public ushort MemoryType { get; set; }

            public byte ReadByte(uint address) => MONSENSE_1152x900;
            public void WriteByte(uint address, byte value) { /* read-only */ }
            public void Reset() { /* no state */ }
        }
    }
}
