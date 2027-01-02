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
using RetroCore.Chips.Motorola.Video.MC6845;

namespace RetroCore.Chips.Ibm.Video
{
    /// <summary>
    /// IBM PC Monochrome Display Adapter (MDA) / Colour Graphics Adapter (CGA)
    /// video card.
    /// </summary>
    /// <remarks>
    /// This is the IBM-PC-specific pixel / font / attribute logic that sits
    /// downstream of a Motorola 6845 CRT controller. It does NOT re-implement the
    /// CRTC — it owns an <see cref="MC6845CRTC"/> instance (exposed via
    /// <see cref="Crtc"/>) for all timing and register storage, forwards the CRTC
    /// address/data ports to it, builds the status register from its sync pins, and
    /// reads its cursor / blink registers when rendering.
    ///
    /// <para>The card exposes two surfaces. On the I/O bus it owns 16 ports from
    /// its base address (0x3B0 for MDA, 0x3D0 for CGA): the CRTC address/data
    /// window, the mode-control register, the CGA colour-select register, and the
    /// status register the BIOS polls for retrace. The pixels it generates are
    /// pulled by the host through <see cref="IDisplayChip"/>.</para>
    ///
    /// <para>Video RAM is NOT owned by the card — the machine maps it as RAM
    /// (0xB0000 for MDA, 0xB8000 for CGA) and the card reads it through the
    /// <see cref="OnReadMemory"/> callback so it stays bus-agnostic.</para>
    ///
    /// <para>Scheduling: register ONLY the card with the machine's device
    /// scheduler (at the CRTC character-clock rate). The card ticks its CRTC; the
    /// CRTC must not be scheduler-registered separately or it is double-ticked.
    /// Rendering is lazy — performed in <see cref="GetDisplayBuffer"/> so the host
    /// always pulls a current frame.</para>
    /// </remarks>
    [Chip(1_790_000,
        Name = "IBM MDA/CGA Video",
        Description = "IBM PC MDA / CGA video card — MC6845-driven text + CGA graphics with the CP437 font ROM",
        Manufacturer = "IBM",
        PartNumber = "MDA/CGA",
        Year = 1981)]
    [ChipRegisterMap(typeof(IbmVideoRegister))]
    [ChipIndirectRegisterMap(typeof(CrtcRegister), RegionName = "Internal registers")]
    public sealed class IbmPcVideoCard : ChipBase, IDisplayChip, IIODevice, IIndirectRegisterFile
    {
        private const int TextColumns = 80;
        private const int TextRows = 25;

        private readonly MC6845CRTC _crtc;
        private readonly bool _isMda;
        private readonly uint _startPort;
        private readonly uint _endPort;
        private readonly uint _vramBase;

        // Reusable glyph scratch — sized for the tallest cell (MDA = 14 scanlines).
        private readonly byte[] _glyph = new byte[16];

        private readonly FrameRateTracker _frameTracker = new FrameRateTracker();
        private DisplayCapabilities _capabilities;
        private DisplayStatistics _displayStats;
        private uint[]? _displayBuffer;
        private bool _hasNewFrame;

        private byte _modeControl;   // 0x3B8 / 0x3D8
        private byte _palette;       // 0x3B9 / 0x3D9 (CGA colour select)
        private bool _graphicsMode;

        /// <summary>Raised when the card reads a byte of video RAM during rendering. The machine routes this to its bus.</summary>
        public event VideoMemoryReadHandler? OnReadMemory;

        /// <summary>Raised when the vertical sync signal changes level (mirrors the owned CRTC's VSYNC). The machine wires this to its frame-ready / VBL interrupt path.</summary>
        public event SyncSignalEventHandler? OnVsync;

        /// <summary>Raised when the horizontal sync signal changes level (mirrors the owned CRTC's HSYNC).</summary>
        public event SyncSignalEventHandler? OnHsync;

