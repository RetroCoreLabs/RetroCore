//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The tables of what each variant can do are from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/video/mc6845.cpp
//   license:BSD-3-Clause, copyright-holders:Wilbert Pol, Nigel Barnes
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Motorola.Video.MC6845
{
    /// <summary>Named delegate raised when one of the CRTC's output pins (HSYNC, VSYNC, DISPEN, CURSOR) changes level.</summary>
    /// <param name="level"><c>true</c> when the pin is asserted (high), <c>false</c> when deasserted.</param>
    public delegate void CrtcLineSignal(bool level);

    /// <summary>Named delegate raised once per frame, right after the vertical counters wrap back to the top of the display.</summary>
    public delegate void CrtcFrameEvent();

    /// <summary>
    /// Motorola MC6845 (and pin-compatible 6545 / HD6845 / SY6845) CRT Controller.
    /// </summary>
    /// <remarks>
    /// The 6845 is a pure timing and address generator: it produces the horizontal
    /// and vertical sync pulses, the display-enable window, the cursor strobe, and
    /// the refresh memory address (MA0-MA13) + raster address (RA0-RA4) that the
    /// host's video circuitry uses to fetch and shift out pixels. The 6845 itself
    /// generates NO pixels and has NO character ROM — pixel generation belongs to
    /// whatever sits downstream (on the BBC Micro that is the Video ULA for bitmap
    /// modes and the SAA5050 for MODE 7 teletext; on an IBM PC it is the MDA/CGA
    /// attribute logic and font ROM).
    ///
    /// This is a clean, datasheet-pure port. It is deliberately NOT the legacy
    /// Emulated.HW MC6845, which had the entire IBM PC MDA/CGA video card (fixed
    /// 0xB0000/0xB8000 frame buffers, IBM font ROM, CGA palettes, pixel rendering)
    /// welded onto the CRTC — none of which is part of a 6845 and none of which is
    /// reusable across machines.
    ///
    /// Timing model: a self-clocked character-clock finite state machine. The host
    /// calls <see cref="Tick"/> once per character clock (CLK pin). Internally the
    /// chip walks the standard 6845 counter cascade — horizontal character counter
    /// (0..R0), raster counter (0..R9), character-row counter (0..R4) plus the
    /// R5 vertical-total-adjust scanlines — and asserts the sync/display/cursor
    /// outputs as each counter crosses the matching programmed register. This
    /// replaces the MAME mc6845.c reference's dependency on MAME's screen/timer
    /// subsystem with explicit counters so it stands alone.
    ///
    /// References:
    ///  - http://www.tinyvga.com/6845 (register reference)
    ///  - http://www.6502.org/users/andre/hwinfo/crtc/diffs.html (variant diffs)
    ///  - MAME mc6845.c by Nicola Salmoria and the MAME Team (register masks,
    ///    capability tables, cursor-blink logic).
    ///  - https://en.wikipedia.org/wiki/Motorola_6845
    /// </remarks>
    // NOTE on Cli chip-browser decoration (retrocore-chip-cli-decoration skill):
    // The MC6845 uses INDIRECT register access — a two-port window (even bus offset =
    // address register, odd = data register) that opens the 18 internal registers
    // R0-R17 behind an address latch. The flat map shows the two ports, the indirect map
    // the 18 registers, whichever one the address latch has picked and whether or not a
    // program can read it back. The light-pen registers (R16/R17)
    // have a read side effect (clearing the latch) which PeekByte avoids.
    [Chip(2_000_000,
        Name = "MC6845 CRTC",
        Description = "CRT Controller — programmable video timing + refresh address generator (no pixel/font logic)",
        Manufacturer = "Motorola",
        PartNumber = "MC6845",
        Year = 1977)]
    [ChipRegisterMap(typeof(CrtcPort))]
    [ChipIndirectRegisterMap(typeof(CrtcRegister), RegionName = "Internal registers")]
    public class MC6845CRTC : ChipBase, IMemoryDevice, IIndirectRegisterFile
    {
        // ── Capability tables (indexed by CrtcVariant) ───────────────────────────
        // Mirrors the MAME mc6845.c tables. Order MUST match the CrtcVariant enum:
        // MC6845, MC6845_1, C6545_1, R6545_1, H46505, HD6845, SY6545_1.

        /// <summary>Whether R12/R13 (display start address) read back their value (true) or read as 0 (false).</summary>
        private static readonly bool[] SupportsDispStartAddrRead = { true, true, false, false, false, false, false };

        /// <summary>Whether R3 bits 4-7 program the VSYNC width (true) or VSYNC is a fixed 16 scanlines (false).</summary>
        private static readonly bool[] SupportsVertSyncWidth = { false, true, true, true, false, true, true };

        /// <summary>Whether the status register exposes the D5 VBLANK bit (6545-class parts only).</summary>
        private static readonly bool[] SupportsStatusD5 = { false, false, true, true, false, false, true };

        /// <summary>Whether the status register exposes the D6 light-pen-latched bit (6545-class parts only).</summary>
        private static readonly bool[] SupportsStatusD6 = { false, false, true, true, false, false, true };

        /// <summary>Whether the status register exposes the D7 update-ready bit (R6545-1 / SY6545-1 only).</summary>
        private static readonly bool[] SupportsStatusD7 = { false, false, false, true, false, false, true };

        // ── Register file (R0-R17) ───────────────────────────────────────────────
        private byte _horizTotal;        // R0
        private byte _horizDisplayed;    // R1
        private byte _horizSyncPos;      // R2
        private byte _syncWidths;        // R3 (low nibble = HSYNC chars, high nibble = VSYNC lines)
        private byte _vertTotal;         // R4 (7-bit)
        private byte _vertTotalAdjust;   // R5 (5-bit)
        private byte _vertDisplayed;     // R6 (7-bit)
        private byte _vertSyncPos;       // R7 (7-bit)
        private byte _interlaceMode;     // R8
        private byte _maxRasterAddr;     // R9 (5-bit)
        private byte _cursorStart;       // R10 (bits 0-4 start raster, bits 5-6 blink mode)
        private byte _cursorEnd;         // R11 (5-bit)
        private ushort _dispStartAddr;   // R12/R13 (14-bit)
        private ushort _cursorAddr;      // R14/R15 (14-bit)
        private ushort _lightPenAddr;    // R16/R17 (14-bit, read-only capture)

        private byte _addressLatch;      // currently selected register index (0x00-0x1F)
        private bool _lightPenLatched;

        // ── Live timing counters ─────────────────────────────────────────────────
        private int _charCounter;        // horizontal character position, 0..R0
        private int _rasterCounter;      // RA, scanline within the current char row, 0..R9
        private int _rowCounter;         // character-row index within the frame, 0..R4
        private int _hsyncWidthCounter;  // chars elapsed since HSYNC asserted
        private int _vsyncWidthCounter;  // scanlines elapsed since VSYNC asserted
        private bool _inVertAdjust;      // true while running the R5 vertical-total-adjust scanlines
        private int _vertAdjustCounter;  // scanlines elapsed in the adjust phase

        private ushort _lineStartAddr;   // MA latched at the start of the current character row
        private ushort _memoryAddress;   // MA presented on MA0-MA13 for the current character

        // ── Output pin state ─────────────────────────────────────────────────────
        private bool _hDisplayActive;    // horizontal display window (charCounter < R1)
        private bool _vDisplayActive;    // vertical display window (rowCounter < R6)
        private bool _hsync;
        private bool _vsync;
        private bool _displayEnable;     // DISPEN pin = hDisplay AND vDisplay
        private bool _cursorActive;      // CURSOR pin

        // ── Cursor blink ─────────────────────────────────────────────────────────
        private byte _cursorBlinkCount;  // incremented once per frame
        private bool _cursorBlinkState;  // gated on/off by the R10 blink mode

        private readonly CrtcVariant _variant;
        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        /// <summary>Raised whenever the HSYNC output pin changes level.</summary>
        public event CrtcLineSignal? OnHSync;

        /// <summary>Raised whenever the VSYNC output pin changes level. On the BBC Micro this is wired to the system VIA CA1 (the vertical-sync interrupt the OS waits on).</summary>
        public event CrtcLineSignal? OnVSync;

        /// <summary>Raised whenever the DISPEN (display enable) output pin changes level.</summary>
        public event CrtcLineSignal? OnDisplayEnable;

        /// <summary>Raised whenever the CURSOR output pin changes level.</summary>
        public event CrtcLineSignal? OnCursor;

        /// <summary>Raised once per frame after the vertical counters wrap to the top of the display. The downstream video chip uses this to begin a new field.</summary>
        public event CrtcFrameEvent? OnFrameComplete;

        /// <summary>
        /// Construct a CRTC mapped at a small memory window (the 6845 decodes only
        /// A0 within whatever block the host allocates it — even offset = address
        /// register, odd offset = data register).
        /// </summary>
        /// <param name="startAddress">Base bus address of the chip (e.g. 0xFE00 for the BBC Micro CRTC).</param>
        /// <param name="length">Bytes claimed by the chip on the bus (the BBC maps the 6845 across an 8-byte mirror block, so pass 8; register selection always uses only A0).</param>
        /// <param name="variant">Which member of the 6845 family to emulate (default plain MC6845). The BBC Micro uses <see cref="CrtcVariant.HD6845"/>.</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public MC6845CRTC(uint startAddress, uint length, CrtcVariant variant = CrtcVariant.MC6845, string name = "MC6845 CRTC")
        {
            Name = name;
            _variant = variant;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;
            Reset();
        }

        // ── Public timing surface (read by the downstream video chip) ────────────

        /// <summary>Current value on the MA0-MA13 refresh-address pins (14-bit). The video circuitry combines this with <see cref="RowAddress"/> to fetch display bytes.</summary>
        public ushort MemoryAddress => _memoryAddress;

        /// <summary>Current value on the RA0-RA4 raster-address pins (scanline within the character row, 0..R9).</summary>
        public byte RowAddress => (byte)_rasterCounter;

        /// <summary>The programmed 14-bit display start address (R12/R13).</summary>
        public ushort DisplayStartAddress => _dispStartAddr;

        /// <summary>The programmed 14-bit cursor address (R14/R15).</summary>
        public ushort CursorAddress => _cursorAddr;

        /// <summary>Current DISPEN (display-enable) pin level — true inside the active display window.</summary>
        public bool DisplayEnabled => _displayEnable;

        /// <summary>Current vertical display-window level — true while the row counter is inside the displayed rows (R6), false during vertical blanking. Downstream video cards build their status-register VBLANK bit from this.</summary>
        public bool VerticalDisplayActive => _vDisplayActive;

        /// <summary>Current horizontal display-window level — true while the character counter is inside the displayed characters (R1), false during horizontal blanking.</summary>
        public bool HorizontalDisplayActive => _hDisplayActive;

        /// <summary>Current HSYNC pin level.</summary>
        public bool HSyncActive => _hsync;

        /// <summary>Current VSYNC pin level.</summary>
        public bool VSyncActive => _vsync;

        /// <summary>Current CURSOR pin level.</summary>
        public bool CursorActive => _cursorActive;

        /// <summary>Number of displayed character rows (R6) — convenience for the video path.</summary>
        public int VerticalDisplayed => _vertDisplayed;

        /// <summary>Number of displayed characters per row (R1) — convenience for the video path.</summary>
        public int HorizontalDisplayed => _horizDisplayed;

        /// <summary>
        /// Character position of the horizontal sync pulse (R2), which sets where the picture sits
        /// sideways.
        /// </summary>
        public int HorizontalSyncPosition => _horizSyncPos;

        /// <summary>Scanlines per character row (R9 + 1) — convenience for the video path.</summary>
        public int ScanlinesPerRow => _maxRasterAddr + 1;

        /// <summary>Raw interlace / skew register (R8). Bits 0-1 select the interlace mode (3 = interlace sync + video addressing); bits 6-7 are the cursor display-delay skew.</summary>
        public byte InterlaceMode => _interlaceMode;

        /// <summary>Cursor start raster line within the character row (R10 bits 0-4) — the first scanline the cursor block covers.</summary>
        public byte CursorStartLine => (byte)(_cursorStart & 0x1F);

        /// <summary>Cursor end raster line within the character row (R11 bits 0-4) — the last scanline the cursor block covers.</summary>
        public byte CursorEndLine => (byte)(_cursorEnd & 0x1F);

        /// <summary>Current cursor blink phase (gated by the R10 bits 5-6 blink mode and the per-frame blink counter). True while the cursor is in its visible phase.</summary>
        public bool CursorBlinkOn => _cursorBlinkState;

        // ── Register access (called by the host's I/O decode / Sheila dispatcher) ─

        /// <summary>Write the address register — selects which of R0-R17 the data register accesses (low 5 bits).</summary>
        /// <param name="index">Register number 0x00-0x1F.</param>
        public void SelectRegister(byte index)
        {
            _addressLatch = (byte)(index & 0x1F);
        }

        /// <summary>The currently selected register index (low 5 bits) — exposed for debugging / the chip CLI.</summary>
        public byte SelectedRegister => _addressLatch;

        /// <summary>Write the data register — stores into the register currently selected by <see cref="SelectRegister"/>, applying the per-register write mask.</summary>
        /// <param name="value">Byte to store.</param>
        public void WriteRegister(byte value)
        {
            switch ((CrtcRegister)_addressLatch)
            {
                case CrtcRegister.HorizontalTotal: _horizTotal = value; break;
                case CrtcRegister.HorizontalDisplayed: _horizDisplayed = value; break;
                case CrtcRegister.HorizontalSyncPosition: _horizSyncPos = value; break;
                case CrtcRegister.SyncWidths: _syncWidths = value; break;
                case CrtcRegister.VerticalTotal: _vertTotal = (byte)(value & 0x7F); break;
                case CrtcRegister.VerticalTotalAdjust: _vertTotalAdjust = (byte)(value & 0x1F); break;
                case CrtcRegister.VerticalDisplayed: _vertDisplayed = (byte)(value & 0x7F); break;
                case CrtcRegister.VerticalSyncPosition: _vertSyncPos = (byte)(value & 0x7F); break;
                case CrtcRegister.InterlaceMode: _interlaceMode = value; break;
                case CrtcRegister.MaxRasterAddress: _maxRasterAddr = (byte)(value & 0x1F); break;
                case CrtcRegister.CursorStart: _cursorStart = (byte)(value & 0x7F); break;
                case CrtcRegister.CursorEnd: _cursorEnd = (byte)(value & 0x1F); break;
                // R12/R13 hold the 14-bit display start address (top 6 bits + low 8).
                case CrtcRegister.DisplayStartAddressHigh:
                    _dispStartAddr = (ushort)(((value & 0x3F) << 8) | (_dispStartAddr & 0x00FF));
                    break;
                case CrtcRegister.DisplayStartAddressLow:
                    _dispStartAddr = (ushort)((_dispStartAddr & 0x3F00) | value);
                    break;
                // R14/R15 hold the 14-bit cursor address.
                case CrtcRegister.CursorAddressHigh:
                    _cursorAddr = (ushort)(((value & 0x3F) << 8) | (_cursorAddr & 0x00FF));
                    break;
                case CrtcRegister.CursorAddressLow:
                    _cursorAddr = (ushort)((_cursorAddr & 0x3F00) | value);
                    break;
                // R16/R17 are read-only (light pen) — writes are ignored.
                default:
                    break;
            }
        }

        /// <summary>Read the data register — returns the register currently selected by <see cref="SelectRegister"/>.</summary>
        /// <remarks>
        /// R0-R11 are write-only and read back as 0. R12/R13 read back only on the
        /// variants that support it. R14/R15 always read back. Reading R16 or R17
        /// returns the light-pen capture and clears the light-pen-latched flag.
        /// </remarks>
        /// <returns>The selected register's value, or 0 for write-only registers.</returns>
        public byte ReadRegister()
        {
            switch ((CrtcRegister)_addressLatch)
            {
                case CrtcRegister.DisplayStartAddressHigh:
                    return SupportsDispStartAddrRead[(int)_variant] ? (byte)((_dispStartAddr >> 8) & 0x3F) : (byte)0;
                case CrtcRegister.DisplayStartAddressLow:
                    return SupportsDispStartAddrRead[(int)_variant] ? (byte)(_dispStartAddr & 0xFF) : (byte)0;
                case CrtcRegister.CursorAddressHigh:
                    return (byte)((_cursorAddr >> 8) & 0x3F);
                case CrtcRegister.CursorAddressLow:
                    return (byte)(_cursorAddr & 0xFF);
                case CrtcRegister.LightPenHigh:
                    _lightPenLatched = false;
                    return (byte)((_lightPenAddr >> 8) & 0x3F);
                case CrtcRegister.LightPenLow:
                    _lightPenLatched = false;
                    return (byte)(_lightPenAddr & 0xFF);
                default:
                    // R0-R11 are write-only.
                    return 0x00;
            }
        }

        /// <summary>
        /// The LPSTB pin: a light pen strobe latches a refresh address into R16/R17.
        /// </summary>
        /// <remarks>
        /// The chip latches the refresh address the beam is at when the strobe arrives. A machine
        /// that does not run the chip's raster passes that address here.
        /// </remarks>
        /// <param name="refreshAddress">
        /// The 14-bit refresh address to latch.
        /// </param>
        public void StrobeLightPen(int refreshAddress)
        {
            _lightPenAddr = (ushort)(refreshAddress & 0x3FFF);
            _lightPenLatched = true;
        }

        /// <summary>Read the status register (6545-class parts). Plain MC6845 / HD6845 have no status register and return 0.</summary>
        /// <remarks>
        /// Bit 5 = VBLANK (display disabled vertically), bit 6 = light-pen latched,
        /// bit 7 = update ready. Each bit only appears on the variants whose
        /// capability table entry is set.
        /// </remarks>
        /// <returns>The status byte.</returns>
        public byte ReadStatus()
        {
            byte status = 0x00;
            if (SupportsStatusD5[(int)_variant] && !_vDisplayActive)
                status |= 0x20;
            if (SupportsStatusD6[(int)_variant] && _lightPenLatched)
                status |= 0x40;
            if (SupportsStatusD7[(int)_variant])
                status |= 0x80; // update-ready: transparent-mode handshake not modelled, report ready
            return status;
        }

        /// <summary>
        /// Latch the current refresh address into the light-pen registers (R16/R17),
        /// simulating the LO→HI edge on the LPSTB pin. The host calls this when its
        /// light-pen / cursor-strobe hardware fires.
        /// </summary>
        public void AssertLightPen()
        {
            _lightPenAddr = _memoryAddress;
            _lightPenLatched = true;
        }

        // ── Timing FSM ───────────────────────────────────────────────────────────

        /// <inheritdoc/>
        /// <remarks>
        /// One call = one character clock (the CLK pin). The host drives this at the
        /// CRTC's character-clock rate (e.g. 1 MHz for the BBC MODE 7, 2 MHz for the
        /// bitmap modes). With an unprogrammed register file (R0 = 0) the chip stays
        /// idle — real software always programs R0-R9 before expecting timing.
        /// </remarks>
        public override void Tick()
        {
            if (!IsEnabled || _horizTotal == 0)
                return;

            // Present the refresh address for the current character (only meaningful
            // inside the horizontal display window, but the counter runs regardless).
            _memoryAddress = (ushort)((_lineStartAddr + _charCounter) & 0x3FFF);

            UpdateCursorPin();

            // HSYNC: deassert once the programmed width has elapsed.
            if (_hsync)
            {
                _hsyncWidthCounter++;
                int hsyncWidth = _syncWidths & 0x0F;
                if (hsyncWidth == 0) hsyncWidth = 16;
                if (_hsyncWidthCounter >= hsyncWidth)
                    SetHSync(false);
            }

            // Horizontal display window closes when we reach R1.
            if (_charCounter == _horizDisplayed)
                SetHDisplay(false);

            // HSYNC asserts when we reach R2.
            if (_charCounter == _horizSyncPos && !_hsync)
            {
                _hsyncWidthCounter = 0;
                SetHSync(true);
            }

            // Advance the horizontal character counter; wrap at R0 (line length = R0 + 1).
            if (_charCounter >= _horizTotal)
            {
                _charCounter = 0;
                SetHDisplay(true);
                AdvanceScanline();
            }
            else
            {
                _charCounter++;
            }
        }

        /// <summary>Advance the vertical counters at the end of one scanline.</summary>
        private void AdvanceScanline()
        {
            // VSYNC width is counted in scanlines.
            if (_vsync)
            {
                _vsyncWidthCounter++;
                int vsyncWidth = SupportsVertSyncWidth[(int)_variant] ? (_syncWidths >> 4) & 0x0F : 16;
                if (vsyncWidth == 0) vsyncWidth = 16;
                if (_vsyncWidthCounter >= vsyncWidth)
                    SetVSync(false);
            }

            // Vertical-total-adjust phase: R5 extra scanlines after the last full row.
            if (_inVertAdjust)
            {
                _vertAdjustCounter++;
                if (_vertAdjustCounter >= _vertTotalAdjust)
                {
                    StartNewFrame();
                    return;
                }
                _rasterCounter++;
                return;
            }

            // Inside a character row: just step the raster counter until R9.
            if (_rasterCounter < _maxRasterAddr)
            {
                _rasterCounter++;
                return;
            }

            // End of a character row: reset raster, advance MA row base, step the row.
            _rasterCounter = 0;
            _lineStartAddr = (ushort)((_lineStartAddr + _horizDisplayed) & 0x3FFF);

            if (_rowCounter >= _vertTotal)
            {
                // Last full character row done — run the adjust scanlines, or if
                // there are none, start the next frame immediately.
                if (_vertTotalAdjust > 0)
                {
                    _inVertAdjust = true;
                    _vertAdjustCounter = 0;
                }
                else
                {
                    StartNewFrame();
                }
            }
            else
            {
                EnterRow(_rowCounter + 1);
            }
        }

        /// <summary>Apply the per-row vertical comparisons (display-end at R6, VSYNC start at R7) when the row counter changes.</summary>
        private void EnterRow(int row)
        {
            _rowCounter = row;

            if (row == _vertDisplayed)
                SetVDisplay(false);

            if (row == _vertSyncPos && !_vsync)
            {
                _vsyncWidthCounter = 0;
                SetVSync(true);
            }
        }

        /// <summary>Reset the vertical state at the top of a field, re-latch the display start address, and advance the cursor blink.</summary>
        private void StartNewFrame()
        {
            _inVertAdjust = false;
            _vertAdjustCounter = 0;
            _rasterCounter = 0;
            _lineStartAddr = _dispStartAddr;
            _memoryAddress = _dispStartAddr;

            SetVDisplay(true);
            UpdateCursorBlink();

            // Row 0 vertical comparisons (covers the corner cases R6 == 0 / R7 == 0).
            EnterRow(0);

            OnFrameComplete?.Invoke();
        }

        // ── Output-pin edge helpers (fire events only on a real transition) ──────

        private void SetHSync(bool level)
        {
            if (_hsync == level) return;
            _hsync = level;
            OnHSync?.Invoke(level);
        }

        private void SetVSync(bool level)
        {
            if (_vsync == level) return;
            _vsync = level;
            OnVSync?.Invoke(level);
        }

        private void SetHDisplay(bool active)
        {
            if (_hDisplayActive == active) return;
            _hDisplayActive = active;
            UpdateDisplayEnable();
        }

        private void SetVDisplay(bool active)
        {
            if (_vDisplayActive == active) return;
            _vDisplayActive = active;
            UpdateDisplayEnable();
        }

        private void UpdateDisplayEnable()
        {
            bool de = _hDisplayActive && _vDisplayActive;
            if (de == _displayEnable) return;
            _displayEnable = de;
            OnDisplayEnable?.Invoke(de);
        }

        /// <summary>Recompute the CURSOR pin for the current character and fire on edge.</summary>
        private void UpdateCursorPin()
        {
            int cursorStartRas = _cursorStart & 0x1F;
            bool active = _cursorBlinkState
                          && _displayEnable
                          && _memoryAddress == _cursorAddr
                          && _rasterCounter >= cursorStartRas
                          && _rasterCounter <= (_cursorEnd & 0x1F);

            if (active == _cursorActive) return;
            _cursorActive = active;
            OnCursor?.Invoke(active);
        }

        /// <summary>Advance the once-per-frame cursor blink state per the R10 blink-mode bits.</summary>
        private void UpdateCursorBlink()
        {
            byte last = _cursorBlinkCount;
            _cursorBlinkCount++;

            // Bits 5-6 of R10: 00 = solid on, 01 = off, 10 = blink 1/16, 11 = blink 1/32.
            switch (_cursorStart & 0x60)
            {
                case 0x00:
                    _cursorBlinkState = true;
                    break;
                case 0x20:
                    _cursorBlinkState = false;
                    break;
                case 0x40:
                    if ((last & 0x10) != (_cursorBlinkCount & 0x10))
                        _cursorBlinkState = !_cursorBlinkState;
                    break;
                case 0x60:
                    if ((last & 0x20) != (_cursorBlinkCount & 0x20))
                        _cursorBlinkState = !_cursorBlinkState;
                    break;
            }
        }

        // ── ChipBase ─────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            // The datasheet says the internal registers other than status are NOT
            // affected by reset; all output pins go low. We zero the registers here
            // for a deterministic power-on state (machines program them at boot).
            _horizTotal = _horizDisplayed = _horizSyncPos = _syncWidths = 0;
            _vertTotal = _vertTotalAdjust = _vertDisplayed = _vertSyncPos = 0;
            _interlaceMode = _maxRasterAddr = _cursorStart = _cursorEnd = 0;
            _dispStartAddr = _cursorAddr = _lightPenAddr = 0;
            _addressLatch = 0;
            _lightPenLatched = false;

            _charCounter = _rasterCounter = _rowCounter = 0;
            _hsyncWidthCounter = _vsyncWidthCounter = 0;
            _inVertAdjust = false;
            _vertAdjustCounter = 0;
            _lineStartAddr = _memoryAddress = 0;

            _hDisplayActive = true;
            _vDisplayActive = true;
            _hsync = _vsync = false;
            _displayEnable = true;
            _cursorActive = false;
            _cursorBlinkCount = 0;
            _cursorBlinkState = true;
        }

        // ── IMemoryDevice ────────────────────────────────────────────────────────
        // A0 (the low address bit) selects the register: even = address register,
        // odd = data register. The BBC maps the chip at $FE00-$FE07 and only A0
        // matters within that block.

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            // A0 = 0 → status register (6545 parts) / 0 on plain 6845; A0 = 1 → data.
            return (address & 1) == 0 ? ReadStatus() : ReadRegister();
        }

        /// <inheritdoc/>
        public override byte PeekByte(uint address)
        {
            // Side-effect-free debug read: status has no side effects; the data path
            // would clear the light-pen latch on R16/R17, so peek the raw values.
            if ((address & 1) == 0)
                return ReadStatus();

            switch ((CrtcRegister)_addressLatch)
            {
                case CrtcRegister.DisplayStartAddressHigh:
                    return SupportsDispStartAddrRead[(int)_variant] ? (byte)((_dispStartAddr >> 8) & 0x3F) : (byte)0;
                case CrtcRegister.DisplayStartAddressLow:
                    return SupportsDispStartAddrRead[(int)_variant] ? (byte)(_dispStartAddr & 0xFF) : (byte)0;
                case CrtcRegister.CursorAddressHigh:
                    return (byte)((_cursorAddr >> 8) & 0x3F);
                case CrtcRegister.CursorAddressLow:
                    return (byte)(_cursorAddr & 0xFF);
                case CrtcRegister.LightPenHigh:
                    return (byte)((_lightPenAddr >> 8) & 0x3F);
                case CrtcRegister.LightPenLow:
                    return (byte)(_lightPenAddr & 0xFF);
                default:
                    return 0x00;
            }
        }

        /// <summary>
        /// What one of the registers R0 to R17 holds, whether or not a program can read it. Selects nothing and leaves
        /// the light pen flag as it is.
        /// </summary>
        /// <param name="index">
        /// Register number, 0 to 17.
        /// </param>
        /// <returns>
        /// The stored value; 0 for a number with no register.
        /// </returns>
        public byte PeekRegister(int index)
        {
            switch ((CrtcRegister)index)
            {
                case CrtcRegister.HorizontalTotal: return _horizTotal;
                case CrtcRegister.HorizontalDisplayed: return _horizDisplayed;
                case CrtcRegister.HorizontalSyncPosition: return _horizSyncPos;
                case CrtcRegister.SyncWidths: return _syncWidths;
                case CrtcRegister.VerticalTotal: return _vertTotal;
                case CrtcRegister.VerticalTotalAdjust: return _vertTotalAdjust;
                case CrtcRegister.VerticalDisplayed: return _vertDisplayed;
                case CrtcRegister.VerticalSyncPosition: return _vertSyncPos;
                case CrtcRegister.InterlaceMode: return _interlaceMode;
                case CrtcRegister.MaxRasterAddress: return _maxRasterAddr;
                case CrtcRegister.CursorStart: return _cursorStart;
                case CrtcRegister.CursorEnd: return _cursorEnd;
                case CrtcRegister.DisplayStartAddressHigh: return (byte)(_dispStartAddr >> 8);
                case CrtcRegister.DisplayStartAddressLow: return (byte)_dispStartAddr;
                case CrtcRegister.CursorAddressHigh: return (byte)(_cursorAddr >> 8);
                case CrtcRegister.CursorAddressLow: return (byte)_cursorAddr;
                case CrtcRegister.LightPenHigh: return (byte)(_lightPenAddr >> 8);
                case CrtcRegister.LightPenLow: return (byte)_lightPenAddr;
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            return channel == 0 ? PeekRegister(registerIndex) : (byte)0;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if ((address & 1) == 0)
                SelectRegister(value);
            else
                WriteRegister(value);
        }
    }
}
