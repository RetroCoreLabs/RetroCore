//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.MOS.Video.VDC
{
    /// <summary>
    /// The MOS 8563 / 8568 VDC (Video Display Controller) — the Commodore 128's
    /// 80-column RGBI text/graphics chip. It is a secondary display alongside the
    /// VIC-IIe 40-column output.
    /// </summary>
    /// <remarks>
    /// Unlike the VIC-II the VDC is not memory-mapped: the CPU sees only two
    /// external registers — an address/status register at <c>$D600</c> and a data
    /// register at <c>$D601</c>. The 37 internal registers and the chip's private
    /// 16 KB (64 KB on the 8568 / C128DCR) video RAM are reached indirectly:
    ///
    ///  - Write a register number to <c>$D600</c>, then read/write <c>$D601</c>.
    ///  - Reading <c>$D600</c> returns the status register (bit 7 = ready,
    ///    bit 5 = vertical blank, bits 0-2 = chip version).
    ///  - Register 31 (the data register) reads/writes video RAM at the current
    ///    address (registers 18/19) and auto-increments it.
    ///  - Writing register 30 (word count) triggers a block fill (from register 31)
    ///    or block copy (from registers 32/33), per the copy bit in register 24.
    ///
    /// The indirect-access mechanism, status register, VRAM auto-increment and
    /// block fill/copy are the verified, datasheet-documented core. The 80x25
    /// text renderer (<see cref="RenderFrame"/>) is a best-effort implementation
    /// derived from the documented register semantics; its exact attribute/colour
    /// decode is to be validated against the C128 ROM at the C128 machine stage.
    /// </remarks>
    [Chip(2000000,
        Name = "MOS 8563 VDC",
        Description = "Video Display Controller (VDC) — C128 80-column RGBI text",
        Manufacturer = "MOS Technology (CSG)",
        PartNumber = "MOS8563",
        Year = 1985)]
    [ChipRegisterMap(typeof(VdcRegister), RegionName = "VDC indirect registers")]
    public sealed class MOS8563 : DisplayChipBase, ISchedulableDevice
    {
        // ── External register offsets (relative to StartAddress, e.g. $D600) ──
        private const uint ExtAddressStatus = 0x00; // $D600
        private const uint ExtData = 0x01;          // $D601

        // Status register bits.
        private const byte StatusReady = 0x80;      // bit 7 — register ready
        private const byte StatusVBlank = 0x20;     // bit 5 — vertical blank
        private const byte VersionMask = 0x07;      // bits 0-2 — chip version

        // ── Default / fallback geometry ──
        // The C128 KERNAL programmes the VDC for an 80x25 text screen of 8x8 glyphs
        // (8 px wide, 8 scan-lines tall) at boot. Until the geometry registers are
        // programmed we render at this fallback size so the host always has a buffer
        // of a sane shape (matches VICE's default 80-column / 8-line-per-char setup).
        private const int DefaultColumns = 80;     // R1 horizontal-displayed default
        private const int DefaultRows = 25;         // R6 vertical-displayed default
        private const int DefaultCharHeight = 8;    // (R9 & 0x1F)+1 default
        private const int GlyphWidth = 8;           // a VDC text glyph is always 8 px wide
        private const int ScreenWidth = DefaultColumns * GlyphWidth;   // 640 — fallback width
        private const int ScreenHeight = DefaultRows * DefaultCharHeight; // 200 — fallback height

        // Clamp limits so a half-programmed register file can never make us allocate a
        // pathological framebuffer or walk wildly out of range. The VDC tops out near
        // ~100 text columns; we cap rows / char-height generously above the real chip.
        private const int MaxColumns = 100;
        private const int MaxRows = 64;
        private const int MaxCharHeight = 32;       // (R9 & 0x1F) max = 31 → 32 lines

        // ── Attribute byte bit layout (MOS 8563 datasheet / C128 PRG) ──
        // Low nibble = foreground colour; the high nibble carries per-cell flags.
        private const byte AttrFlash = 0x10;        // blink
        private const byte AttrUnderline = 0x20;
        private const byte AttrReverse = 0x40;
        private const byte AttrAltCharset = 0x80;
        private const byte AttrColorMask = 0x0F;

        private readonly byte[] _vram;
        private readonly int _vramMask;
        private readonly byte _version;

        private readonly VdcRegisters _regs = new VdcRegisters();
        private VdcRegister _selectedRegister;
        private ushort _updateAddress;   // current VRAM address (regs 18/19)
        private ushort _blockSource;     // block-copy source (regs 32/33)

        /// <summary>Debug counter: number of VDC block-COPY operations executed (reg 24 bit 7 set).</summary>
        public long BlockCopyCount { get; private set; }
        /// <summary>Debug counter: total bytes moved by VDC block-COPY operations.</summary>
        public long BlockCopyBytes { get; private set; }
        /// <summary>Debug counter: number of VDC block-FILL operations executed (reg 24 bit 7 clear).</summary>
        public long BlockFillCount { get; private set; }

        /// <summary>Debug ring of the most recent block ops (dest, source, count, isCopy) — for scroll tracing.</summary>
        public readonly (ushort Dst, ushort Src, int Count, bool Copy)[] RecentBlockOps = new (ushort, ushort, int, bool)[64];
        /// <summary>Total block ops recorded into <see cref="RecentBlockOps"/> (index = count % 64).</summary>
        public long RecentBlockOpTotal { get; private set; }
        private bool _vblank;

        // Current active framebuffer geometry. Recomputed from the registers each
        // RenderFrame; the backing array is only re-allocated when the pixel size
        // actually changes (a mode switch), so the steady-state render path never
        // allocates.
        private int _fbWidth = ScreenWidth;
        private int _fbHeight = ScreenHeight;

        // Free-running frame counter that drives the cursor/flash blink cadence
        // (mirrors VICE's vdc.frame_counter — blink toggles every N frames).
        private int _frameCounter;

        // Simple frame pacing for the VBLANK flag + frame render cadence.
        private int _tickCounter;
        /// <summary>Ticks this chip expects per rendered frame.</summary>
        /// <remarks>
        /// PUBLIC because the machine has to know it. The VDC has no idea how often it is being
        /// ticked, so a machine that registers it at the CPU clock makes it render a full frame
        /// every 1000 CPU cycles — 985 frames a second on a C128, against the 60 it advertises.
        /// Register it at <c>TicksPerFrame * RefreshRate</c>, not at the CPU clock.
        /// </remarks>
        public const int TicksPerFrame = 1000;

        /// <summary>
        /// Construct a VDC mapped at <paramref name="startAddress"/> (typically
        /// <c>$D600</c> on the C128) with the given private video-RAM size.
        /// </summary>
        /// <param name="startAddress">Base address of the 2-byte external window.</param>
        /// <param name="vramSize">Private video RAM size in bytes (16384 = 8563, 65536 = 8568/DCR).</param>
        /// <param name="version">Chip version reported in status bits 0-2 (0 = early 8563).</param>
        /// <param name="name">Diagnostic name.</param>
        public MOS8563(uint startAddress = 0xD600, int vramSize = 16384, byte version = 0, string name = "MOS8563")
            : base(startAddress, 2, name)
        {
            _vram = new byte[vramSize];
            _vramMask = vramSize - 1;
            _version = (byte)(version & VersionMask);

            _displayBuffer = new uint[ScreenWidth * ScreenHeight];

            _capabilities = new DisplayCapabilities
            {
                Width = ScreenWidth,
                Height = ScreenHeight,
                ScaleFactor = 1,
                // Pixel-aspect factors so a host sizes the VDC framebuffer from the VDC's OWN
                // capabilities (640x200), NOT the machine's primary (VIC) [Machine] dimensions.
                // Without these a host that falls back to the primary size mis-sizes the 640x200 VDC
                // buffer and blanks to black. YFactor=2 renders the 200 physical lines at 640x400 so the
                // 80-column text keeps a readable aspect (mirrors the VIC's 200->400 line doubling).
                XFactor = 1,
                YFactor = 2,
                RefreshRate = 60.0,
                ColorDepth = 4,
                DisplayName = name,
                Type = DisplayType.Secondary,  // 80-column output is the C128's secondary display
                IsActive = false,
                Priority = 50,
                VideoMode = "80x25 Text",
                RenderingMode = DisplayRenderingMode.Frame
            };
        }

        /// <summary>The chip's private video RAM (not visible in the CPU address space).</summary>
        public ReadOnlySpan<byte> VideoRam => _vram;

        // ── Bus interface (the two external registers) ──

        /// <inheritdoc/>
        public override byte Read(uint address)
        {
            uint offset = (address - _startAddress) & 0x01;
            if (offset == ExtAddressStatus)
            {
                return BuildStatus();
            }
            return ReadData();
        }

        /// <inheritdoc/>
        public override void Write(uint address, byte value)
        {
            uint offset = (address - _startAddress) & 0x01;
            if (offset == ExtAddressStatus)
            {
                // Only the low 6 bits select a register (0-36); bits 6-7 are unused.
                _selectedRegister = (VdcRegister)(value & 0x3F);
            }
            else
            {
                WriteData(value);
            }
        }

        /// <summary>Side-effect-free read of the external window for the debugger.</summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>Status byte for <c>$D600</c>, or the selected register / VRAM byte for <c>$D601</c>.</returns>
        public byte PeekByte(uint address)
        {
            uint offset = (address - _startAddress) & 0x01;
            if (offset == ExtAddressStatus)
            {
                return BuildStatus();
            }
            if (_selectedRegister == VdcRegister.DR)
            {
                return _vram[_updateAddress & _vramMask];  // no auto-increment under peek
            }
            return _regs[_selectedRegister];
        }

        // ── Indirect data-register access ──

        private byte BuildStatus()
        {
            // Bit 7 always ready (we have no inter-register latency), bit 5 VBLANK,
            // bits 0-2 the chip version.
            byte status = (byte)(StatusReady | _version);
            if (_vblank)
            {
                status |= StatusVBlank;
            }
            return status;
        }

        private byte ReadData()
        {
            if (_selectedRegister == VdcRegister.DR)
            {
                byte data = _vram[_updateAddress & _vramMask];
                IncrementUpdateAddress();
                return data;
            }
            return _regs[_selectedRegister];
        }

        private void WriteData(byte value)
        {
            switch (_selectedRegister)
            {
                case VdcRegister.DR:
                    _vram[_updateAddress & _vramMask] = value;
                    _regs[VdcRegister.DR] = value;  // remember the fill byte
                    IncrementUpdateAddress();
                    break;

                case VdcRegister.UA_HI:
                    _regs[VdcRegister.UA_HI] = value;
                    _updateAddress = (ushort)((value << 8) | _regs[VdcRegister.UA_LO]);
                    break;

                case VdcRegister.UA_LO:
                    _regs[VdcRegister.UA_LO] = value;
                    _updateAddress = (ushort)((_regs[VdcRegister.UA_HI] << 8) | value);
                    break;

                case VdcRegister.BA_HI:
                    _regs[VdcRegister.BA_HI] = value;
                    _blockSource = (ushort)((value << 8) | _regs[VdcRegister.BA_LO]);
                    break;

                case VdcRegister.BA_LO:
                    _regs[VdcRegister.BA_LO] = value;
                    _blockSource = (ushort)((_regs[VdcRegister.BA_HI] << 8) | value);
                    break;

                case VdcRegister.WC:
                    _regs[VdcRegister.WC] = value;
                    ExecuteBlockOperation(value);
                    break;

                default:
                    _regs[_selectedRegister] = value;
                    break;
            }
        }

        private void IncrementUpdateAddress()
        {
            _updateAddress = (ushort)((_updateAddress + 1) & 0xFFFF);
            _regs[VdcRegister.UA_HI] = (byte)(_updateAddress >> 8);
            _regs[VdcRegister.UA_LO] = (byte)(_updateAddress & 0xFF);
        }

        private void IncrementBlockSource()
        {
            _blockSource = (ushort)((_blockSource + 1) & 0xFFFF);
            _regs[VdcRegister.BA_HI] = (byte)(_blockSource >> 8);
            _regs[VdcRegister.BA_LO] = (byte)(_blockSource & 0xFF);
        }

        /// <summary>
        /// Run a block fill or copy. The byte count is the value written to
        /// register 30 (a count of 0 means 256, the documented full-page case).
        /// Bit 7 of register 24 selects copy (set) versus fill (clear).
        /// </summary>
        private void ExecuteBlockOperation(byte count)
        {
            int n = count == 0 ? 256 : count;
            bool copy = (_regs[VdcRegister.VSS] & 0x80) != 0;
            // Debug counters (used by tests to confirm the console scroll issues VDC block copies).
            if (copy) { BlockCopyCount++; BlockCopyBytes += n; } else { BlockFillCount++; }
            RecentBlockOps[(int)(RecentBlockOpTotal % 64)] = (_updateAddress, _blockSource, n, copy);
            RecentBlockOpTotal++;

            if (copy)
            {
                for (int i = 0; i < n; i++)
                {
                    _vram[_updateAddress & _vramMask] = _vram[_blockSource & _vramMask];
                    IncrementUpdateAddress();
                    IncrementBlockSource();
                }
            }
            else
            {
                byte fill = _regs[VdcRegister.DR];
                for (int i = 0; i < n; i++)
                {
                    _vram[_updateAddress & _vramMask] = fill;
                    IncrementUpdateAddress();
                }
            }
        }

        // ── Scheduler tick: pace the VBLANK flag + render frames ──

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick) => Tick();

        /// <inheritdoc/>
        public override void Tick()
        {
            _tickCounter++;
            if (_tickCounter >= TicksPerFrame)
            {
                _tickCounter = 0;
                _frameCounter++;   // advances the cursor/flash blink phase
                RenderFrame();
                _vblank = true;
                HasFrame();
                VSync();
                RecordFrameRendered();
            }
            else if (_tickCounter >= TicksPerFrame * 9 / 10)
            {
                _vblank = true;   // blank for the last ~10% of the frame
            }
            else
            {
                _vblank = false;
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _regs.Reset();
            _selectedRegister = 0;
            _updateAddress = 0;
            _blockSource = 0;
            _vblank = false;
            _tickCounter = 0;
            _frameCounter = 0;
            for (int i = 0; i < _vram.Length; i++)
            {
                _vram[i] = 0;
            }
            ResetVideoChip();
        }

        // ── Best-effort 80x25 text renderer ──

        /// <summary>
        /// Render the current text screen into the ARGB framebuffer from the screen,
        /// attribute and character-definition pointers in VRAM, using the
        /// register-driven geometry (R1 columns, R6 rows, R9 scan-lines/char).
        /// </summary>
        /// <remarks>
        /// This is a per-frame text snapshot for the C128's secondary (80-column)
        /// display, not a cycle-exact rasteriser. The register/attribute decode
        /// follows the MOS 8563 datasheet behaviour as implemented in the VICE VDC
        /// core (vdc-draw.c <c>get_attr_char_data</c> + vdc.c geometry):
        ///
        /// - Screen RAM base = (R12 &lt;&lt; 8) | R13; one screen-code byte per cell.
        /// - Attribute RAM base = (R20 &lt;&lt; 8) | R21; one attribute byte per cell
        ///   when attribute mode is enabled (R25 bit 6). Low nibble = foreground
        ///   colour; bit 4 = flash/blink, bit 5 = underline, bit 6 = reverse,
        ///   bit 7 = alternate character set.
        /// - When attributes are off, the global R26 register supplies fg (high
        ///   nibble) and bg (low nibble).
        /// - Character-definition base = (R28 &lt;&lt; 8) &amp; 0xE000. Each glyph occupies
        ///   <c>bytes_per_char</c> bytes (16 for ≤16-line chars, 32 above), and the
        ///   alternate charset lives <c>0x100 * bytes_per_char</c> bytes further on.
        /// - Visible glyph height = (R9 &amp; 0x1F) + 1 scan-lines; rows beyond R23
        ///   (vertical character size) are blanked, the underline is forced at the
        ///   R29 scan-line, and the whole screen reverses when R24 bit 6 is set.
        /// - The cursor (R14/R15 position, R10/R11 start/end scan-line + blink rate
        ///   in R10 bits 5-6) reverses the cell it sits on.
        ///
        /// Blink/flash and the cursor blink are driven by a free-running frame
        /// counter so a long-lived host sees the editor cursor pulse. Smooth scroll
        /// (R24/R25 low bits), interlace (R8) and the bitmap/semi-graphics modes are
        /// deferred follow-ups — this path renders the standard 80x25 text screen.
        /// </remarks>
        public void RenderFrame()
        {
            // ── Geometry from the registers ──
            int columns = _regs[VdcRegister.HD];                 // R1  horizontal displayed
            int rows = _regs[VdcRegister.VD];                    // R6  vertical displayed

            // Display-enable / blank gate. A VDC that has not been programmed to display anything (no
            // displayed columns or rows — R1 or R6 = 0) is NOT driving a text screen. The reference VDC
            // blanks such a screen to the idle background colour; we must do the same rather than INVENT
            // an 80x25 screen and paint it from un-cleared VRAM. That invented-from-garbage path is what
            // produced the "blue noise" on the C128's VDC when CP/M runs on the 40-column VIC console and
            // never sets the VDC up. (When CP/M / BASIC 80-column DOES program the VDC, R1/R6 are the real
            // 80/25 and this gate is not taken, so the normal text render is unaffected.)
            if (columns < 1 || rows < 1)
            {
                BlankFramebuffer();
                return;
            }
            // Defensive clamp for an over-large (mis-)programmed geometry — keeps the framebuffer bounded
            // without inventing a screen from a ZERO geometry (which the gate above already handled).
            if (columns > MaxColumns)
            {
                columns = DefaultColumns;
            }
            if (rows > MaxRows)
            {
                rows = DefaultRows;
            }
            int charHeight = (_regs[VdcRegister.CTV] & 0x1F) + 1; // R9  scan-lines per char
            if (charHeight < 1 || charHeight > MaxCharHeight)
            {
                charHeight = DefaultCharHeight;
            }

            int width = columns * GlyphWidth;
            int height = rows * charHeight;
            uint[] buffer = EnsureFramebuffer(width, height);

            // ── Address / mode pointers ──
            int screenBase = (_regs[VdcRegister.DS_HI] << 8) | _regs[VdcRegister.DS_LO];
            int attrBase = (_regs[VdcRegister.AA_HI] << 8) | _regs[VdcRegister.AA_LO];
            // chargen_adr = (R28 << 8) & 0xE000  (VICE vdc-mem.c) — bits 5-7 of R28.
            int charBase = (_regs[VdcRegister.CB] << 8) & 0xE000;
            // bytes_per_char: 16 for glyphs up to 16 lines tall, 32 above (VICE vdc-mem.c).
            int bytesPerChar = charHeight <= 16 ? 16 : 32;
            int altCharOffset = 0x100 * bytesPerChar;

            bool attrEnable = (_regs[VdcRegister.HSS] & 0x40) != 0;   // R25 bit 6
            bool screenReverse = (_regs[VdcRegister.VSS] & 0x40) != 0; // R24 bit 6 (whole-screen reverse)
            int verticalCharSize = _regs[VdcRegister.CDV] & 0x1F;      // R23 — blank beyond this line
            int underlineLine = _regs[VdcRegister.UL] & 0x1F;          // R29 — underline scan-line

            int bg = _regs[VdcRegister.FG] & 0x0F;                 // R26 low nibble — background
            int fgDefault = (_regs[VdcRegister.FG] >> 4) & 0x0F;   // R26 high nibble — foreground

            // ── Cursor: position + blink + scan-line span ──
            int cursorAddr = (_regs[VdcRegister.CP_HI] << 8) | _regs[VdcRegister.CP_LO];
            int cursorCell = (cursorAddr - screenBase) & 0xFFFF;   // cell offset within the screen
            int cursorStart = _regs[VdcRegister.CM] & 0x1F;        // R10 bits 0-4 — start scan-line
            int cursorEnd = _regs[VdcRegister.CE] & 0x1F;          // R11 bits 0-4 — end scan-line
            int cursorMode = (_regs[VdcRegister.CM] >> 5) & 0x03;  // R10 bits 5-6 — blink rate
            bool cursorPhaseOn = CursorBlinkVisible(cursorMode);

            // ── Render every visible cell ──
            for (int row = 0; row < rows; row++)
            {
                for (int col = 0; col < columns; col++)
                {
                    int cell = row * columns + col;
                    byte screenCode = _vram[(screenBase + cell) & _vramMask];

                    int fg = fgDefault;
                    bool reverse = screenReverse;
                    bool underline = false;
                    bool blank = false;
                    bool altSet = false;
                    if (attrEnable)
                    {
                        byte attr = _vram[(attrBase + cell) & _vramMask];
                        fg = attr & AttrColorMask;
                        // VICE XORs the reverse attribute with the whole-screen reverse.
                        reverse = ((attr & AttrReverse) != 0) ^ screenReverse;
                        underline = (attr & AttrUnderline) != 0;
                        altSet = (attr & AttrAltCharset) != 0;
                        // Flash: the cell blanks to background on the "off" blink phase.
                        if ((attr & AttrFlash) != 0 && !AttributeBlinkVisible())
                        {
                            blank = true;
                        }
                    }

                    int glyphBase = charBase + screenCode * bytesPerChar + (altSet ? altCharOffset : 0);
                    bool isCursorCell = cell == cursorCell;

                    for (int line = 0; line < charHeight; line++)
                    {
                        // Glyph pixel bits for this scan-line, blanked beyond R23.
                        byte bits;
                        if (blank || line > verticalCharSize)
                        {
                            bits = 0x00;
                        }
                        else
                        {
                            bits = _vram[(glyphBase + line) & _vramMask];
                        }

                        // Underline: force a solid line at the R29 scan-line (it still
                        // obeys reverse/cursor below, matching VICE).
                        if (underline && line == underlineLine)
                        {
                            bits = 0xFF;
                        }

                        if (reverse)
                        {
                            bits = (byte)~bits;
                        }

                        // The cursor reverses the cell on the scan-lines it spans, on
                        // its visible blink phase.
                        if (isCursorCell && cursorPhaseOn && CursorCoversLine(line, cursorStart, cursorEnd))
                        {
                            bits = (byte)~bits;
                        }

                        int py = row * charHeight + line;
                        int rowBase = py * width + col * GlyphWidth;
                        for (int px = 0; px < GlyphWidth; px++)
                        {
                            int colorIndex = (bits & (0x80 >> px)) != 0 ? fg : bg;
                            buffer[rowBase + px] = VdcPalette.Colors[colorIndex];
                        }
                    }
                }
            }
        }

        // ── Render-path helpers ──

        /// <summary>
        /// Fill the framebuffer with the VDC's idle background colour (R26 low nibble). Used by the
        /// display-enable gate in <see cref="RenderFrame"/> when the VDC is not programmed to display a
        /// screen, so a not-displaying VDC shows a stable blank (matching the reference) instead of noise.
        /// Keeps the current framebuffer geometry — it does not resize on a blank frame.
        /// </summary>
        private void BlankFramebuffer()
        {
            uint background = VdcPalette.Colors[_regs[VdcRegister.FG] & 0x0F];
            uint[] buffer = EnsureFramebuffer(_fbWidth, _fbHeight);
            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] = background;
            }
        }

        /// <summary>
        /// Ensure the framebuffer matches the requested pixel geometry, re-allocating
        /// (and updating the advertised capabilities) only on an actual mode change so
        /// the steady-state render path never allocates.
        /// </summary>
        /// <param name="width">Required framebuffer width in pixels.</param>
        /// <param name="height">Required framebuffer height in pixels.</param>
        /// <returns>The (possibly re-allocated) framebuffer array.</returns>
        private uint[] EnsureFramebuffer(int width, int height)
        {
            if (_displayBuffer is null || _fbWidth != width || _fbHeight != height)
            {
                _displayBuffer = new uint[width * height];
                _fbWidth = width;
                _fbHeight = height;
                _capabilities.Width = width;
                _capabilities.Height = height;
            }
            return _displayBuffer;
        }

        /// <summary>
        /// True when the per-cell flash (blink) attribute is currently on its visible
        /// phase. VICE blinks the flash attribute roughly every 16 frames; we mirror
        /// that off the free-running frame counter.
        /// </summary>
        /// <returns><see langword="true"/> when flashing cells are shown this frame.</returns>
        private bool AttributeBlinkVisible() => (_frameCounter & 0x10) != 0;

        /// <summary>
        /// Resolve whether the cursor is on its visible blink phase for the current
        /// R10 cursor mode (bits 5-6): 0 = solid (always on), 1 = invisible,
        /// 2 = blink fast (~1/16 frames), 3 = blink slow (~1/32 frames).
        /// </summary>
        /// <param name="cursorMode">The two-bit cursor mode from R10 bits 5-6.</param>
        /// <returns><see langword="true"/> when the cursor is drawn this frame.</returns>
        private bool CursorBlinkVisible(int cursorMode)
        {
            switch (cursorMode)
            {
                case 0: return true;                       // non-blink, always on
                case 1: return false;                      // cursor disabled
                case 2: return (_frameCounter & 0x10) != 0; // fast blink
                default: return (_frameCounter & 0x20) != 0; // slow blink
            }
        }

        /// <summary>
        /// True when the given glyph scan-line falls inside the cursor's start/end
        /// span. Handles the wrap-around case (start &gt; end) exactly as the VDC does
        /// (the cursor spans from start to the bottom and wraps to the top through
        /// end), matching VICE's cursor test.
        /// </summary>
        /// <param name="line">Glyph scan-line being drawn.</param>
        /// <param name="start">Cursor start scan-line (R10 bits 0-4).</param>
        /// <param name="end">Cursor end scan-line (R11 bits 0-4).</param>
        /// <returns><see langword="true"/> when the cursor covers this scan-line.</returns>
        private static bool CursorCoversLine(int line, int start, int end)
        {
            if (start == end)
            {
                return line == start;
            }
            if (start < end)
            {
                return line >= start && line <= end;
            }
            // Wrap-around: start > end → cover [start, bottom] ∪ [top, end].
            return line >= start || line <= end;
        }
    }
}
