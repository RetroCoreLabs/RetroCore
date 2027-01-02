//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Motorola.Video.MC6845;
using RetroCore.Chips.Mullard;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>Named delegate the video output uses to fetch one screen-RAM byte (15-bit address into the 32 KB main RAM).</summary>
    /// <param name="address">15-bit address (0..0x7FFF) into main RAM.</param>
    /// <returns>The byte at that address.</returns>
    public delegate byte BbcScreenByteRead(uint address);

    /// <summary>Named delegate the video output uses to read the current screen-size index (0-3) from the system-VIA addressable latch bits 4-5.</summary>
    /// <returns>Screen-size index 0-3, selecting the screen-wrap length.</returns>
    public delegate int BbcScreenSizeIndex();

    /// <summary>
    /// The BBC Micro's composite video output — the single <see cref="IDisplayChip"/>
    /// the host pulls frames from. It routes between the two BBC video paths each
    /// frame based on the Video ULA's teletext bit:
    ///  - MODE 7 (teletext): delegates to the <see cref="SAA5050"/> and copies its
    ///    rendered field into the shared framebuffer.
    ///  - MODES 0-6 (bitmap): walks the screen the way the MC6845 + Video ULA do,
    ///    decoding each display byte into pixels.
    /// </summary>
    /// <remarks>
    /// Why a single composite chip rather than swapping the machine's
    /// <c>Display</c>: the host reads <c>IGraphicsMachine.Display</c> once and renders
    /// from it forever, and at power-on the ULA control register is 0 (bitmap, not
    /// teletext), so a "return whichever chip is active" property could never match a
    /// host that caches the reference. One stable composite owns one framebuffer and
    /// one <see cref="DisplayChipBase.HasNewFrame"/> latch.
    ///
    /// Bitmap addressing (The Advanced User Guide for the BBC Microcomputer, chapters 18 and 19 and the
    /// part on the addressable latch of the system VIA): the 6845 gives a refresh address <c>MA</c> for each
    /// character cell and a line <c>RA</c> within the character row. The three low bits of <c>RA</c> are the
    /// low bits of the memory address and <c>MA</c> bits 0-11 the twelve above them, which covers the
    /// 32 KB RAM. An address that ran past the end of the RAM has <c>MA</c> bit 12 set; an adder then puts
    /// the start of the screen on top, chosen by latch bits 4 and 5. That is how the hardware scrolls.
    /// With <c>MA</c> bit 13 set the ten low bits address the 1 KB of MODE 7 at $7C00 instead.
    ///
    /// The native bitmap (display columns x display lines, from CRTC R1 / R6 / R9) is
    /// rendered into a scratch buffer then nearest-neighbour scaled to the fixed
    /// 640 x 500 framebuffer, so every BBC mode fills the window regardless of its
    /// native geometry and the shared MODE 7 buffer size never changes.
    ///
    /// Not modelled: a field that shows teletext lines below bitmap lines. The teletext lines of it are black.
    /// </remarks>
    // The video path of the board as one part, not one chip: no maker, part number or year is stated.
    // The chips it names: The Advanced User Guide for the BBC Micro, chapter 18 (the 6845 CRTC) and chapter 19 (the video ULA,
    // which also tells of the SAA5050 character generator of mode 7).
    [Chip(0,
        Name = "Video output",
        Description = "The picture of the BBC Micro: teletext from the SAA5050 in MODE 7, else the bitmap that the 6845 and the Video ULA make from screen memory.")]
    public sealed class BbcVideoOutput : DisplayChipBase, IDisplayChip
    {
        /// <summary>Framebuffer width — matches the SAA5050 / [Machine] window so MODE 7 and bitmap share one geometry.</summary>
        public const int FramebufferWidth = 640;

        /// <summary>Framebuffer height — matches the SAA5050 / [Machine] window.</summary>
        public const int FramebufferHeight = 500;

        /// <summary>
        /// Screen-wrap length per screen-size index (system-VIA latch bits 4-5).
        /// MODES 0-2 use 20 KB (0x5000), MODE 3 16 KB (0x4000), MODES 4-5 10 KB
        /// (0x2800), MODE 6 8 KB (0x2000). The order is that of the two latch bits: bit 5 is the low
        /// bit of the index, bit 4 the high one.
        /// </summary>
        private static readonly int[] ScreenLength = { 0x4000, 0x5000, 0x2000, 0x2800 };

        private const uint BlackPixel = 0xFF000000;

        /// <summary>
        /// Maximum scanlines captured / rendered per field. The PAL frame is ~312
        /// total scanlines and the displayed window is at most ~256, but allow
        /// headroom for tall CRTC programs. Bounds the capture buffers and the
        /// native scratch height.
        /// </summary>
        private const int MaxScanlines = 320;

        /// <summary>Maximum native scratch width (clamps a mis-programmed CRTC). 128 columns x 16 native pixels/byte.</summary>
        private const int MaxNativeWidth = 2048;

        private readonly MC6845CRTC _crtc;
        private readonly BbcVideoUla _ula;
        private readonly SAA5050 _teletext;
        private readonly BbcScreenByteRead _readScreen;
        private readonly BbcScreenSizeIndex _screenSize;

        // Native-resolution scratch (display columns*pixels x display lines), scaled
        // to the framebuffer each frame. Re-allocated only when the geometry grows.
        private uint[] _native = new uint[1];

        // ── Per-scanline raster-split capture ────────────────────────────────────
        // As the CRTC walks the current field, one snapshot of the VOLATILE Video ULA
        // state (control register, the 16 resolved physical colours, the screen-size
        // index) is taken per displayed scanline. That is what makes a mid-frame
        // palette / mode / screen-size change (a raster split) render on the right
        // scanlines instead of being lost to the final register state. Geometry
        // (R1/R9/R12-13/R8/cursor) is latched once at the top of the field, exactly
        // like the 6845 latches the start address — a mid-frame R12/R13 write only
        // takes effect next field.

        // Live capture buffers — filled while the field is being scanned out.
        private readonly byte[] _capControl = new byte[MaxScanlines];
        private readonly byte[] _capScrSize = new byte[MaxScanlines];
        private readonly byte[] _capPalette = new byte[MaxScanlines * 16];
        private int _capturedLines;
        private int _maxCaptureLines;
        private bool _capturing;

        // Geometry latched at the top of the field currently being captured.
        private int _capCols, _capScan;
        private ushort _capDispStart, _capCursorAddr;
        private byte _capR8, _capCursorStart, _capCursorEnd;
        private bool _capCursorOn;

        // "Ready" buffers — the most recently COMPLETED field, double-buffered against
        // the live capture so RenderFrame always draws a whole field, never a
        // half-captured one. This is what the bitmap path renders from.
        private readonly byte[] _readyControl = new byte[MaxScanlines];
        private readonly byte[] _readyScrSize = new byte[MaxScanlines];
        private readonly byte[] _readyPalette = new byte[MaxScanlines * 16];
        private int _readyLines;
        private bool _hasReady;

        private int _readyCols, _readyScan;
        private ushort _readyDispStart, _readyCursorAddr;
        private byte _readyR8, _readyCursorStart, _readyCursorEnd;
        private bool _readyCursorOn;

        // True when the ready field was captured while the ULA was in TELETEXT (MODE 7)
        // mode — that field must NOT be decoded through the bitmap path (it would render
        // teletext RAM as garbage at the MODE 7 -> bitmap switch when a game starts).
        private bool _readyTeletext;


        // Interlace field parity — toggles each completed field and feeds the R8 bit-0
        // interlace addressing (the even / odd field selects scanline pairs).
        private bool _frameOdd;

        // Cold-path scratch: the live physical palette snapshot used when RenderFrame
        // is called WITHOUT the CRTC having scanned a field (tests, host force-render).
        private readonly byte[] _scratchPalette = new byte[16];

        /// <summary>
        /// Construct the composite output over the two video paths.
        /// </summary>
        /// <param name="crtc">The MC6845 supplying display geometry and the screen-start address.</param>
        /// <param name="ula">The Video ULA supplying the mode, palette and pixel decode.</param>
        /// <param name="teletext">The SAA5050 used for the MODE 7 path.</param>
        /// <param name="readScreen">Callback that reads one screen-RAM byte (15-bit address).</param>
        /// <param name="screenSize">Callback that returns the current screen-size index (latch bits 4-5).</param>
        public BbcVideoOutput(
            MC6845CRTC crtc,
            BbcVideoUla ula,
            SAA5050 teletext,
            BbcScreenByteRead readScreen,
            BbcScreenSizeIndex screenSize)
            : base(0, 0, "BBC Video")
        {
            _crtc = crtc;
            _ula = ula;
            _teletext = teletext;
            _readScreen = readScreen;
            _screenSize = screenSize;

            // Drive the per-scanline raster-split capture off the CRTC's own timing:
            //  - OnFrameComplete fires at the top of each field (after the 6845 has
            //    latched R12/R13 etc.). We promote the just-finished field to the
            //    "ready" buffers, latch this field's geometry, and SEED scanline 0
            //    here — its DISPEN rising edge fires INSIDE StartNewFrame, before this
            //    event, while capture is still pinned at the previous field's max
            //    (so that edge is bounds-ignored, not double-counted).
            //  - OnDisplayEnable (rising) marks the start of every subsequent
            //    displayed scanline, where we snapshot the live ULA state.
            _crtc.OnFrameComplete += OnCrtcFrameComplete;
            _crtc.OnDisplayEnable += OnCrtcDisplayEnable;

            _capabilities = new DisplayCapabilities
            {
                Width = FramebufferWidth,
                Height = FramebufferHeight,
                ScaleFactor = 1,
                RefreshRate = 50.0,
                ColorDepth = 16,
                DisplayName = "BBC Video",
                Type = DisplayType.Primary,
                IsActive = true,
                // Above the bare SAA5050 (100) so this composite wins default selection.
                Priority = 110,
                RenderingMode = DisplayRenderingMode.Frame,
                VideoMode = "MODE 7 Teletext 40x25",
                SupportedVideoModes = new[]
                {
                    "MODE 0 — 640x256 2-colour",
                    "MODE 1 — 320x256 4-colour",
                    "MODE 2 — 160x256 16-colour",
                    "MODE 3 — 80x25 text 2-colour",
                    "MODE 4 — 320x256 2-colour",
                    "MODE 5 — 160x256 4-colour",
                    "MODE 6 — 40x25 text 2-colour",
                    "MODE 7 — Teletext 40x25 (SAA5050)",
                },
                CrystalHz = 16_000_000,
            };

            _displayBuffer = new uint[FramebufferWidth * FramebufferHeight];
            Reset();
        }

        // ── Rendering ────────────────────────────────────────────────────────────

        /// <summary>
        /// Render one field: the teletext path in MODE 7, otherwise the bitmap path.
        /// Called once per 50 Hz frame by the machine run loop.
        /// </summary>
        public void RenderFrame()
        {
            if (_ula.TeletextMode)
                RenderTeletext();
            else
                RenderBitmap();

            RecordFrameRendered();
            HasFrame(true);
            VSync(true);
            VSync(false);
        }

        // ── MemoryBase (the composite is not on the CPU bus) ─────────────────────

        /// <summary>The composite output has no CPU-readable registers — bus reads return 0.</summary>
        public override byte Read(uint address) => 0;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => Read(address);

        /// <summary>The composite output has no CPU-writable registers — bus writes are ignored.</summary>
        public override void Write(uint address, byte value) { }

        // ── ChipBase ─────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            ResetVideoChip();
            if (_displayBuffer != null)
                Array.Clear(_displayBuffer, 0, _displayBuffer.Length);

            // Drop any captured / completed field so the next render uses the cold
            // full-frame path until the CRTC has scanned a fresh field.
            _capturedLines = 0;
            _maxCaptureLines = 0;
            _capturing = false;
            _readyLines = 0;
            _hasReady = false;
            _readyTeletext = false;
            _frameOdd = false;
        }

        // ── Private rendering helpers ────────────────────────────────────────────

        /// <summary>Render MODE 7 by delegating to the SAA5050 and copying its field into the shared framebuffer.</summary>
        private void RenderTeletext()
        {
            _teletext.RenderFrame();
            uint[]? src = _teletext.GetDisplayBuffer();
            if (src != null && _displayBuffer != null)
            {
                int count = Math.Min(src.Length, _displayBuffer.Length);
                Array.Copy(src, _displayBuffer, count);
                // Clear any framebuffer tail the teletext field doesn't cover.
                for (int i = count; i < _displayBuffer.Length; i++)
                    _displayBuffer[i] = BlackPixel;
            }
            _capabilities.VideoMode = "MODE 7 Teletext 40x25";
            _displayStats.VideoMode = _capabilities.VideoMode;
        }

        /// <summary>
        /// Render a bitmap field (MODES 0-6). Prefers the most recently completed
        /// per-scanline capture (so mid-frame raster splits render correctly); falls
        /// back to a synchronous full-frame render from the current register state
        /// when no field has been captured yet (cold host / unit-test force-render).
        /// </summary>
        private void RenderBitmap()
        {
            // The per-scanline snapshot latches the field GEOMETRY (columns, scanlines per
            // row, screen-start) once at the field's top but reads the screen RAM LIVE at
            // render time. That is only self-consistent while the CRTC geometry is stable.
            // When the program changes mode / geometry / screen-start between the captured
            // field and this render — e.g. Exile clearing its title screen to build the
            // f0-f7 menu — the stale geometry decodes the freshly-rewritten (or cleared)
            // screen RAM as garbage. Detect a geometry mismatch and render the live state.
            bool geometryStable =
                _readyCols == _crtc.HorizontalDisplayed &&
                _readyScan == _crtc.ScanlinesPerRow &&
                _readyDispStart == _crtc.DisplayStartAddress;

            // Use the captured field only if it was a BITMAP field (not a MODE 7 loader
            // screen) AND its geometry still matches the live CRTC.
            if (_hasReady && _readyLines > 0 && !_readyTeletext && geometryStable)
                RenderBitmapFromSnapshots();
            else
                RenderBitmapCold();
        }

        /// <summary>Render the last completed field from the captured per-scanline ULA snapshots.</summary>
        private void RenderBitmapFromSnapshots()
        {
            int cols = _readyCols;
            int scan = _readyScan;
            int lines = _readyLines;
            if (cols <= 0 || scan <= 0 || lines <= 0)
            {
                FillFramebuffer(BlackPixel);
                SetBitmapVideoMode(0, 0, 0);
                return;
            }

            int nativeW = cols * 16;                  // 16 native pixels per display byte (mode-independent)
            if (nativeW > MaxNativeWidth) nativeW = MaxNativeWidth;
            int nativeH = lines;
            if (nativeH > MaxScanlines) nativeH = MaxScanlines;
            EnsureNative(nativeW, nativeH);

            CursorParams cursor = new CursorParams(
                _readyCursorAddr, _readyCursorStart, _readyCursorEnd, _readyR8, _readyCursorOn);

            byte representativeControl = _readyControl[0];
            for (int line = 0; line < nativeH; line++)
            {
                RenderScanline(
                    line, nativeW, cols, scan, _readyDispStart,
                    _readyControl[line], _readyPalette.AsSpan(line * 16, 16),
                    _readyScrSize[line] & 3, cursor);
            }

            BlitNativeToFramebuffer(nativeW, nativeH);
            SetBitmapVideoMode(nativeW, nativeH, representativeControl);
        }

        /// <summary>
        /// Synchronous full-frame render from the live CRTC + Video ULA state — the
        /// cold path used before any field has been scanned (e.g. the bitmap unit
        /// tests program registers and force a render without running the CPU).
        /// </summary>
        private void RenderBitmapCold()
        {
            int cols = _crtc.HorizontalDisplayed;     // R1 displayed characters per row
            int rows = _crtc.VerticalDisplayed;       // R6 displayed character rows
            int scan = _crtc.ScanlinesPerRow;         // R9 + 1 scanlines per character row

            if (cols <= 0 || rows <= 0 || scan <= 0)
            {
                FillFramebuffer(BlackPixel);
                SetBitmapVideoMode(0, 0, 0);
                return;
            }

            int lines = rows * scan;
            if (lines > MaxScanlines) lines = MaxScanlines;
            int nativeW = cols * 16;
            if (nativeW > MaxNativeWidth) nativeW = MaxNativeWidth;
            EnsureNative(nativeW, lines);

            byte control = _ula.Control;
            _ula.SnapshotPalette(_scratchPalette);
            int scrSize = _screenSize() & 3;
            CursorParams cursor = new CursorParams(
                _crtc.CursorAddress, _crtc.CursorStartLine, _crtc.CursorEndLine,
                _crtc.InterlaceMode, _crtc.CursorBlinkOn);

            for (int line = 0; line < lines; line++)
                RenderScanline(line, nativeW, cols, scan, _crtc.DisplayStartAddress,
                    control, _scratchPalette, scrSize, cursor);

            BlitNativeToFramebuffer(nativeW, lines);
            SetBitmapVideoMode(nativeW, lines, control);
        }

        /// <summary>
        /// Render one bitmap scanline into the native scratch at row <paramref name="line"/>.
        /// Shared by the snapshot and cold paths — the only difference is whether
        /// <paramref name="control"/>, <paramref name="palette"/> and
        /// <paramref name="scrSize"/> come from a per-scanline snapshot or the live ULA.
        /// </summary>
        /// <remarks>
        /// A row of the scratch covers the time the display enable signal is on. Delaying that signal (R8 bits
        /// 4-5) leaves the refresh addresses as they are, so the row begins with a later one.
        /// </remarks>
        /// <param name="line">Line of the field, from 0.</param>
        /// <param name="nativeW">Width of the scratch in pixels.</param>
        /// <param name="cols">Character cells in a line (R1).</param>
        /// <param name="scan">Lines in a character row (R9 + 1).</param>
        /// <param name="dispStart">Refresh address of the first cell of the field (R12/R13).</param>
        /// <param name="control">The ULA's control register in this line.</param>
        /// <param name="palette">The physical colour of each logical colour in this line.</param>
        /// <param name="scrSize">Screen-size index in this line.</param>
        /// <param name="cursor">The 6845's cursor.</param>
        private void RenderScanline(int line, int nativeW, int cols, int scan, ushort dispStart,
            byte control, ReadOnlySpan<byte> palette, int scrSize, in CursorParams cursor)
        {
            Span<uint> pixels = _native.AsSpan(line * nativeW, nativeW);
            int cells = nativeW / PixelsPerCell;
            int row = line / scan;
            int rasterLine = line % scan;
            if ((cursor.R8 & InterlaceModeBits) == InterlaceSyncAndVideo)
            {
                // The two fields share the lines of a character: one has the even ones, the other the odd ones.
                rasterLine = (rasterLine & ~1) | (_frameOdd ? 1 : 0);
            }
            int displayDelay = (cursor.R8 >> DisplayDelayShift) & 3;
            int firstAddress = dispStart + (row * cols) + displayDelay;

            // The ULA gets no display enable in lines 8 and up of a character: the gap between the rows of
            // MODES 3 and 6.
            bool dark = displayDelay == SignalOff
                || (rasterLine & 8) != 0
                || (control & TeletextBit) != 0;
            if (dark)
            {
                pixels.Fill(BlackPixel);
            }
            else
            {
                Span<uint> colours = stackalloc uint[16];
                for (int i = 0; i < colours.Length; i++)
                {
                    colours[i] = _ula.PhysicalArgb(palette[i]);
                }
                int steps = (control & FastClockBit) != 0 ? PixelsPerCell / 2 : PixelsPerCell;
                int width = PixelsPerCell / steps;
                int mode = (control >> 2) & 3;
                for (int cell = 0; cell < cells; cell++)
                {
                    byte data = _readScreen(ScreenAddress(firstAddress + cell, rasterLine, scrSize));
                    Span<uint> shown = pixels.Slice(cell * PixelsPerCell, PixelsPerCell);
                    for (int step = 0; step < steps; step++)
                    {
                        shown.Slice(step * width, width).Fill(colours[_ula.DecodeLogical(mode, data, step)]);
                    }
                }
            }
            DrawCursor(pixels, cells, firstAddress, rasterLine, control, cursor);
        }

        // Pixels of the scratch for one character cell of the 6845, whatever the mode.
        private const int PixelsPerCell = 16;

        // R8 of the 6845 (HD6845S data sheet, "Interlace and Skew Register").
        private const int InterlaceModeBits = 3;
        private const int InterlaceSyncAndVideo = 3;
        private const int DisplayDelayShift = 4;
        private const int CursorDelayShift = 6;
        private const int SignalOff = 3;             // a delay of 3 switches the signal off

        // The ULA's control register (Advanced User Guide 19.1).
        private const int TeletextBit = 0x02;
        private const int FastClockBit = 0x10;
        private const int CursorFirstCell = 0x80;
        private const int CursorSecondCell = 0x40;
        private const int CursorLastTwoCells = 0x20;

        /// <summary>
        /// Turns a refresh address into a RAM address, as described with the class.
        /// </summary>
        /// <param name="refresh">The 6845's refresh address; it has 14 bits.</param>
        /// <param name="rasterLine">Line within the character row.</param>
        /// <param name="scrSize">Screen-size index.</param>
        /// <returns>Address in the 32 KB RAM.</returns>
        private static uint ScreenAddress(int refresh, int rasterLine, int scrSize)
        {
            const int Teletext = 0x2000;
            const int PastTheEnd = 0x1000;
            if ((refresh & Teletext) != 0)
            {
                return 0x7C00u | (uint)(refresh & 0x3FF);
            }
            int address = ((refresh & 0x0FFF) << 3) | (rasterLine & 7);
            if ((refresh & PastTheEnd) != 0)
            {
                address += 0x8000 - ScreenLength[scrSize];
            }
            return (uint)(address & 0x7FFF);
        }

        /// <summary>
        /// Draws the cursor into a line. The 6845 marks one cell, up to two cells later than its address when
        /// R8 says so; from there the ULA counts four cells and inverts the picture in those its control bits
        /// 5 to 7 name (one cell in MODE 0, two in MODE 1, four in MODE 2). The display enable signal has no
        /// say in it: the cursor also shows on the dark lines of MODES 3 and 6.
        /// </summary>
        /// <param name="pixels">The line.</param>
        /// <param name="cells">Character cells in it.</param>
        /// <param name="firstAddress">Refresh address of its first cell.</param>
        /// <param name="rasterLine">Line within the character row.</param>
        /// <param name="control">The ULA's control register.</param>
        /// <param name="cursor">The 6845's cursor.</param>
        private static void DrawCursor(Span<uint> pixels, int cells, int firstAddress, int rasterLine,
            byte control, in CursorParams cursor)
        {
            int delay = cursor.R8 >> CursorDelayShift;
            if (!cursor.On || delay == SignalOff || rasterLine < cursor.StartLine || rasterLine > cursor.EndLine)
            {
                return;
            }
            // Its distance from the start of the line; below zero, the cursor's later cells may still be in it.
            int distance = ((cursor.Address - firstAddress) & 0x3FFF) + delay;
            if (distance >= 0x2000)
            {
                distance -= 0x4000;
            }
            for (int i = 0; i < 4; i++)
            {
                int bit = i == 0 ? CursorFirstCell : i == 1 ? CursorSecondCell : CursorLastTwoCells;
                int cell = distance + i;
                if ((control & bit) == 0 || cell < 0 || cell >= cells)
                {
                    continue;
                }
                Span<uint> shown = pixels.Slice(cell * PixelsPerCell, PixelsPerCell);
                for (int x = 0; x < shown.Length; x++)
                {
                    shown[x] = InvertColour(shown[x]);
                }
            }
        }

        /// <summary>Invert a pixel's RGB (alpha preserved) — the ULA shows the cursor by inverting the colour under it.</summary>
        private static uint InvertColour(uint argb) => (argb & 0xFF000000) | (~argb & 0x00FFFFFF);

        /// <summary>Set the diagnostic video-mode string for a rendered bitmap field.</summary>
        private void SetBitmapVideoMode(int nativeW, int nativeH, byte control)
        {
            if (nativeW <= 0 || nativeH <= 0)
                _capabilities.VideoMode = "Bitmap (blank)";
            else
            {
                bool highFreq = (control & 0x10) != 0;
                int modeBits = (control >> 2) & 0x03;
                _capabilities.VideoMode =
                    $"Bitmap {nativeW}x{nativeH} ({(highFreq ? "high" : "low")}-freq, {ColourCount(modeBits)} colours)";
            }
            _displayStats.VideoMode = _capabilities.VideoMode;
        }

        // ── Per-scanline capture (driven by the CRTC events) ─────────────────────

        /// <summary>
        /// Top-of-field handler: promote the just-completed capture to the ready
        /// buffers, latch this field's geometry, and seed scanline 0.
        /// </summary>
        private void OnCrtcFrameComplete()
        {
            // Promote the field that was being captured (its geometry is still in the
            // _cap* latches) to the buffers RenderFrame draws from, and snapshot the
            // screen RAM at the SAME field boundary so the render reads a consistent
            // whole frame (no tear/roll against the game's redraw).
            if (_capturing && _capturedLines > 0 && _capturedLines == _maxCaptureLines)
                PromoteCaptureToReady();

            // Latch geometry for the new field (the 6845 has just re-latched R12/R13).
            _capCols = _crtc.HorizontalDisplayed;
            _capScan = _crtc.ScanlinesPerRow;
            _capDispStart = _crtc.DisplayStartAddress;
            _capR8 = _crtc.InterlaceMode;
            _capCursorAddr = _crtc.CursorAddress;
            _capCursorStart = _crtc.CursorStartLine;
            _capCursorEnd = _crtc.CursorEndLine;
            _capCursorOn = _crtc.CursorBlinkOn;

            int lines = _capCols > 0 && _capScan > 0 ? _crtc.VerticalDisplayed * _capScan : 0;
            if (lines > MaxScanlines) lines = MaxScanlines;
            _maxCaptureLines = lines;
            _frameOdd = !_frameOdd;

            _capturedLines = 0;
            _capturing = true;

            // Seed scanline 0: its DISPEN rising edge already fired (inside the CRTC's
            // StartNewFrame) BEFORE this event, while capture was pinned at the old
            // field's max, so it was bounds-ignored. Capture it now.
            CaptureScanline();
        }

        /// <summary>Displayed-scanline handler: snapshot the live ULA state for scanlines 1..N (rising edge only).</summary>
        private void OnCrtcDisplayEnable(bool active)
        {
            if (active)
                CaptureScanline();
        }

        /// <summary>Snapshot the live Video ULA state into the next capture slot, if one remains in this field.</summary>
        private void CaptureScanline()
        {
            if (!_capturing) return;
            int line = _capturedLines;
            if (line >= _maxCaptureLines) return;   // field full, or the stale frame-top edge

            _capControl[line] = _ula.Control;
            _capScrSize[line] = (byte)(_screenSize() & 0xFF);
            _ula.SnapshotPalette(_capPalette.AsSpan(line * 16, 16));
            _capturedLines = line + 1;
        }

        /// <summary>Copy the completed live capture (and its latched geometry) into the ready buffers.</summary>
        private void PromoteCaptureToReady()
        {
            int n = _capturedLines;
            if (n > MaxScanlines) n = MaxScanlines;

            Array.Copy(_capControl, _readyControl, n);
            Array.Copy(_capScrSize, _readyScrSize, n);
            Array.Copy(_capPalette, _readyPalette, n * 16);
            _readyLines = n;

            _readyCols = _capCols;
            _readyScan = _capScan;
            _readyDispStart = _capDispStart;
            _readyR8 = _capR8;
            _readyCursorAddr = _capCursorAddr;
            _readyCursorStart = _capCursorStart;
            _readyCursorEnd = _capCursorEnd;
            _readyCursorOn = _capCursorOn;
            // Mark the field teletext if its first scanline's captured control selects
            // teletext (ULA bit 1) — so RenderBitmap skips it and renders live instead.
            _readyTeletext = n > 0 && (_readyControl[0] & 0x02) != 0;
            _hasReady = true;
        }

        /// <summary>Number of simultaneous colours for a colour-depth mode (for the diagnostic mode string).</summary>
        private static int ColourCount(int modeBits)
        {
            // For the text only. The real number of colours also depends on the clock bit (Advanced User Guide
            // 19.1.3 and 19.1.4), which is not looked at here.
            switch (modeBits)
            {
                case 0: return 2;
                case 1: return 4;
                default: return 16;
            }
        }

        /// <summary>Grow the native scratch buffer if the current geometry needs more than it holds.</summary>
        private void EnsureNative(int width, int height)
        {
            int needed = width * height;
            if (_native.Length < needed)
                _native = new uint[needed];
        }

        /// <summary>Nearest-neighbour scale the native bitmap up to the fixed 640 x 500 framebuffer.</summary>
        private void BlitNativeToFramebuffer(int nativeW, int nativeH)
        {
            if (_displayBuffer == null || nativeW <= 0 || nativeH <= 0)
                return;

            for (int dy = 0; dy < FramebufferHeight; dy++)
            {
                int sy = dy * nativeH / FramebufferHeight;
                if (sy >= nativeH) sy = nativeH - 1;
                int srcRow = sy * nativeW;
                int dstRow = dy * FramebufferWidth;

                for (int dx = 0; dx < FramebufferWidth; dx++)
                {
                    int sx = dx * nativeW / FramebufferWidth;
                    if (sx >= nativeW) sx = nativeW - 1;
                    _displayBuffer[dstRow + dx] = _native[srcRow + sx];
                }
            }
        }

        /// <summary>Fill the whole framebuffer with one colour.</summary>
        private void FillFramebuffer(uint colour)
        {
            if (_displayBuffer == null) return;
            for (int i = 0; i < _displayBuffer.Length; i++)
                _displayBuffer[i] = colour;
        }

        // ── Nested types ─────────────────────────────────────────────────────────

        /// <summary>
        /// Immutable bundle of the CRTC cursor parameters a scanline render needs:
        /// the cursor address (R14/R15), the raster start/end lines (R10/R11), the
        /// raw R8 (its bits 6-7 skew the cursor cells), and the current blink phase.
        /// </summary>
        private readonly struct CursorParams
        {
            /// <summary>The 14-bit cursor refresh address (R14/R15).</summary>
            public readonly ushort Address;

            /// <summary>First raster line of the cursor block within the character row (R10 bits 0-4).</summary>
            public readonly byte StartLine;

            /// <summary>Last raster line of the cursor block within the character row (R11 bits 0-4).</summary>
            public readonly byte EndLine;

            /// <summary>Raw interlace / skew register (R8) — bits 6-7 select the cursor cell skew.</summary>
            public readonly byte R8;

            /// <summary>True while the cursor blink phase is visible.</summary>
            public readonly bool On;

            /// <summary>Bundle the cursor parameters for one field's render.</summary>
            /// <param name="address">The 14-bit cursor address.</param>
            /// <param name="startLine">Cursor block first raster line.</param>
            /// <param name="endLine">Cursor block last raster line.</param>
            /// <param name="r8">Raw R8 interlace / skew register.</param>
            /// <param name="on">Current blink-phase visibility.</param>
            public CursorParams(ushort address, byte startLine, byte endLine, byte r8, bool on)
            {
                Address = address;
                StartLine = startLine;
                EndLine = endLine;
                R8 = r8;
                On = on;
            }
        }
    }
}