        /// <summary>
        /// Construct an MDA or CGA video card.
        /// </summary>
        /// <param name="adapter">Which adapter to emulate — sets the I/O port base and video-RAM base.</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public IbmPcVideoCard(PcVideoAdapter adapter = PcVideoAdapter.Mda, string name = "IBM MDA/CGA Video")
        {
            Name = name;
            _isMda = adapter == PcVideoAdapter.Mda;
            _startPort = _isMda ? 0x3B0u : 0x3D0u;
            _endPort = _startPort + 0x0Fu;
            _vramBase = _isMda ? 0xB0000u : 0xB8000u;

            // The card owns the CRTC purely as a timing + register store. Address 0
            // = address register, address 1 = data register (the 6845 decodes A0).
            _crtc = new MC6845CRTC(0, 2, CrtcVariant.MC6845, _isMda ? "MC6845 (MDA)" : "MC6845 (CGA)");
            _crtc.OnVSync += CrtcVSync;
            _crtc.OnHSync += CrtcHSync;

            _displayStats = new DisplayStatistics { FrameCount = 0, CurrentFPS = 0.0, VideoMode = "Unknown" };
            _capabilities = new DisplayCapabilities
            {
                Type = _isMda ? DisplayType.Monochrome : DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                RefreshRate = 50.0,
                ColorDepth = _isMda ? 1 : 4,
                ScaleFactor = 1,
                DisplayName = name,
                RenderingMode = DisplayRenderingMode.Frame,
                CrystalHz = 14_318_180,
                SupportedVideoModes = new[]
                {
                    "MDA 80x25 monochrome text 720x350",
                    "CGA 80x25 colour text",
                    "CGA 320x200 4-colour graphics",
                    "CGA 640x200 monochrome graphics",
                },
            };

            Reset();
        }

        /// <summary>The owned MC6845 CRT controller — exposed for the Cli chip browser and machine debugging. Do NOT register it with the scheduler separately; the card ticks it.</summary>
        public MC6845CRTC Crtc => _crtc;

        /// <summary>True when this card is configured as MDA (monochrome), false for CGA.</summary>
        public bool IsMda => _isMda;

        /// <summary>The base physical address of this adapter's video RAM (0xB0000 MDA / 0xB8000 CGA).</summary>
        public uint VideoRamBase => _vramBase;

        /// <summary>True when the mode-control register selects a graphics mode (CGA), false for text.</summary>
        public bool IsGraphicsMode => _graphicsMode;

        // ── IDisplayChip ─────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public DisplayCapabilities Capabilities => _capabilities;

        /// <inheritdoc/>
        public DisplayStatistics GetDisplayStatistics() => _displayStats;

        /// <inheritdoc/>
        public bool HasNewFrame
        {
            get
            {
                bool result = _hasNewFrame;
                _hasNewFrame = false;
                return result;
            }
        }

        /// <inheritdoc/>
        /// <remarks>Renders the current frame from video RAM on demand, so the host always pulls an up-to-date framebuffer.</remarks>
        public uint[]? GetDisplayBuffer()
        {
            RenderFrame();
            _hasNewFrame = false;
            return _displayBuffer;
        }

        /// <inheritdoc/>
        public void SetActive(bool active) => _capabilities.IsActive = active;

        // ── IIODevice ──────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _endPort;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => ReadImpl(port, peek: false);

        /// <inheritdoc/>
        /// <remarks>Side-effect-free — the only mutating read is the CRTC data port (R16/R17 light-pen latch), which peek reads via the CRTC's own side-effect-free path.</remarks>
        public override byte PeekPort(uint port) => ReadImpl(port, peek: true);

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            uint offset = port - _startPort;
            switch (offset)
            {
                case (uint)IbmVideoRegister.CrtcIndex:
                    _crtc.SelectRegister(value);
                    break;
                case (uint)IbmVideoRegister.CrtcData:
                    _crtc.WriteRegister(value);
                    break;
                case (uint)IbmVideoRegister.ModeControl:
                    _modeControl = value;
                    _graphicsMode = (value & (byte)VideoModeBits.GraphicsMode) != 0;
                    UpdateCapabilities();
                    break;
                case (uint)IbmVideoRegister.ColorSelect:
                    _palette = value;
                    break;
                default:
                    break;
            }
        }

