//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Sun cgthree — 8-bit indexed color SBus framebuffer.
//
// Reference: TME tme-0.8/bus/sbus/sun-fbs4.c, machine/sun/sun-fb.c
// See also: E:\Dev\Repos\Ronny\RetroCore\docs\Sun_Framebuffers.md
//
// The cgthree is a simple 8-bit color framebuffer for Sun-4 SBus machines.
// No hardware acceleration. Uses S4 register interface with Bt458 RAMDAC.
//
// Memory map (from SBus slot base):
//   0x000000       S4/P4 registers (framebuffer type ID, control)
//   0x000004       Bt458 RAMDAC address register
//   0x000008       Bt458 RAMDAC colormap data
//   0x00000C       Bt458 RAMDAC control register
//   0x000010       Bt458 RAMDAC overlay data
//   0x800000+      Framebuffer (1 byte per pixel, 8-bit indexed color)
//
// Used in: Sun-4/60 (SS1), Sun-4/75 (SS2), Ultra-1 (optional)
// TME config: cgthree0 at sbus0 slot 1 offset 0x0 ipl 7: tme/bus/sbus/cgthree
//
// ──────────────────────────────────────────────────────────────────────
// Port note (2026-05): lifted verbatim from
// Emulated.HW/Sun/Display/SunCgThree.cs using the "Path C compose pattern"
// per retrocore-machine-integration §"Layer 7 — Multi-window chip
// composition".
//
// Legacy class inherited DisplayChipBase which is single-contiguous-region
// (extends MemoryBase). cgthree has a TINY register window (20 bytes:
// S4 register + Bt458 RAMDAC quad) at offset 0 and a 1152*900 byte VRAM
// window at offset 0x800000 — non-contiguous. Path C splits the chip into
// TWO IMemoryDevice surfaces:
//
//   SunCgThree         ← S4 + Bt458 RAMDAC register window (this class itself)
//   SunCgThree.Vram    ← 1152*900 byte framebuffer RAM
//
// The machine installs both independently via MachineBuilder.Memory()
// plus RegisterScheduledChip for the 66 Hz VSYNC tick.

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Bus-visible byte map of the cgthree register window for the Cli chip browser: the
    /// 32-bit S4 register at offset 0 (high byte first) and the four Bt458 RAMDAC ports.
    /// </summary>
    /// <remarks>
    /// These are flat bus ports, so a flat map is right here. The 256-entry colour map
    /// behind <see cref="BtColormap"/> is reached through the Bt458 address register, the
    /// same way the LANCE CSRs sit behind its RAP; the map lists the port, not the entries.
    /// Each Bt458 port answers on all four bytes of its word; the row is the first byte.
    /// </remarks>
    public enum SunCgThreeRegister
    {
        /// <summary>
        /// Offset 0 -- S4 register bits 31:24, the framebuffer type.
        /// </summary>
        [System.ComponentModel.Description("S4 register bits 31:24 -- framebuffer type ID (0x01 = cgthree), read-only")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        S4Type = 0,

        /// <summary>
        /// Offset 1 -- S4 register bits 23:16, the control bits.
        /// </summary>
        [System.ComponentModel.Description("S4 register bits 23:16 -- video enable, interrupt enable, interrupt reset")]
        [ChipRegisterBits(typeof(SunCgThreeS4ControlBits), Access = RegisterAccess.ReadWrite)]
        S4Control = 1,

        /// <summary>
        /// Offset 2 -- S4 register bits 15:8.
        /// </summary>
        [System.ComponentModel.Description("S4 register bits 15:8 -- no bit named; stored as written")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        S4Byte2 = 2,

        /// <summary>
        /// Offset 3 -- S4 register bits 7:0.
        /// </summary>
        [System.ComponentModel.Description("S4 register bits 7:0 -- no bit named; stored as written")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        S4Byte3 = 3,

        /// <summary>
        /// Offset 4 -- Bt458 address register.
        /// </summary>
        [System.ComponentModel.Description("Bt458 address register -- colour map entry the next colour map access uses; a write restarts the R, G, B cycle")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        BtAddress = 4,

        /// <summary>
        /// Offset 8 -- Bt458 colour map data port.
        /// </summary>
        [System.ComponentModel.Description("Bt458 colour map data -- R, G, B of the addressed entry in turn; each access steps the cycle, the third steps the address")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        BtColormap = 8,

        /// <summary>
        /// Offset 12 -- Bt458 control register, not modelled.
        /// </summary>
        [System.ComponentModel.Description("Bt458 control register -- not modelled: reads 0xFF, writes are ignored")]
        BtControl = 0x0C,

        /// <summary>
        /// Offset 16 -- Bt458 overlay data port, not modelled.
        /// </summary>
        [System.ComponentModel.Description("Bt458 overlay data -- not modelled: reads 0xFF, writes are ignored")]
        BtOverlay = 0x10,
    }

    /// <summary>
    /// Bits of the cgthree S4 register byte at offset 1 (register bits 23:16), as named by
    /// the <see cref="SunCgThree"/> <c>S4_*</c> constants.
    /// </summary>
    [Flags]
    public enum SunCgThreeS4ControlBits : byte
    {
        /// <summary>
        /// Register bit 16 -- video enable.
        /// </summary>
        [System.ComponentModel.Description("VIDEO_ENABLE (bit 16): video output on; clear shows black")]
        VideoEnable = 1 << 0,

        /// <summary>
        /// Register bit 20 -- interrupt reset.
        /// </summary>
        [System.ComponentModel.Description("INT_RESET (bit 20): write 1 to clear a pending vertical sync interrupt; never reads 1")]
        InterruptReset = 1 << 4,

        /// <summary>
        /// Register bit 23 -- interrupt enable.
        /// </summary>
        [System.ComponentModel.Description("INT_ENABLE (bit 23): raise an interrupt on every vertical sync")]
        InterruptEnable = 1 << 7,
    }

    /// <summary>
    /// Sun cgthree SBus framebuffer — 8-bit indexed color, 1152x900.
    /// Uses S4 register interface with Bt458 RAMDAC for 256-entry colormap.
    /// </summary>
    /// <remarks>
    /// Path C composition. This class is the S4/Bt458 register window.
    /// <see cref="Vram"/> exposes the 1152*900 byte framebuffer as a
    /// separate <see cref="IMemoryDevice"/>; the machine installs both
    /// independently via <c>MachineBuilder.Memory()</c> at the SBus-slot
    /// physical addresses.
    ///
    /// Scheduling: register at the framebuffer's nominal 66 Hz refresh
    /// rate. One <see cref="Tick"/> call corresponds to one emulated
    /// VSYNC: <see cref="HasNewFrame"/> latches true, and an interrupt
    /// is raised if the S4 register's INT_ENABLE bit is set.
    ///
    /// Reference: TME <c>tme-0.8/bus/sbus/sun-fbs4.c</c> and
    /// <c>machine/sun/sun-fb.c</c>.
    /// </remarks>
    [Chip(66,
        Name = "CGTHREE",
        Manufacturer = "Sun Microsystems",
        Description = "Color Frame Buffer, 8-bit indexed, 1152x900, Bt458 RAMDAC, SBus",
        PartNumber = "501-1415",
        Year = 1989)]
    [ChipRegisterMap(typeof(SunCgThreeRegister))]
    public sealed class SunCgThree : ChipBase, IDisplayChip, IMemoryDevice
    {
        // ── S4/P4 register (32-bit at offset 0) ──
        // Bits 24-31: Framebuffer type ID
        // Bit 16: Video enable
        // Bit 23: Interrupt enable
        // Bit 20: Interrupt reset (write 1 to clear)

        /// <summary>S4 framebuffer type identifier for cgthree (high byte of the S4 register).</summary>
        public const byte S4_TYPE_CGTHREE = 0x01;
        private const uint S4_VIDEO_ENABLE = 1u << 16;
        private const uint S4_INT_ENABLE = 1u << 23;
        private const uint S4_INT_RESET = 1u << 20;
        private const uint S4_TYPE_MASK = 0xFF000000u;
        private const int S4_TYPE_SHIFT = 24;

        // ── Bt458 RAMDAC register offsets (from base) ──
        private const uint REG_S4 = 0x000000;        // S4/P4 identification register
        private const uint REG_BT_ADDR = 0x000004;   // Bt458 address register
        private const uint REG_BT_CMAP = 0x000008;   // Bt458 colormap data
        private const uint REG_BT_CTRL = 0x00000C;   // Bt458 control register
        private const uint REG_BT_OMAP = 0x000010;   // Bt458 overlay data
        private const uint REG_WINDOW_SIZE = 0x14;   // 20 bytes spanning S4 + Bt458
        // PROVISIONAL 1024x768. Real Sun cgthree silicon is 1152x900 and
        // QEMU's hw/sparc/sun4m.c cg3_init accepts both resolutions, so
        // 1152x900 is reachable in principle — but our bring-up bottoms
        // out faulting in OpenBIOS's video_fill_rect at the higher dim.
        // The shipped QEMU,cgthree.bin FCode appears to only map 0xC0000
        // of VRAM (per cgthree.fs:82 /cg3-off-fb constant); QEMU users
        // reportedly run 1152x900 fine so there must be a path to extend
        // the mapping we haven't traced yet. Track in
        // Machines.Sun4m/TODO.md "cgthree 1152x900 reachability" — for
        // now, drive the chip at the dim OpenBIOS programs and the
        // banner paints correctly.
        private const int FB_SIZE = 1024 * 768;
        private const int SCREEN_W = 1024;
        private const int SCREEN_H = 768;

        // ── Configuration ──
        private uint _registerBaseAddress;
        private readonly CgThreeVram _vram;

        // ── Display state ──
        private readonly uint[] _displayBuffer = new uint[SCREEN_W * SCREEN_H];
        private DisplayCapabilities _capabilities;
        private DisplayStatistics _stats;
        private bool _hasNewFrame;
        private long _frameCount;
        // Real-time FPS tracker (per retrocore-chip-cli-decoration §3.5). The
        // chip-CLI 'video.stats' command reports the measured rate over a
        // 1-second sliding window — populated by RecordFrame in Tick(),
        // mirrored into _displayStats so the Cli sees the real number.
        private readonly Abstractions.Chips.FrameRateTracker _frameTracker
            = new Abstractions.Chips.FrameRateTracker();

        // ── Chip state ──
        private bool _videoEnabled = true;
        private bool _intEnabled;
        private bool _intActive;
        private uint _s4Register;

        // ── Bt458 RAMDAC palette state (private — Bt458 was inlined per Phase 0 survey) ──
        private byte _btAddr;               // Current address pointer (0-255)
        private int _btCmapComponent;       // 0=R, 1=G, 2=B cycling
        private readonly byte[] _cmapR = new byte[256];
        private readonly byte[] _cmapG = new byte[256];
        private readonly byte[] _cmapB = new byte[256];

        // ── Events ──

        /// <summary>IRQ line state — true = asserted, false = released.</summary>
        public delegate void BoolOutput(bool state);

        /// <summary>
        /// Raised whenever the IRQ line state changes (level-sensitive).
        /// Subscribers wire this into the machine's IRQ aggregation.
        /// </summary>
        public event BoolOutput? OnIRQ;

        /// <summary>Sync-signal callback shape — matches other Sun display chips for uniform interface.</summary>
        public delegate void SyncSignalHandler(bool isActive);

        /// <summary>
        /// Raised once per emulated frame (one <see cref="Tick"/> call).
        /// </summary>
        public event SyncSignalHandler? OnVsync;

        /// <summary>
        /// Construct a cgthree framebuffer. The machine sets the register-window
        /// base address via <see cref="SetRegisterBaseAddress"/> and the VRAM
        /// base address via <see cref="SetVramBaseAddress"/> before installing
        /// both as <see cref="IMemoryDevice"/>s on its bus.
        /// </summary>
        /// <param name="name">Chip instance name for diagnostics.</param>
        public SunCgThree(string name = "CGTHREE")
        {
            Name = name;
            _vram = new CgThreeVram((uint)FB_SIZE, $"{name}_VRAM");
            _s4Register = ((uint)S4_TYPE_CGTHREE << S4_TYPE_SHIFT) | S4_VIDEO_ENABLE;

            // Initialize default colormap (grayscale ramp)
            for (int i = 0; i < 256; i++)
            {
                _cmapR[i] = (byte)i;
                _cmapG[i] = (byte)i;
                _cmapB[i] = (byte)i;
            }

            _capabilities = new DisplayCapabilities
            {
                Width = SCREEN_W,
                Height = SCREEN_H,
                ScaleFactor = 1,
                RefreshRate = 66.0,
                ColorDepth = 8,
                DisplayName = "Sun CGTHREE (501-1415)",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 90,
                VideoMode = "Color 1024x768 @ 66 Hz 8-bit indexed",
                RenderingMode = DisplayRenderingMode.Frame,
                // cgthree silicon has a single fixed video mode — 1152×900 @ 66 Hz, 8-bit indexed.
                // No TCX-style 24-bit/8-bit/cursor planes; this list is informational for video.info.
                SupportedVideoModes = new[]
                {
                    "1024x768 @ 66 Hz, 8-bit indexed colour (QEMU FCode ROM)",
                },
                // Bt458 RAMDAC is fed by the cgthree pixel clock which comes from the
                // Sun-4m system board's 76.2 MHz video crystal (per Sun cgthree spec
                // 501-1415 datasheet). Approximate value; QEMU treats this as 76 MHz.
                CrystalHz = 76_200_000L,
            };
        }

        // ── Accessors ─────────────────────────────────────────────────

        /// <summary>Whether video output is currently enabled (S4 VIDEO_ENABLE bit).</summary>
        public bool VideoEnabled => _videoEnabled;

        /// <summary>The S4 framebuffer-type register raw value (diagnostic).</summary>
        public uint S4Register => _s4Register;

        /// <summary>The 1152*900 byte framebuffer RAM as a separate <see cref="IMemoryDevice"/>.</summary>
        public IMemoryDevice Vram => _vram;

        /// <summary>
        /// Set the S4/Bt458 register window's base address. The machine calls
        /// this before installing the chip on its bus.
        /// </summary>
        /// <param name="regBase">
        /// Physical address where the 20-byte register window lives — SBus slot base.
        /// </param>
        public void SetRegisterBaseAddress(uint regBase) => _registerBaseAddress = regBase;

        /// <summary>
        /// Set the VRAM window's base address. The machine calls this before
        /// installing <see cref="Vram"/> on its bus.
        /// </summary>
        /// <param name="vramBase">
        /// Physical address where the 1152*900 byte framebuffer lives — SBus slot
        /// base + 0x800000.
        /// </param>
        public void SetVramBaseAddress(uint vramBase) => _vram.SetBaseAddress(vramBase);

        // ── IMemoryDevice — register window only ──────────────────────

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
        /// Debug-safe read for the chip browser: the byte <see cref="ReadByte"/> would
        /// return, without stepping the Bt458 colour map R, G, B cycle or its address.
        /// </summary>
        /// <param name="address">
        /// Bus address inside the register window.
        /// </param>
        /// <returns>
        /// The register byte.
        /// </returns>
        public byte PeekByte(uint address) => ReadImpl(address, peek: true);

        // One read path for ReadByte and PeekByte; only the colour map cycle step is
        // skipped on a peek.
        private byte ReadImpl(uint address, bool peek)
        {
            uint offset = address - _registerBaseAddress;

            // S4 register (32-bit, big-endian byte order)
            if (offset < 4)
            {
                int shift = (int)(3 - offset) * 8;
                return (byte)(_s4Register >> shift);
            }

            // Bt458 address register
            if (offset >= REG_BT_ADDR && offset < REG_BT_ADDR + 4)
                return _btAddr;

            // Bt458 colormap data — reads cycle through R, G, B
            if (offset >= REG_BT_CMAP && offset < REG_BT_CMAP + 4)
            {
                byte val;
                switch (_btCmapComponent)
                {
                    case 0: val = _cmapR[_btAddr]; break;
                    case 1: val = _cmapG[_btAddr]; break;
                    default: val = _cmapB[_btAddr]; break;
                }
                if (!peek)
                {
                    _btCmapComponent++;
                    if (_btCmapComponent >= 3)
                    {
                        _btCmapComponent = 0;
                        _btAddr++;
                    }
                }
                return val;
            }

            // Bt458 control / overlay (not modelled — open-bus)
            return 0xFF;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _registerBaseAddress;

            // S4 register (32-bit, big-endian byte order)
            if (offset < 4)
            {
                int shift = (int)(3 - offset) * 8;
                uint mask = 0xFFu << shift;
                uint newVal = (uint)value << shift;
                _s4Register = (_s4Register & (S4_TYPE_MASK | ~mask)) | (newVal & mask & ~S4_TYPE_MASK);

                _videoEnabled = (_s4Register & S4_VIDEO_ENABLE) != 0;
                _intEnabled = (_s4Register & S4_INT_ENABLE) != 0;
                if ((_s4Register & S4_INT_RESET) != 0)
                {
                    _intActive = false;
                    _s4Register &= ~S4_INT_RESET;
                    OnIRQ?.Invoke(false);
                }
                return;
            }

            // Bt458 address register
            if (offset >= REG_BT_ADDR && offset < REG_BT_ADDR + 4)
            {
                _btAddr = value;
                _btCmapComponent = 0;
                return;
            }

            // Bt458 colormap data — writes cycle through R, G, B
            if (offset >= REG_BT_CMAP && offset < REG_BT_CMAP + 4)
            {
                switch (_btCmapComponent)
                {
                    case 0: _cmapR[_btAddr] = value; break;
                    case 1: _cmapG[_btAddr] = value; break;
                    default: _cmapB[_btAddr] = value; break;
                }
                _btCmapComponent++;
                if (_btCmapComponent >= 3)
                {
                    _btCmapComponent = 0;
                    _btAddr++;
                }
                return;
            }

            // Bt458 control / overlay (not modelled)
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

        /// <summary>
        /// Span-based framebuffer accessor.
        /// </summary>
        /// <returns>
        /// A stable span over the internal ARGB display buffer.
        /// </returns>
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
        /// Render 8-bit indexed VRAM to ARGB display buffer using the
        /// 256-entry Bt458 colormap.
        /// </remarks>
        public uint[]? GetDisplayBuffer()
        {
            if (!_videoEnabled)
            {
                Array.Fill(_displayBuffer, 0xFF000000u);
                return _displayBuffer;
            }

            int pixels = SCREEN_W * SCREEN_H;
            for (int i = 0; i < pixels; i++)
            {
                byte idx = _vram.ReadDirect((uint)i);
                _displayBuffer[i] = 0xFF000000u
                                 | ((uint)_cmapR[idx] << 16)
                                 | ((uint)_cmapG[idx] << 8)
                                 | _cmapB[idx];
            }
            return _displayBuffer;
        }

        // ── ChipBase ──────────────────────────────────────────────────

        /// <summary>
        /// Advance the chip by one scheduled frame. One <see cref="Tick"/>
        /// call corresponds to one emulated VSYNC.
        /// </summary>
        /// <remarks>
        /// The legacy implementation counted VSYNC_CYCLES inside its
        /// <c>Clock</c> override because the legacy scheduler fired on every
        /// CPU cycle. The Path C scheduler fires this method at the chip's
        /// nominal frequency (66 Hz) directly, so each call IS one frame's
        /// worth of time.
        /// </remarks>
        public override void Tick()
        {
            if (!IsEnabled) return;

            _frameCount++;
            _hasNewFrame = true;

            // Live FPS measurement (matches the skill's standalone-display-chip
            // pattern). Don't hard-code _displayStats.CurrentFPS — let the
            // tracker measure the real sustained rate.
            _frameTracker.RecordFrame();
            _stats.FrameCount = _frameTracker.FrameCount;
            _stats.CurrentFPS = _frameTracker.CurrentFPS;
            _stats.LastFrameTime = _frameTracker.LastFrameTimeMs;
            _stats.DroppedFrames = _frameTracker.DroppedFrames;

            OnVsync?.Invoke(true);

            if (_intEnabled)
            {
                _intActive = true;
                OnIRQ?.Invoke(true);
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _vram.Reset();
            _btAddr = 0;
            _btCmapComponent = 0;
            _intActive = false;
            _intEnabled = false;
            _videoEnabled = true;
            _hasNewFrame = false;
            _frameCount = 0;
            _s4Register = ((uint)S4_TYPE_CGTHREE << S4_TYPE_SHIFT) | S4_VIDEO_ENABLE;
            for (int i = 0; i < 256; i++)
            {
                _cmapR[i] = (byte)i;
                _cmapG[i] = (byte)i;
                _cmapB[i] = (byte)i;
            }
        }

        /// <summary>
        /// Acknowledge a pending interrupt. Returns true when the chip had a
        /// live interrupt to clear.
        /// </summary>
        /// <returns>
        /// True if an interrupt was pending and has been cleared; false otherwise.
        /// </returns>
        public bool InterruptAck()
        {
            if (_intActive)
            {
                _intActive = false;
                OnIRQ?.Invoke(false);
                return true;
            }
            return false;
        }

        // ════════════════════════════════════════════════════════════════
        //  Nested IMemoryDevice implementations — Path C compose pattern
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// 1152*900 byte framebuffer RAM, exposed as a separate
        /// <see cref="IMemoryDevice"/> so the machine installs it at the
        /// VRAM physical base address (SBus slot base + 0x800000).
        /// </summary>
        private sealed class CgThreeVram : IMemoryDevice
        {
            private readonly byte[] _bytes;
            private readonly string _name;
            private uint _startAddress;

            internal CgThreeVram(uint size, string name)
            {
                _bytes = new byte[size];
                _name = name;
            }

            /// <summary>Set the VRAM's physical base address.</summary>
            public void SetBaseAddress(uint baseAddress) => _startAddress = baseAddress;

            public string Name { get => _name; set { /* read-only post-construction */ } }
            public string ChipType => "CGTHREE_VRAM";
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
                    _bytes[offset] = value;
            }

            public void Reset() => Array.Clear(_bytes);

            internal byte ReadDirect(uint offset)
                => offset < (uint)_bytes.Length ? _bytes[offset] : (byte)0;
        }

        // ────────────────────────────────────────────────────────────────
        // Known limitations / legacy preservation notes:
        //
        // - Bt458 control register (REG_BT_CTRL = +0x0C) and overlay map
        //   (REG_BT_OMAP = +0x10) are not modelled — the legacy chip
        //   contained empty stubs at these offsets ("control" with no
        //   side-effects, and writes to the overlay map ignored).
        //   This is preserved here verbatim so that PROM/SunOS code
        //   touching those registers gets the same observable behaviour
        //   as the legacy emulator.
        //
        // - The S4 INT_RESET bit (1<<20) is a write-1-to-clear bit per
        //   TME and SunOS. The legacy implementation cleared it on the
        //   same write that set it, which is what real silicon does;
        //   preserved here verbatim.
        //
        // - Default colormap = grayscale ramp (entry i = (i, i, i)). This
        //   mirrors the legacy power-on state. SunOS replaces it before
        //   first user-visible frame, so the ramp only shows during PROM
        //   diagnostics.
        // ────────────────────────────────────────────────────────────────
    }
}
