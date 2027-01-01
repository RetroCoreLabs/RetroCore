//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/mame/apple/rbv.cpp
//   license:BSD-3-Clause, copyright-holders:R. Belmont
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Common;
using RetroCore.SystemBus.Memory;

namespace RetroCore.Chips.Apple.Video
{
    /// <summary>
    /// Active-high IRQ output delegate for the RBV master interrupt line.
    /// </summary>
    /// <param name="asserted">True when the RBV asserts the IRQ line.</param>
    public delegate void RbvInterruptChanged(bool asserted);

    /// <summary>
    /// BT478 RAMDAC registers — the RBV's first register bank. Selected at a
    /// 4-byte stride (register = offset right-shifted by 2), so values here are
    /// register indices and the map uses Stride = 4.
    /// </summary>
    public enum RbvRamdacRegister
    {
        /// <summary>Palette address register (a write sets it and starts at red; a read changes nothing).</summary>
        [System.ComponentModel.Description("Colour address; writing it starts a write of a colour at red, reading it changes nothing")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Address = 0,
        /// <summary>Palette data register — R then G then B, auto-advancing.</summary>
        [System.ComponentModel.Description("Colour data, red then green then blue; every read or write goes on to the next one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        PaletteData = 1,
        /// <summary>Pixel read mask.</summary>
        [System.ComponentModel.Description("Pixel read mask, ANDed with every pixel")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PixelMask = 2,

        /// <summary>
        /// Colour address for reading colours.
        /// </summary>
        [System.ComponentModel.Description("Colour address for reading colours; the same register as number 0 here")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AddressReadMode = 3,
    }

    /// <summary>
    /// RBV pseudo-VIA registers — the second register bank, based at offset
    /// 0x2000 (BaseOffset = 0x2000, Stride = 1). Several offsets read a
    /// different register than they write (noted per value); reads are
    /// side-effect free.
    /// </summary>
    public enum RbvPseudoViaRegister
    {
        /// <summary>Port B — bit 7 toggles the NuBus ROM overlay.</summary>
        [System.ComponentModel.Description("Data register B: cache card, bus lock, power and NuBus status; this chip model always reads 0")]
        [ChipRegisterBits(typeof(RbvPortBBits), Access = RegisterAccess.ReadWrite)]
        PortB = 0x00,
        /// <summary>Config (write) / Port A (read).</summary>
        [System.ComponentModel.Description("Expansion register, always reads 0; a write is not kept")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ConfigPortA = 0x01,
        /// <summary>Slot interrupt status (inverted: 0 = asserted).</summary>
        [System.ComponentModel.Description("Slot interrupts waiting, 0 is active; writing bit 6 takes the video interrupt away")]
        [ChipRegisterBits(typeof(RbvSlotInterruptBits), Access = RegisterAccess.ReadWrite)]
        SlotInterruptStatus = 0x02,
        /// <summary>Interrupt flag register (W1S/W1C).</summary>
        [System.ComponentModel.Description("Interrupt flags; bit 7 of a write says whether the other bits written are set or cleared")]
        [ChipRegisterBits(typeof(RbvInterruptFlagBits), Access = RegisterAccess.ReadWrite)]
        InterruptFlag = 0x03,
        /// <summary>Monitor type (read) / video config (write) — different registers at one offset.</summary>
        [System.ComponentModel.Description("Pixel depth, monitor type and video off; the monitor type cannot be written")]
        [ChipRegisterBits(typeof(RbvVideoConfigBits), Access = RegisterAccess.ReadWrite)]
        VideoConfig_MonitorType = 0x10,
        /// <summary>Slot interrupt enable (bit 7 reads 0).</summary>
        [System.ComponentModel.Description("Slot interrupt enable; bit 7 of a write says whether the bits are set or cleared")]
        [ChipRegisterBits(typeof(RbvSlotInterruptBits), Access = RegisterAccess.ReadWrite)]
        SlotInterruptEnable = 0x12,
        /// <summary>AIV3-mode interrupt enable (bit 7 reads 0).</summary>
        [System.ComponentModel.Description("AIV3-mode interrupt enable (W1S/W1C; bit7 reads 0).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [System.ComponentModel.Browsable(false)] // the same register as InterruptEnable
        Aiv3InterruptEnable = 0x13,

        /// <summary>
        /// Chip test register.
        /// </summary>
        [System.ComponentModel.Description("Chip test register")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ChipTest = 0x11,

        /// <summary>
        /// Interrupt enable.
        /// </summary>
        [System.ComponentModel.Description("Interrupt enable; bit 7 of a write says whether the bits are set or cleared")]
        [ChipRegisterBits(typeof(RbvInterruptFlagBits), Access = RegisterAccess.ReadWrite)]
        InterruptEnable = 0x13,

        /// <summary>
        /// Interrupt flags at the address a VIA has them.
        /// </summary>
        [System.ComponentModel.Description("Interrupt flags at the address a VIA has them")]
        [ChipRegisterBits(typeof(RbvInterruptFlagBits), Access = RegisterAccess.ReadWrite)]
        InterruptFlagAtViaAddress = 0x1A00,

        /// <summary>
        /// Interrupt enable at the address a VIA has it.
        /// </summary>
        [System.ComponentModel.Description("Interrupt enable at the address a VIA has it")]
        [ChipRegisterBits(typeof(RbvInterruptFlagBits), Access = RegisterAccess.ReadWrite)]
        InterruptEnableAtViaAddress = 0x1C00,
    }

    /// <summary>
    /// Apple RBV (RAM-Based Video) — combined video controller and
    /// pseudo-VIA interrupt controller for Mac IIci and IIsi.
    /// Ancestor of VISA/V8/VASP/Sonora chips.
    /// </summary>
    /// <remarks>
    /// RBV is a multi-region device: the BT478 RAMDAC bank at offset 0 uses a
    /// 4-byte stride; the pseudo-VIA bank at 0x2000 is byte-addressed. It is
    /// decorated with two [ChipRegisterMap] regions accordingly. (The pseudo-VIA
    /// also has a high-offset (address right-shifted by 9) alias path for a few
    /// 6522-compatible registers, and 0x10 reads monitor type but writes video
    /// config — those nuances are documented per register but not separately
    /// mapped.) A RAMDAC read of PaletteData moves the R/G/B sub-index,
    /// so the debug-only PeekByte skips that; the real ReadByte is unchanged.
    /// </remarks>
    [Chip(60,
        Name = "RBV (RAM-Based Video)",
        Description = "Combined video controller and pseudo-VIA interrupt controller for Mac IIci/IIsi. " +
                      "Includes BT478 RAMDAC, framebuffer scanout (1/2/4/8 bpp), slot interrupt aggregation, " +
                      "and a 60.15 Hz VBL timer. Ancestor of VISA/V8/VASP/Sonora.",
        Manufacturer = "Apple",
        PartNumber = "344S0064",
        Year = 1989)]
    [ChipRegisterMap(typeof(RbvRamdacRegister), Stride = 4, RegionName = "BT478 RAMDAC")]
    [ChipRegisterMap(typeof(RbvPseudoViaRegister), BaseOffset = 0x2000, RegionName = "pseudo-VIA")]
    // IMemoryDevice is named here, though the base class has it: else a caller that holds the chip as an
    // IMemoryDevice gets the interface's own PeekByte, which is a read and moves the palette's R/G/B step.
    public class RBV : DisplayChipBase, IMemoryDevice, IWakeableDevice
    {
        #region Fields

        // BT478 RAMDAC palette: 256 main entries + 16 overlay entries, 3 bytes (R/G/B) each.
        // Stored flat as 1D for cache locality and faster access than byte[,].
        // Index = entry * 3 + channel (0=R, 1=G, 2=B).
        readonly byte[] _paletteRam = new byte[PaletteEntryCount * 3];

        // Cached ARGB values for fast rendering lookup.
        readonly uint[] _argbPalette = new uint[PaletteEntryCount];

        // Pseudo-VIA register file. The BT478 and pseudo-VIA share an address window
        // but operate on separate state — _regs is the pseudo-VIA backing store.
        readonly byte[] _regs = new byte[256];

        byte _ramdacAddress;
        byte _ramdacAddressRgb; // 0=R, 1=G, 2=B — cycles through on palette writes
        byte _ramdacReadMask = 0xFF;

        byte _ier;  // Interrupt Enable Register (6522-compatible, high-offset access)
        byte _ifr;  // Interrupt Flag Register  (6522-compatible, high-offset access)

        byte _videoConfig;
        byte _monitorType;
        int _hres = 640;
        int _vres = 480;
        bool _monochrome;

        uint[] _screen = Array.Empty<uint>();

        // System RAM reference (the IIci uses main RAM as VRAM).
        byte[]? _vramPtr;
        int _vramSize;
        // Fixed hardware scanout base into main RAM (VRAM). The reference RBV screen_update
        // reads straight from the RAM base pointer with NO ScrnBase offset (vram8[(y*(hres/8))+x]),
        // and the IIci machine's set_ram_info() passes the RAM BASE — so the IIci built-in video
        // always scans out from main-RAM offset 0. The PMMU maps the logical framebuffer
        // (0xFBB08000) to physical 0; the CPU's logical low-mem/vectors map elsewhere.
        // Default 0; the host pins it once via SetVramBaseAddress. NOT chased from ScrnBase.
        int _framebufferOffset;

        int _vblTickCounter;

        // The scheduler's call that ends a sleep; null when the chip is clocked by hand.
        DeviceWake? _wake;

        #endregion Fields

        #region Constants

        /// <summary>
        /// Number of RBV sub-frame ticks per frame. The chip subdivides each frame into this
        /// many ticks so the live two-phase VBL can assert for the first ~10%
        /// (<see cref="VblBlankDuration"/>) and negate for the rest. ONE full count = one frame.
        /// </summary>
        const int VblTickInterval = 20000;

        /// <summary>
        /// Frequency (Hz) at which the machine must register the RBV with the device scheduler
        /// (<c>RegisterDeviceByFrequency</c>) so that one <see cref="VblTickInterval"/>-count maps
        /// to one frame at the 60.15 Hz vertical refresh — i.e. VBL fires at 60.15 Hz.
        /// </summary>
        /// <remarks>
        /// CRITICAL: registering the RBV at <c>RegisterDeviceByInterval(_rbv, 1)</c> ticks it once
        /// per CPU cycle (25 MHz), so VBL fired at 25 MHz / 20000 = 1250 Hz — ~20x too fast. That
        /// re-entered the Level-2 VBL ISR before it could finish, storming the interrupt and
        /// hanging the boot (black screen, unresponsive). Registering BY FREQUENCY at
        /// <c>VblTickInterval * 60.15</c> Hz puts VBL back at the correct ~60.15 Hz.
        /// </remarks>
        public const double SchedulerTickHz = VblTickInterval * 60.15;

        /// <summary>Offset where pseudo-VIA registers begin within the RBV address space.</summary>
        const uint PseudoViaOffset = 0x2000;

        /// <summary>Size of the pseudo-VIA register window.</summary>
        const uint PseudoViaSize = 0x2000;

        /// <summary>Total palette entries: 256 main + 16 overlay.</summary>
        const int PaletteEntryCount = 272;

        /// <summary>Mask for stripping mirror bits when decoding the chip's address window.</summary>
        const uint AddressOffsetMask = 0x000FFFFF;

        /// <summary>VBL slot IRQ bit (slot 6).</summary>
        const byte VblSlotMask = 0x40;

        /// <summary>
        /// VBL asserted window per frame, in CPU ticks (~vertical-blank duration, ~10% of the frame).
        /// </summary>
        /// <remarks>
        /// On real hardware (and in the reference, which drives slot-IRQ <c>0x40</c> from
        /// <c>screen_vblank()</c>) the VBL slot interrupt is a LIVE raster signal: asserted at
        /// vblank start and NEGATED at vblank end (active display). It is NOT a latch that stays
        /// asserted until the Level-2 ISR clears it. The IIci boot contains a "wait for vertical
        /// blank" busy-poll (RAM <c>0x56D6</c>: <c>move.b (RBV+2),D0 ; btst #6,D0 ; beq</c>) that
        /// runs with interrupts MASKED (IMask=7) and spins until VBL reads negated. Modelling VBL
        /// as a latch deadlocks that poll; this window makes it auto-negate each frame.
        /// </remarks>
        const int VblBlankDuration = VblTickInterval / 10;

        #endregion Constants

        #region Events

        /// <summary>Fires when the RBV master IRQ line changes state.</summary>
        public event RbvInterruptChanged? OnInterruptChanged;

        // The ~60.15 Hz vertical-blank tick is now exposed through the
        // DisplayChipBase.OnVsync event (fired by VSync() at the VBL assert
        // edge in Tick()). Hosts that need the 60.15 Hz CA1 system tick
        // subscribe to OnVsync instead of the removed On60HzTick.

        #endregion Events

        #region Constructor

        /// <summary>
        /// Create an RBV chip mapped at <paramref name="startAddress"/> for
        /// <paramref name="length"/> bytes. The address window is owned by
        /// <see cref="MemoryBase"/> (the host attaches the chip to the bus via
        /// <c>MachineBuilder.Device(...)</c>); the bus passes ABSOLUTE addresses
        /// to <see cref="Read"/> / <see cref="Write"/>, which subtract
        /// <see cref="MemoryBase.StartAddress"/> to recover the chip-relative offset.
        /// </summary>
        /// <param name="startAddress">First absolute bus address owned by the RBV (IIci: 0x50F24000).</param>
        /// <param name="length">Size of the RBV register window in bytes (IIci: 0x4000).</param>
        /// <param name="name">Device name for debugging.</param>
        /// <param name="monitorType">Monitor sense value (1=portrait, 2=12&quot; RGB, 6=13&quot; RGB).</param>
        public RBV(uint startAddress, uint length, string name = "RBV", byte monitorType = 6)
            : base(startAddress, length, name)
        {
            _monitorType = (byte)(monitorType << 3); // Stored shifted left 3 bits per the reference
            ConfigureMonitor(monitorType);

            // Populate the DisplayChipBase capabilities surface (replaces the
            // bespoke _capabilities field this chip used to declare). retrocore-cli's
            // display.* commands read these via the inherited Capabilities property.
            _capabilities = new DisplayCapabilities
            {
                Width = _hres,
                Height = _vres,
                ScaleFactor = 1,
                RefreshRate = 60.15,
                ColorDepth = 8,
                DisplayName = "Mac IIci RBV",
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = $"{_hres}x{_vres} 8bpp",
                CrystalHz = 31_334_400,
                RenderingMode = DisplayRenderingMode.Frame,
            };
            RefreshCapabilities();
        }

        #endregion Constructor

        #region Properties

        /// <summary>Horizontal resolution in pixels.</summary>
        public int HorizontalResolution => _hres;

        /// <summary>Vertical resolution in pixels.</summary>
        public int VerticalResolution => _vres;

        /// <summary>Whether the currently configured monitor is monochrome.</summary>
        public bool IsMonochrome => _monochrome;

        /// <summary>Current video configuration register value.</summary>
        public byte VideoConfig => _videoConfig;

        /// <summary>Whether video output is disabled (bit 6 of video config).</summary>
        public bool VideoDisabled => (_videoConfig & 0x40) != 0;

        /// <summary>
        /// NuBus overlay state — when true, low memory accesses are remapped
        /// to NuBus slot space. Controlled by pseudo-VIA register 0x00 bit 7.
        /// The ROM NuBus probe toggles this to detect slot cards.
        /// </summary>
        public bool NuBusOverlay { get; private set; }

        /// <summary>Current color depth mode (bits 2-0 of video config).</summary>
        public ColorDepth Depth => (ColorDepth)(_videoConfig & 0x07);

        /// <summary>Read the IER (Interrupt Enable Register).</summary>
        public byte IER => _ier;

        /// <summary>Read the IFR (Interrupt Flag Register).</summary>
        public byte IFR => _ifr;

        /// <summary>Read the slot IRQ status register (inverted logic: 0=asserted).</summary>
        public byte SlotIRQStatus => _regs[0x02];

        /// <summary>
        /// Fixed framebuffer scanout base within system VRAM (main RAM). The Mac IIci
        /// built-in video scans out from main-RAM offset 0 — the PMMU maps the logical
        /// framebuffer (0xFBB08000) to physical 0, matching the reference RBV (which reads
        /// straight from the RAM base pointer offset 0). This is FIXED hardware state, set once via
        /// <see cref="SetVramBaseAddress(uint)"/>; it is NOT chased from the ScrnBase
        /// low-memory global. Default 0.
        /// </summary>
        public int FramebufferOffset
        {
            get => _framebufferOffset;
            set => _framebufferOffset = value;
        }

        // StartAddress / EndAddress / Size / IsMappedAddress / MemoryType are now
        // provided by MemoryBase (the chip's address window is established in the
        // constructor). The bespoke copies this chip used to declare are removed.

        #endregion Properties

        #region Public methods

        /// <summary>
        /// Reposition the chip's address window on the system bus. Forwards to
        /// <see cref="MemoryBase.ResetStartAddress(uint)"/> and updates the end
        /// address. The window is normally established in the constructor; this
        /// helper exists so a host (or test harness) can relocate the chip after
        /// construction without going through <see cref="MemoryBase"/> directly.
        /// </summary>
        /// <param name="startAddress">New first absolute bus address (inclusive).</param>
        /// <param name="endAddress">New last absolute bus address (inclusive).</param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            ResetStartAddress(startAddress);
            _endAddress = endAddress;
            _length = endAddress - startAddress + 1;
            OnAddressesChanged();
        }

        /// <summary>
        /// Provide a reference to the system VRAM (main RAM) that the RBV reads for framebuffer data.
        /// </summary>
        public void SetVRAM(byte[] vram, int size)
        {
            _vramPtr = vram;
            _vramSize = size;
        }

        /// <summary>
        /// Set the fixed framebuffer scanout base within system VRAM (main RAM).
        /// Mirrors SunBwTwo.SetVramBaseAddress / MacVDC.SetVideoBaseAddress — the
        /// machine pins this once at wire-up. On the Mac IIci pass 0: the reference RBV
        /// screen_update reads straight from the RAM base pointer offset 0 (the PMMU maps the
        /// logical framebuffer 0xFBB08000 to physical 0). This is fixed hardware
        /// state, NOT an OS-global offset chased from ScrnBase.
        /// </summary>
        /// <param name="baseAddress">Byte offset into VRAM where scanout begins (IIci: 0).</param>
        public void SetVramBaseAddress(uint baseAddress) => _framebufferOffset = (int)baseAddress;

        /// <summary>
        /// Re-seats the attached monitor by setting its 3-bit sense code — the lines the
        /// monitor pulls on the video connector and that the ROM reads back through the
        /// pseudo-VIA monitor register (<c>montype = sense &lt;&lt; 3</c>).
        /// </summary>
        /// <remarks>
        /// Models plugging in a different built-in display. Mirrors what the constructor
        /// does, so a host can change the monitor before the machine boots. Call
        /// <see cref="InitializeDisplay"/> afterwards to resize the output buffer to the
        /// new resolution. Supported senses: 1 = 15" Portrait (640x870 mono),
        /// 2 = 12" RGB (512x384), 6 = 13" RGB (640x480, default).
        /// </remarks>
        /// <param name="monitorSense">
        /// The raw 3-bit monitor sense code (NOT pre-shifted).
        /// </param>
        public void SetMonitorSense(byte monitorSense)
        {
            _monitorType = (byte)(monitorSense << 3); // stored shifted left 3 per the reference RBV
            ConfigureMonitor(monitorSense);
            // The host sizes its window from the capabilities, so they must follow the monitor
            // (found 2026-11-02 when the monitor became a machine option: the portrait display
            // rendered 640x870 into a window still told 640x480).
            RefreshCapabilities();
        }

        /// <summary>
        /// Initialize the display output buffer for the configured resolution.
        /// Call after construction and before first GetDisplayBuffer().
        /// </summary>
        public void InitializeDisplay()
        {
            _screen = new uint[_hres * _vres];
            // Publish into the inherited DisplayChipBase framebuffer so the base
            // span/accessor surface sees the live buffer even before first render.
            _displayBuffer = _screen;
        }

        /// <summary>
        /// Render the framebuffer from VRAM through the palette to an ARGB display buffer.
        /// Overrides <see cref="DisplayChipBase.GetDisplayBuffer"/>; the rendered surface
        /// is also published into the inherited <c>_displayBuffer</c> so the base
        /// <c>GetDisplayBufferSpan()</c> / <c>Framebuffer</c> accessors see the same pixels.
        /// </summary>
        /// <returns>ARGB pixel array, or null if no VRAM is configured.</returns>
        public override uint[]? GetDisplayBuffer()
        {
            if (_vramPtr == null || _screen.Length == 0)
                return null;

            // We render the framebuffer even when VideoDisabled is set.
            // The ROM may disable video during boot and re-enable later — for debugging
            // we want to see what's in the framebuffer regardless.
            // On real hardware VideoDisabled would show a blank screen.
            switch (Depth)
            {
                case ColorDepth.OneBit: RenderPlanar(1); break;
                case ColorDepth.TwoBit: RenderPlanar(2); break;
                case ColorDepth.FourBit: RenderPlanar(4); break;
                case ColorDepth.EightBit: RenderPlanar(8); break;
                default: Array.Fill(_screen, 0xFF000000u); break;
            }

            // Publish the rendered surface into the inherited DisplayChipBase buffer.
            _displayBuffer = _screen;
            return _screen;
        }

        /// <summary>
        /// Assert or clear a slot interrupt. Slot IRQs use inverted logic:
        /// assert (state=true) clears the bit, negate (state=false) sets it.
        /// </summary>
        /// <param name="mask">Bit mask for the slot (e.g. 0x40 for VBL, 0x08 for slot C).</param>
        /// <param name="state">True to assert, false to negate.</param>
        public void SetSlotIRQ(byte mask, bool state)
        {
            if (state)
                _regs[0x02] &= (byte)~mask; // Assert: clear bit (inverted logic)
            else
                _regs[0x02] |= mask;        // Negate: set bit

            RecalcIRQs();
        }

        /// <summary>Assert or clear the ASC (audio) interrupt (IFR bit 4 / CB1).</summary>
        public void SetASCIRQ(bool state) => SetIfrBit(0x10, state);

        /// <summary>Assert or clear the SCSI interrupt (IFR bit 3 / CB2).</summary>
        public void SetSCSIIRQ(bool state) => SetIfrBit(0x08, state);

        /// <summary>Assert or clear the SCSI DRQ (IFR bit 0).</summary>
        public void SetSCSIDRQ(bool state) => SetIfrBit(0x01, state);

        /// <summary>
        /// Read a palette color as ARGB. Used by tests and display rendering.
        /// </summary>
        /// <param name="index">Palette index (0-255 for main, 256-271 for overlay).</param>
        /// <returns>ARGB color value.</returns>
        public uint GetPaletteColor(int index)
        {
            if ((uint)index >= PaletteEntryCount) return 0xFF000000;
            return _argbPalette[index];
        }

        #endregion Public methods

        #region Public methods — MemoryBase overrides

        /// <summary>
        /// Read one byte from the RBV register window. The bus passes an ABSOLUTE
        /// address; <see cref="ReadByteInternal(uint, bool)"/> subtracts
        /// <see cref="MemoryBase.StartAddress"/> to recover the chip-relative offset.
        /// This is the real (side-effecting) read path used on the boot path — the
        /// RAMDAC palette-data read advances the R/G/B sub-index.
        /// </summary>
        /// <param name="address">Full absolute bus address.</param>
        /// <returns>Register byte.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override byte Read(uint address) => ReadByteInternal(address, peek: false);

        /// <summary>
        /// Debug-safe read used by the Cli chip browser. Returns the same value
        /// <see cref="Read(uint)"/> would, but reading the RAMDAC address /
        /// palette-data registers does not move the R/G/B sub-index. Pseudo-VIA
        /// reads are already side-effect free. Never called on the boot path.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>Register byte, side-effect free.</returns>
        public byte PeekByte(uint address) => ReadByteInternal(address, peek: true);

        /// <summary>
        /// Shared decode for <see cref="Read(uint)"/> (peek=false, side-effecting)
        /// and <see cref="PeekByte(uint)"/> (peek=true, side-effect free).
        /// </summary>
        /// <param name="address">Full absolute bus address.</param>
        /// <param name="peek">True to suppress the RAMDAC R/G/B sub-index advance.</param>
        /// <returns>Register byte.</returns>
        private byte ReadByteInternal(uint address, bool peek)
        {
            uint offset = (address - _startAddress) & AddressOffsetMask;

            if (offset < 0x10)
                return ReadRAMDAC(offset, peek);

            if (offset >= PseudoViaOffset && offset < PseudoViaOffset + PseudoViaSize)
                return ReadPseudoVia(offset - PseudoViaOffset);

            return 0;
        }

        /// <summary>
        /// Write one byte into the RBV register window. The bus passes an ABSOLUTE
        /// address; the chip-relative offset is recovered by subtracting
        /// <see cref="MemoryBase.StartAddress"/>.
        /// </summary>
        /// <param name="address">Full absolute bus address.</param>
        /// <param name="value">Byte to write.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override void Write(uint address, byte value)
        {
            uint offset = (address - _startAddress) & AddressOffsetMask;

            if (offset < 0x10)
            {
                WriteRAMDAC(offset, value);
                return;
            }

            if (offset >= PseudoViaOffset && offset < PseudoViaOffset + PseudoViaSize)
                WritePseudoVia(offset - PseudoViaOffset, value);
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <summary>
        /// Answers how many clocks can pass before the vertical blanking starts or ends.
        /// </summary>
        /// <remarks>
        /// Of the 20 000 clocks of a picture only two do more than count, and nothing the CPU can read
        /// moves with the count. So only a reset has to wake the chip.
        /// </remarks>
        /// <returns>
        /// The clocks to skip.
        /// </returns>
        public long ClocksUntilWork()
        {
            int next = _vblTickCounter < VblBlankDuration ? VblBlankDuration : VblTickInterval;
            return next - _vblTickCounter - 1;
        }

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick)
        {
            long clocks = tick.Clocks;
            while (clocks > 0)
            {
                // The clocks that only count are taken in one step, the one after them by itself.
                long quiet = Math.Min(clocks, ClocksUntilWork());
                _vblTickCounter += (int)quiet;
                clocks -= quiet;
                if (clocks == 0) return;
                Tick();
                clocks--;
            }
        }

        /// <inheritdoc />
        public override void Tick()
        {
            _vblTickCounter++;

            if (_vblTickCounter >= VblTickInterval)
            {
                // Vertical-blank START: assert the VBL slot IRQ (inverted logic: bit6 -> 0) and
                // raise the Level-2 VBL interrupt. One emulated frame has elapsed.
                _vblTickCounter = 0;
                SetSlotIRQ(VblSlotMask, true);

                // Drive the DisplayChipBase sync surface (replaces the bespoke
                // On60HzTick event + _frameCount + _hasNewFrame this chip used to own):
                //   VSync(true)/VSync(false) — fires OnVsync rising then falling so the
                //     host's 60.15 Hz CA1 system tick subscribes to OnVsync. The IIci
                //     wiring takes the RISING edge (active==true) for the VIA1 CA1 tick.
                //   HasFrame(true)           — sets the HasNewFrame latch retrocore-cli polls.
                //   RecordFrameRendered()    — advances the inherited frame/FPS counters.
                VSync(true);
                VSync(false);
                HasFrame(true);
                RecordFrameRendered();
            }
            else if (_vblTickCounter == VblBlankDuration)
            {
                // Vertical-blank END: NEGATE the VBL slot IRQ (bit6 -> 1), matching the reference
                // screen_vblank(0) edge — VBL is a LIVE raster signal, not a latch. This lets the
                // ROM's "wait for VBL" busy-poll at RAM 0x56D6 exit each frame even with interrupts
                // masked (it spins while bit6==0 and falls through once VBL negates). See
                // VblBlankDuration. The Level-2 ISR (write 0x40 to reg 0x02) also negates it early
                // when interrupts ARE enabled; both paths leave bit6 = 1.
                SetSlotIRQ(VblSlotMask, false);
            }
        }

        // ── IDisplayChip surface ───────────────────────────────────────
        // Capabilities, GetDisplayStatistics(), SetActive(), and HasNewFrame are
        // now inherited from DisplayChipBase (the bespoke copies this chip used to
        // declare — backed by _capabilities / _stats / _frameCount / _hasNewFrame —
        // are removed). The inherited HasNewFrame latch is set by HasFrame(true)
        // in Tick(); the inherited statistics are advanced by RecordFrameRendered().

        /// <inheritdoc />
        public override void Reset()
        {
            // The clocks slept through belong to the count before the reset.
            _wake?.Invoke();

            // Reset the shared display state (frame count, FPS, mode, HasNewFrame latch).
            ResetVideoChip();

            Array.Fill(_regs, (byte)0);
            // Port B (0x00) and Config (0x01) reads are hardware-driven and always
            // return 0 on the IIci (handlers unbound — see ReadPseudoVia). There is
            // no vMode32 forcing; that was a divergence from the reference and is removed.
            _regs[0x02] = 0x7F; // Slot IRQ status: all negated (inverted logic — 1 = negated)

            _ier = 0;
            _ifr = 0;
            NuBusOverlay = false;
            _videoConfig = 0;

            _ramdacAddress = 0;
            _ramdacAddressRgb = 0;
            _ramdacReadMask = 0xFF;

            _vblTickCounter = 0;
        }

        #endregion Public methods — MemoryBase overrides

        #region Private methods — BT478 RAMDAC

        private byte ReadRAMDAC(uint offset, bool peek = false)
        {
            // BT478 on Mac IIci uses 4-byte stride (umask32 0xff000000 in the reference RBV).
            // Physical offset / 4 selects the BT478 register:
            //   0x00 → reg 0: address register
            //   0x04 → reg 1: palette data  (R → G → B in sequence)
            //   0x08 → reg 2: pixel mask
            //   0x0C → reg 3: address register alias
            // Overlay registers extend beyond offset 0x0F (handled by overlay range 0x10-0x1C).
            uint reg = offset >> 2;
            switch (reg)
            {
                case 0: // 0x00 — Address register (RAM write mode)
                case 3: // 0x0C — Address register (RAM read mode) — alias of reg 0
                    // Bt478 datasheet Table 2 ("Address Register Operation"): the
                    // R/G/B sub-index (ADDRa/ADDRb) is reset to zero ONLY when the
                    // MPU WRITES the address register, and is NOT reset when the MPU
                    // reads it ("The MPU may read the address register at any time
                    // without modifying its contents or the existing read/write
                    // mode"). So a read must leave the sub-index untouched — same as
                    // the side-effect-free peek path. (On the IIci RS2 is grounded,
                    // so 0x0C is the address-register read-mode alias, never overlay.)
                    return _ramdacAddress;

                case 1: // 0x04 — Palette data
                {
                    byte data = _paletteRam[_ramdacAddress * 3 + _ramdacAddressRgb];
                    if (!peek)
                        AdvanceRamdacRgb();
                    return data;
                }

                case 2: // 0x08 — Pixel mask
                    return _ramdacReadMask;

                default:
                    return 0;
            }
        }

        private void WriteRAMDAC(uint offset, byte value)
        {
            // BT478 on Mac IIci uses 4-byte stride (umask32 0xff000000 in the reference RBV).
            uint reg = offset >> 2;
            switch (reg)
            {
                case 0: // 0x00 — Address register
                case 3: // 0x0C — Address alias
                    _ramdacAddress = value;
                    _ramdacAddressRgb = 0;
                    break;

                case 1: // 0x04 — Palette data — write R, G, B in sequence
                    _paletteRam[_ramdacAddress * 3 + _ramdacAddressRgb] = value;
                    if (_ramdacAddressRgb == 2)
                        UpdateArgbPalette(_ramdacAddress);
                    AdvanceRamdacRgb();
                    break;

                case 2: // 0x08 — Pixel mask
                    _ramdacReadMask = value;
                    break;
            }
        }

        /// <summary>
        /// Cycle R → G → B → next-entry on each palette read/write.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void AdvanceRamdacRgb()
        {
            _ramdacAddressRgb = (byte)((_ramdacAddressRgb + 1) % 3);
            if (_ramdacAddressRgb == 0)
                _ramdacAddress++;
        }

        /// <summary>Rebuild the cached ARGB value for a palette entry after R/G/B are written.</summary>
        private void UpdateArgbPalette(int index)
        {
            int baseIdx = index * 3;
            byte r = _paletteRam[baseIdx];
            byte g = _paletteRam[baseIdx + 1];
            byte b = _paletteRam[baseIdx + 2];
            _argbPalette[index] = 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
        }

        #endregion Private methods — BT478 RAMDAC

        #region Private methods — Pseudo-VIA

        /// <summary>
        /// Read from the pseudo-VIA register space.
        /// Low offsets (0x00-0xFF) access the register array directly.
        /// High offsets (0x100+) use address >> 9 to select register.
        /// </summary>
        private byte ReadPseudoVia(uint offset)
        {
            if (offset < 0x100)
            {
                byte data = _regs[offset];

                // Port B (0x00) and Config (0x01): on the Mac IIci the RBV leaves
                // the pseudo-VIA's Port-B and config READ handlers UNBOUND. The
                // reference RBV wiring binds only readvideo/writevideo/irq,
                // so the pseudo-VIA read() offset 0/1 returns the Port-B input handler /
                // the config input handler — both default to 0. These are hardware-
                // driven sense lines, not write-readback registers, so a read
                // always returns 0 regardless of any prior write (in particular,
                // there is NO vMode32 sense bit in Port B and reg 0x01 does NOT
                // mirror the monitor type — only reg 0x10 carries monitor sense).
                if (offset == 0x00 || offset == 0x01)
                    return 0;

                // Per the reference pseudo-VIA via2_video_config_r() (offset 0x10): the
                // read returns the last-written video-config register with the
                // monitor-sense bits (5-3, mask 0x38) overlaid with the monitor
                // type. It is NOT a flat monitor-type read — the non-sense bits
                // (depth/disable) of the written config survive the read-back.
                if (offset == 0x10)
                    data = (byte)((_regs[0x10] & ~0x38) | _monitorType);

                // Pseudo-VIA registers 0x12, 0x13: bit 7 always reads 0
                if (offset == 0x12 || offset == 0x13)
                    data &= 0x7F;

                return data;
            }

            // High-offset mode: address >> 9
            uint highReg = offset >> 9;
            switch (highReg)
            {
                case 1: return 0;     // Port A — no handler wired
                case 13: return _ifr;
                case 14: return _ier;
                default: return 0;
            }
        }

        /// <summary>
        /// Write to the pseudo-VIA register space.
        /// </summary>
        private void WritePseudoVia(uint offset, byte value)
        {
            if (offset < 0x100)
            {
                switch (offset)
                {
                    case 0x00: // Port B — bit 7 controls NuBus overlay
                        _regs[0x00] = value;
                        // Bit 7: when set, low memory is remapped to NuBus slot space.
                        // The diagnostic NuBus probe sets this to detect empty slots
                        // (expects bus errors from unmapped space).
                        NuBusOverlay = (value & 0x80) != 0;
                        break;

                    case 0x01: // Config — external handler
                        break;

                    case 0x02: // Slot IRQ status — only VBL bit (0x40) is writable
                        _regs[0x02] |= (byte)(value & VblSlotMask);
                        RecalcIRQs();
                        break;

                    case 0x03: // IFR acknowledge — W1S/W1C with bit 7 control
                        ApplyW1SW1C(0x03, value);
                        if ((value & 0x80) != 0)
                            _ifr |= (byte)(value & 0x7F);
                        else
                            _ifr &= (byte)~(value & 0x7F);
                        RecalcIRQs();
                        break;

                    case 0x10: // Video config
                        _regs[0x10] = value;
                        _videoConfig = value;
                        // The depth is what the System chose (1/2/4/8 bits); report the real one
                        // instead of a fixed "8bpp", so display.* and the host's status say the truth.
                        RefreshCapabilities();
#if DEBUG
                        Logger.Log(
                            $"[RBV] VideoConfig = 0x{value:X2} (disabled={(value & 0x40) != 0} depth={value & 7})",
                            Logger.LogLevel.Device);
#endif
                        break;

                    case 0x12: // Slot IRQ enable — W1S/W1C
                        ApplyW1SW1C(0x12, value);
                        RecalcIRQs();
                        break;

                    case 0x13: // AIV3 mode IRQ enable — W1S/W1C with IIci POST quirk
                        ApplyW1SW1C(0x13, value);
                        // IIci ROM POST quirk: writing 0xFF maps to 0x1F
                        if (value == 0xFF)
                            _regs[0x13] = 0x1F;
                        break;

                    default:
                        _regs[offset] = value;
                        break;
                }
                return;
            }

            // High-offset mode: address >> 9
            uint highReg = offset >> 9;
            switch (highReg)
            {
                case 1: // Port A — external handler
                    break;

                case 13: // IFR — write with bit 7 set clears to 0x7F (per the reference)
                    if ((value & 0x80) != 0)
                        value = 0x7F;
                    RecalcIRQs();
                    break;

                case 14: // IER — W1S/W1C
                    if ((value & 0x80) != 0)
                        _ier |= (byte)(value & 0x7F);
                    else
                        _ier &= (byte)~(value & 0x7F);
                    RecalcIRQs();
                    break;
            }
        }

        /// <summary>
        /// Apply 6522-style W1S/W1C semantics to a register slot:
        /// bit 7 set → 1-bits in value SET the corresponding bits in the register.
        /// bit 7 clear → 1-bits in value CLEAR the corresponding bits.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ApplyW1SW1C(int regIndex, byte value)
        {
            if ((value & 0x80) != 0)
                _regs[regIndex] |= (byte)(value & 0x7F);
            else
                _regs[regIndex] &= (byte)~(value & 0x7F);
        }

        /// <summary>Set or clear an IFR bit and recalculate the master IRQ.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SetIfrBit(byte mask, bool state)
        {
            if (state)
                _regs[0x03] |= mask;
            else
                _regs[0x03] &= (byte)~mask;
            RecalcIRQs();
        }

        /// <summary>
        /// Recalculate the master IRQ output based on slot interrupts, IFR, and IER.
        /// Slot interrupts use inverted logic (0 = asserted, 1 = negated).
        /// </summary>
        private void RecalcIRQs()
        {
            // Step 1: Collect slot interrupts — inverted, masked to bits 6-3
            byte slotIrqs = (byte)(~_regs[0x02] & 0x78);
            slotIrqs &= (byte)(_regs[0x12] & 0x78); // AND with enable bits

            // Step 2: Set/clear "any slot" bit (bit 1) in IFR
            if (slotIrqs != 0)
                _regs[0x03] |= 0x02;
            else
                _regs[0x03] &= unchecked((byte)~0x02);

            // Step 3: AND IFR with IER, mask to valid bits (0x1B = bits 4,3,1,0)
            byte ifr = (byte)(_regs[0x03] & _ier & 0x1B);

            // Step 4: Assert or clear master IRQ
            if (ifr != 0)
            {
                _regs[0x03] = (byte)(ifr | 0x80); // Set master IRQ bit
                _ifr = (byte)(ifr | 0x80);
                OnInterruptChanged?.Invoke(true);
            }
            else
            {
                OnInterruptChanged?.Invoke(false);
            }
        }

        #endregion Private methods — Pseudo-VIA

        #region Private methods — Video rendering

        private void ConfigureMonitor(byte monitorSense)
        {
            switch (monitorSense)
            {
                case 1: // 15" Portrait Display
                    _hres = 640;
                    _vres = 870;
                    _monochrome = true;
                    break;

                case 2: // 12" RGB
                    _hres = 512;
                    _vres = 384;
                    _monochrome = false;
                    break;

                case 6: // 13" RGB (default)
                default:
                    _hres = 640;
                    _vres = 480;
                    _monochrome = false;
                    break;
            }
        }

        /// <summary>
        /// Puts the monitor's size and the current depth into the capabilities the hosts read.
        /// </summary>
        /// <remarks>
        /// Called when the chip is built, when the monitor sense changes and when the System
        /// writes the video config register (its depth bits). The depth word in the mode text is
        /// the bits per pixel the chip is rendering at this moment; "no video" is a depth the
        /// chip does not render (the config's depth code 4 to 7).
        /// </remarks>
        private void RefreshCapabilities()
        {
            int bpp;
            switch (Depth)
            {
                case ColorDepth.OneBit: bpp = 1; break;
                case ColorDepth.TwoBit: bpp = 2; break;
                case ColorDepth.FourBit: bpp = 4; break;
                case ColorDepth.EightBit: bpp = 8; break;
                default: bpp = 0; break;
            }
            _capabilities.Width = _hres;
            _capabilities.Height = _vres;
            _capabilities.ColorDepth = bpp == 0 ? 8 : bpp;
            _capabilities.VideoMode = bpp == 0
                ? $"{_hres}x{_vres} (no video)"
                : $"{_hres}x{_vres} {bpp}bpp" + (_monochrome ? " mono" : " colour");
            _displayStats.VideoMode = _capabilities.VideoMode;
        }

        /// <summary>Look up a palette entry, applying monochrome conversion if needed.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private uint LookupPen(int index)
        {
            uint argb = _argbPalette[index & 0xFF];
            if (_monochrome)
            {
                // Monochrome: replicate the blue channel into all three.
                byte b = (byte)(argb & 0xFF);
                return 0xFF000000u | ((uint)b << 16) | ((uint)b << 8) | b;
            }
            return argb;
        }

        /// <summary>
        /// Render the framebuffer at the given bits-per-pixel.
        /// Lower depths use palette entries from the high end (0xFE..0xFF for 1bpp,
        /// 0xFC..0xFF for 2bpp, 0xF0..0xFF for 4bpp). 8bpp uses the full palette.
        /// </summary>
        private void RenderPlanar(int bpp)
        {
            byte[] vram = _vramPtr!;

            int pixelsPerByte = 8 / bpp;            // 8/4/2/1
            int pixelMask = (1 << bpp) - 1;         // 0x01/0x03/0x0F/0xFF
            int paletteBase = 0x100 - (1 << bpp);   // 0xFE/0xFC/0xF0/0x00
            int bytesPerRow = _hres / pixelsPerByte;
            int frameSize = bytesPerRow * _vres;

            int fbOffset = _framebufferOffset;
            if (fbOffset + frameSize > vram.Length)
                fbOffset = 0; // Fallback if offset is invalid

            int pixIdx = 0;
            for (int y = 0; y < _vres; y++)
            {
                int rowBase = fbOffset + y * bytesPerRow;
                for (int x = 0; x < bytesPerRow; x++)
                {
                    byte pixels = vram[rowBase + x];
                    // Pixels are MSB-first within each byte.
                    for (int shift = (pixelsPerByte - 1) * bpp; shift >= 0; shift -= bpp)
                        _screen[pixIdx++] = LookupPen(paletteBase | ((pixels >> shift) & pixelMask));
                }
            }
        }

        #endregion Private methods — Video rendering

        #region Nested types

        /// <summary>
        /// Video color depth modes (bits 2-0 of video config register 0x10).
        /// </summary>
        public enum ColorDepth : byte
        {
            /// <summary>1-bit per pixel — 2 colors (monochrome). Palette entries 0xFE-0xFF.</summary>
            OneBit = 0,

            /// <summary>2-bit per pixel — 4 colors. Palette entries 0xFC-0xFF.</summary>
            TwoBit = 1,

            /// <summary>4-bit per pixel — 16 colors. Palette entries 0xF0-0xFF.</summary>
            FourBit = 2,

            /// <summary>8-bit per pixel — 256 colors. Direct palette lookup.</summary>
            EightBit = 3
        }

        /// <summary>
        /// Pseudo-VIA Interrupt Flag Register bits (register 0x03).
        /// </summary>
        [Flags]
        public enum IFRBits : byte
        {
            /// <summary>No interrupts pending.</summary>
            None = 0,

            /// <summary>Bit 0: SCSI DRQ (DMA request).</summary>
            SCSIDrq = 1 << 0,

            /// <summary>Bit 1: Any slot interrupt pending.</summary>
            AnySlot = 1 << 1,

            /// <summary>Bit 3: SCSI interrupt (CB2).</summary>
            SCSI = 1 << 3,

            /// <summary>Bit 4: ASC audio interrupt (CB1).</summary>
            ASC = 1 << 4,

            /// <summary>Bit 7: Master IRQ — set when any unmasked interrupt is pending.</summary>
            MasterIRQ = 1 << 7
        }

        /// <summary>
        /// Slot IRQ status bits (register 0x02). Inverted logic: 0 = asserted, 1 = negated.
        /// </summary>
        [Flags]
        public enum SlotBits : byte
        {
            /// <summary>All slots negated (reset state).</summary>
            AllNegated = 0x7F,

            /// <summary>Bit 6: Vertical blanking interrupt.</summary>
            VBL = 1 << 6,

            /// <summary>Bit 5: NuBus Slot E.</summary>
            SlotE = 1 << 5,

            /// <summary>Bit 4: NuBus Slot D.</summary>
            SlotD = 1 << 4,

            /// <summary>Bit 3: NuBus Slot C.</summary>
            SlotC = 1 << 3,

            /// <summary>Bit 2: NuBus Slot B.</summary>
            SlotB = 1 << 2,

            /// <summary>Bit 1: NuBus Slot A.</summary>
            SlotA = 1 << 1
        }

        #endregion Nested types

        // ── Known limitations / legacy preservation notes ───────────────────
        //
        // Quirks and gaps preserved verbatim from the legacy Emulated.HW.Apple.Video.RBV
        // implementation. None of these are bugs in the port — they are documented hardware
        // behaviour or known unimplemented edges that the Mac IIci ROM tolerates.
        //
        //   1. Port A high-offset register (offset >> 9 == 1) has no read handler — reads
        //      return 0 and writes are dropped. The Mac IIci ROM does not depend on Port A
        //      contents but a future host that wires keyboard or other peripherals through
        //      Port A will need to extend ReadPseudoVia / WritePseudoVia accordingly.
        //
        //   2. The IFR W1C path inside WritePseudoVia high-offset case 13 sets a local
        //      "value" variable to 0x7F when bit 7 is set, then calls RecalcIRQs() but
        //      never assigns back to _ifr or _regs[0x03]. This matches the legacy logic —
        //      the reference RBV uses RecalcIRQs() to derive _ifr from _regs[0x03] anyway, and
        //      the Mac IIci ROM uses the low-offset path for IFR acknowledgement (case
        //      0x03) which IS implemented correctly. Preserve verbatim.
        //
        //   3. BT478 RAMDAC pixel-mask register (offset 0x08) stores a single byte and
        //      is honoured on readback only — it is not applied to the rendered framebuffer.
        //      The Mac IIci ROM writes 0xFF on init and never changes it; rendering with
        //      a different mask would require a MaskedLookupPen() variant. Preserved.
        //
        //   4. The video disable bit (VideoConfig bit 6) is exposed via VideoDisabled but
        //      the GetDisplayBuffer() routine intentionally still renders the framebuffer
        //      so that diagnostics can see what the ROM has drawn during the brief windows
        //      the ROM disables video. On real hardware the screen would be blanked. This
        //      is a deliberate emulator-only debugging affordance, NOT a bug.
        //
        //   5. AIV3 mode IRQ enable (offset 0x13) honours the documented IIci POST quirk:
        //      writing 0xFF results in _regs[0x13] == 0x1F. This is required for the ROM
        //      POST to pass.
        //
        //   6. The VBL tick interval (VblTickInterval = 20000) counts SUB-FRAME ticks:
        //      Tick() is invoked many times per emulated frame, asserting VBL at tick 0
        //      and negating it at tick VblBlankDuration (= VblTickInterval/10). This is a
        //      LIVE two-phase signal, NOT a once-per-frame latch — it MUST keep that
        //      sub-frame granularity so (a) the ROM's interrupts-masked "wait for VBL"
        //      busy-poll at RAM 0x56D6 can observe VBL negate each frame, and (b) the
        //      Level-2 VBL interrupt stays asserted long enough (thousands of ticks) for
        //      the CPU to take it. The MacIIciMachine registers RBV with its DeviceScheduler
        //      so Tick() fires once per CPU cycle (the same effective cadence the old
        //      per-instruction _rbv.Tick() call gave), NOT once per frame at 60 Hz. The
        //      [Chip(60,...)] attribute supplies *metadata only*. A host that registers RBV
        //      at a literal 60.15 Hz (one Tick per frame) would BREAK the two-phase VBL.
    }
}