        // ── Scheduling ───────────────────────────────────────────────────────────

        /// <summary>One character clock — advances the owned CRTC's timing FSM. The card is registered with the scheduler at the CRTC character-clock rate.</summary>
        public override void Tick() => _crtc.Tick();

        /// <inheritdoc/>
        public override void Reset()
        {
            _crtc.Reset();
            _modeControl = 0;
            _palette = 0;
            _graphicsMode = false;

            _hasNewFrame = false;
            _frameTracker.Reset();
            _displayStats.FrameCount = 0;
            _displayStats.CurrentFPS = 0.0;
            _displayStats.DroppedFrames = 0;
            _displayStats.LastFrameTime = 0.0;
            _displayStats.VideoMode = "Unknown";

            UpdateCapabilities();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The registers R0 to R17 of the 6845 on the card.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex) => _crtc.PeekRegister(registerIndex);

        // ── Private — I/O ──────────────────────────────────────────────────────────

        private byte ReadImpl(uint port, bool peek)
        {
            uint offset = port - _startPort;
            switch (offset)
            {
                case (uint)IbmVideoRegister.CrtcIndex:
                    return _crtc.SelectedRegister;
                case (uint)IbmVideoRegister.CrtcData:
                    // The CRTC data read clears the light-pen latch on R16/R17;
                    // peek uses the CRTC's side-effect-free path (odd address = data).
                    return peek ? _crtc.PeekByte(1) : _crtc.ReadRegister();
                case (uint)IbmVideoRegister.ModeControl:
                    return _modeControl;
                case (uint)IbmVideoRegister.ColorSelect:
                    return _palette;
                case (uint)IbmVideoRegister.Status:
                    return GetStatusRegister();
                default:
                    return 0xFF;
            }
        }

        /// <summary>
        /// Build the status register from the CRTC's live sync / display pins. The
        /// BIOS polls this during retrace-synchronised screen updates.
        /// </summary>
        private byte GetStatusRegister()
        {
            byte status = 0x00;

            // Bit 0: set during retrace / blanking (display pin low). CGA uses this
            // to write video RAM without snow; MDA / CGA retrace-wait loops poll it.
            if (!_crtc.DisplayEnabled)
                status |= (byte)VideoStatusBits.RetraceOrBlanking;

            // Bit 3: vertical retrace (VSYNC) active.
            if (_crtc.VSyncActive)
                status |= (byte)VideoStatusBits.VerticalRetrace;

            // Bit 5: vertical blanking — outside the active display rows (R6).
            if (!_crtc.VerticalDisplayActive)
                status |= (byte)VideoStatusBits.VerticalBlank;

            return status;
        }

        // ── Private — CRTC sync forwarding ─────────────────────────────────────────

        private void CrtcVSync(bool active)
        {
            OnVsync?.Invoke(active);
            if (active)
            {
                // Rising edge = a field just completed: latch the frame and measure FPS.
                _hasNewFrame = true;
                RecordFrameRendered();
            }
        }

        private void CrtcHSync(bool active) => OnHsync?.Invoke(active);

        private void RecordFrameRendered()
        {
            _frameTracker.RecordFrame();
            _displayStats.FrameCount = _frameTracker.FrameCount;
            _displayStats.CurrentFPS = _frameTracker.CurrentFPS;
            _displayStats.LastFrameTime = _frameTracker.LastFrameTimeMs;
            _displayStats.DroppedFrames = _frameTracker.DroppedFrames;
            _capabilities.FrameCount = (int)_frameTracker.FrameCount;
        }

        // ── Private — capabilities ───────────────────────────────────────────────

        private void UpdateCapabilities()
        {
            if (_graphicsMode)
            {
                bool highRes = (_modeControl & (byte)VideoModeBits.HighResGraphics) != 0;
                _capabilities.Width = highRes ? 640 : 320;
                _capabilities.Height = 200;
                _capabilities.ColorDepth = highRes ? 1 : 2;
                _capabilities.ScaleFactor = 2;
                _capabilities.VideoMode = highRes ? "CGA 640x200 graphics" : "CGA 320x200 4-colour";
                _displayStats.VideoMode = _capabilities.VideoMode;
            }
            else if (_isMda)
            {
                _capabilities.Width = TextColumns * 9;   // 720
                _capabilities.Height = TextRows * 14;    // 350
                _capabilities.ColorDepth = 1;
                _capabilities.ScaleFactor = 1;
                _capabilities.VideoMode = "MDA 80x25 text 720x350";
                _displayStats.VideoMode = _capabilities.VideoMode;
            }
            else
            {
                _capabilities.Width = TextColumns * 8;   // 640
                _capabilities.Height = TextRows * 8;     // 200
                _capabilities.ColorDepth = 4;
                _capabilities.ScaleFactor = 2;
                _capabilities.VideoMode = "CGA 80x25 colour text";
                _displayStats.VideoMode = _capabilities.VideoMode;
            }

            EnsureBuffer();
        }

        private void EnsureBuffer()
        {
            int required = _capabilities.Width * _capabilities.Height;
            if (required <= 0)
                required = 720 * 350;
            if (_displayBuffer == null || _displayBuffer.Length != required)
                _displayBuffer = new uint[required];
        }

        // ── Private — rendering ──────────────────────────────────────────────────

        private byte ReadVram(uint address)
        {
            byte data = 0;
            VideoMemoryReadHandler? handler = OnReadMemory;
            if (handler != null)
                handler(address, out data);
            return data;
        }

        private void RenderFrame()
        {
            EnsureBuffer();
            if (_graphicsMode)
                RenderGraphicsMode();
            else
                RenderTextMode();
        }

        private void RenderTextMode()
        {
            uint[] buffer = _displayBuffer!;
            int charWidth = _isMda ? 9 : 8;
            int charHeight = _isMda ? 14 : 8;
            int screenWidth = _capabilities.Width;
            uint memBase = _vramBase;

            // Cursor geometry comes straight from the owned CRTC (no duplicate store).
            int cursorStartLine = _crtc.CursorStartLine;
            int cursorEndLine = _crtc.CursorEndLine;
            int cursorAddr = _crtc.CursorAddress;
            bool showCursor = _crtc.CursorBlinkOn;

            for (int row = 0; row < TextRows; row++)
            {
                for (int col = 0; col < TextColumns; col++)
                {
                    int charPos = row * TextColumns + col;
                    uint charAddr = memBase + (uint)(charPos * 2);

                    byte ch = ReadVram(charAddr);
                    byte attr = ReadVram(charAddr + 1);

                    if (_isMda)
                        IbmFonts.GetMdaCharacter(ch, _glyph, 0);
                    else
                        IbmFonts.GetCgaCharacter(ch, _glyph, 0);

                    uint fgColor = GetForegroundColor(attr);
                    uint bgColor = GetBackgroundColor(attr);

                    bool isCursorPos = showCursor && charPos == cursorAddr;

                    for (int y = 0; y < charHeight; y++)
                    {
                        byte scanline = _glyph[y];
                        int screenY = row * charHeight + y;
                        bool inCursorRange = isCursorPos && y >= cursorStartLine && y <= cursorEndLine;

                        for (int x = 0; x < charWidth; x++)
                        {
                            int screenX = col * charWidth + x;
                            bool pixelOn;

                            // MDA 9th column: line-drawing chars (0xC0-0xDF) repeat bit 0,
                            // everything else leaves the inter-character gap blank.
                            if (_isMda && x == 8)
                                pixelOn = (ch >= 0xC0 && ch <= 0xDF) && (scanline & 0x01) != 0;
                            else if (x < 8)
                                pixelOn = (scanline & (0x80 >> x)) != 0;
                            else
                                pixelOn = false;

                            if (inCursorRange && x < 8)
                                pixelOn = !pixelOn;

                            buffer[screenY * screenWidth + screenX] = pixelOn ? fgColor : bgColor;
                        }
                    }
                }
            }
        }

        private void RenderGraphicsMode()
        {
            bool highRes = (_modeControl & (byte)VideoModeBits.HighResGraphics) != 0;
            if (highRes)
                RenderGraphics640x200();
            else
                RenderGraphics320x200();
        }

        private void RenderGraphics640x200()
        {
            uint[] buffer = _displayBuffer!;
            const int width = 640;
            uint memBase = _vramBase;

            for (int y = 0; y < 200; y++)
            {
                // CGA interleaves even/odd scanlines into two 8 KB banks.
                uint bankOffset = (uint)((y & 1) * 0x2000);
                uint scanlineAddr = memBase + bankOffset + (uint)((y / 2) * 80);

                for (int byteCol = 0; byteCol < 80; byteCol++)
                {
                    byte data = ReadVram(scanlineAddr + (uint)byteCol);
                    for (int bit = 0; bit < 8; bit++)
                    {
                        bool pixelOn = (data & (0x80 >> bit)) != 0;
                        buffer[y * width + byteCol * 8 + bit] = pixelOn ? 0xFFFFFFFFu : 0xFF000000u;
                    }
                }
            }
        }

        private void RenderGraphics320x200()
        {
            uint[] buffer = _displayBuffer!;
            const int width = 320;
            uint memBase = _vramBase;

            uint[] palette = new uint[4];
            bool intenseBg = (_palette & (byte)VideoColorSelectBits.IntenseBackground) != 0;
            bool paletteSet = (_palette & (byte)VideoColorSelectBits.PaletteSelect) != 0;
            palette[0] = GetBackgroundColor(_palette);
            if (paletteSet)
            {
                palette[1] = 0xFF00AAAAu; // Cyan
                palette[2] = 0xFFAA00AAu; // Magenta
                palette[3] = 0xFFAAAAAAu; // White
            }
            else
            {
                palette[1] = 0xFF00AA00u; // Green
                palette[2] = 0xFFAA0000u; // Red
                palette[3] = intenseBg ? 0xFFFFFF55u : 0xFFAA5500u; // Yellow or brown
            }

            for (int y = 0; y < 200; y++)
            {
                uint bankOffset = (uint)((y & 1) * 0x2000);
                uint scanlineAddr = memBase + bankOffset + (uint)((y / 2) * 80);

                for (int byteCol = 0; byteCol < 80; byteCol++)
                {
                    byte data = ReadVram(scanlineAddr + (uint)byteCol);
                    for (int pixel = 0; pixel < 4; pixel++)
                    {
                        int shift = 6 - (pixel * 2);
                        int colorIndex = (data >> shift) & 0x03;
                        buffer[y * width + byteCol * 4 + pixel] = palette[colorIndex];
                    }
                }
            }
        }

        // ── Private — colour decode ──────────────────────────────────────────────

        private uint GetForegroundColor(byte attr)
        {
            if (_isMda)
            {
                int fg = attr & 0x07;
                bool intense = (attr & 0x08) != 0;
                if (fg == 0)
                    return 0xFF000000u;
                return intense ? 0xFF00FF00u : 0xFF008800u;
            }
            return GetCgaColor(attr & 0x0F);
        }

        private uint GetBackgroundColor(byte attr)
        {
            if (_isMda)
            {
                int bg = (attr >> 4) & 0x07;
                return bg == 0 ? 0xFF000000u : 0xFF00FF00u;
            }
            return GetCgaColor((attr >> 4) & 0x07);
        }

        private static uint GetCgaColor(int colorIndex)
        {
            return colorIndex switch
            {
                0 => 0xFF000000u,
                1 => 0xFF0000AAu,
                2 => 0xFF00AA00u,
                3 => 0xFF00AAAAu,
                4 => 0xFFAA0000u,
                5 => 0xFFAA00AAu,
                6 => 0xFFAA5500u,
                7 => 0xFFAAAAAAu,
                8 => 0xFF555555u,
                9 => 0xFF5555FFu,
                10 => 0xFF55FF55u,
                11 => 0xFF55FFFFu,
                12 => 0xFFFF5555u,
                13 => 0xFFFF55FFu,
                14 => 0xFFFFFF55u,
                15 => 0xFFFFFFFFu,
                _ => 0xFF000000u,
            };
        }
    }
}
