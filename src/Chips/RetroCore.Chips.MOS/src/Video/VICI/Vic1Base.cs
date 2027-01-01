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

namespace RetroCore.Chips.MOS.Video.VICI
{
    /// <summary>VIC-I video-memory fetch callback (screen codes + character data).</summary>
    /// <param name="address">14-bit VIC address within the selected bank.</param>
    /// <returns>The fetched byte.</returns>
    public delegate byte Vic1MemoryFetch(ushort address);

    /// <summary>VIC-I colour-RAM fetch callback (the 4-bit colour nibble per cell).</summary>
    /// <param name="cellIndex">Linear character-cell index.</param>
    /// <returns>The colour nibble (bits 0-2 foreground, bit 3 multicolour flag).</returns>
    public delegate byte Vic1ColorFetch(int cellIndex);

    /// <summary>VIC-I analog input (paddle / light pen). Host returns the current value.</summary>
    /// <returns>The 8-bit analog value.</returns>
    public delegate byte Vic1AnalogInput();

    /// <summary>
    /// The shared MOS 6560/6561 (VIC-I) engine: register file, raster counter,
    /// character-cell renderer (normal + multicolour) and the four-voice sound
    /// section. Concrete subclasses (<see cref="MOS6561"/> PAL, <see cref="MOS6560"/>
    /// NTSC) supply only the timing.
    /// </summary>
    /// <remarks>
    /// The VIC-I is the VIC-20's combined video + sound chip (mapped at
    /// <c>$9000-$900F</c>). Unlike the VIC-II it has no sprites; the display is a
    /// programmable grid of character cells coloured from a parallel colour RAM.
    /// The chip fetches its video memory through <see cref="SetMemoryFetcher"/> and
    /// the colour nibbles through <see cref="SetColorFetcher"/>; the owning machine
    /// supplies both (and handles the VIC-20 address scrambling).
    ///
    /// Register semantics follow the VIC-20 Programmer's Reference Guide. The exact
    /// PAL/NTSC raster geometry and the sound divisor constants are functional
    /// approximations — the register behaviour, raster-counter formula, colour
    /// decode, sound enable/volume gating and analog reads are what the tests pin.
    /// </remarks>
    // IMemoryDevice is named here, though the base class has it: else a caller that holds the chip as an
    // IMemoryDevice gets the interface's own PeekByte, which is a read and asks the host for the paddles.
    public abstract class Vic1Base : DisplayChipBase, IMemoryDevice, ISoundChip
    {
        /// <summary>Framebuffer canvas — fixed size that accommodates the maximum grid + border.</summary>
        protected const int CanvasWidth = 256;

        /// <summary>Framebuffer canvas height.</summary>
        protected const int CanvasHeight = 256;

        /// <summary>Raster lines per frame (PAL 312 / NTSC 261).</summary>
        protected readonly int TotalLines;

        /// <summary>Chip cycles per raster line (PAL 71 / NTSC 65).</summary>
        protected readonly int CyclesPerLine;

        /// <summary>The chip clock in Hz (PAL ≈ 1.108 MHz / NTSC ≈ 1.023 MHz).</summary>
        protected readonly float ChipClock;

        /// <summary>The 16-register file.</summary>
        protected readonly Vic1Registers Regs = new Vic1Registers();

        private readonly Vic1Sound _sound = new Vic1Sound();
        private ISoundMixer? _mixer;

        private Vic1MemoryFetch? _fetch;
        private Vic1ColorFetch? _colorFetch;

        private int _rasterLine;
        private int _cycleInLine;

        /// <summary>Raised when the guest reads the paddle-X A/D ($9008). Host returns the value.</summary>
        public event Vic1AnalogInput? OnReadPaddleX;

        /// <summary>Raised when the guest reads the paddle-Y A/D ($9009).</summary>
        public event Vic1AnalogInput? OnReadPaddleY;

        /// <summary>Raised when the guest reads the light-pen X position ($9006).</summary>
        public event Vic1AnalogInput? OnReadLightPenX;

        /// <summary>Raised when the guest reads the light-pen Y position ($9007).</summary>
        public event Vic1AnalogInput? OnReadLightPenY;

        /// <summary>
        /// Construct the engine at <paramref name="startAddress"/> (typically
        /// <c>$9000</c>) with the given raster geometry and clock.
        /// </summary>
        /// <param name="startAddress">Base address of the 16-register block.</param>
        /// <param name="totalLines">Raster lines per frame.</param>
        /// <param name="cyclesPerLine">Chip cycles per raster line.</param>
        /// <param name="chipClock">Chip clock in Hz.</param>
        /// <param name="refreshRate">Nominal refresh rate in Hz.</param>
        /// <param name="name">Diagnostic name.</param>
        protected Vic1Base(uint startAddress, int totalLines, int cyclesPerLine, float chipClock, double refreshRate, string name)
            : base(startAddress, Vic1Registers.Count, name)
        {
            TotalLines = totalLines;
            CyclesPerLine = cyclesPerLine;
            ChipClock = chipClock;
            _sound.ClockHz = chipClock;

            _displayBuffer = new uint[CanvasWidth * CanvasHeight];

            _capabilities = new DisplayCapabilities
            {
                Width = CanvasWidth,
                Height = CanvasHeight,
                ScaleFactor = 2,
                RefreshRate = refreshRate,
                ColorDepth = 4,
                DisplayName = name,
                Type = DisplayType.Primary,
                IsActive = true,
                Priority = 100,
                VideoMode = "Character grid",
                RenderingMode = DisplayRenderingMode.Frame
            };
        }

        /// <summary>Per-chip sound state (volume / pan / mute / mixer binding).</summary>
        public SoundChipState SoundState { get; } = new SoundChipState();

        /// <summary>Install the video-memory fetch callback.</summary>
        /// <param name="fetcher">Callback reading the VIC bank.</param>
        public void SetMemoryFetcher(Vic1MemoryFetch fetcher) => _fetch = fetcher;

        /// <summary>Install the colour-RAM fetch callback.</summary>
        /// <param name="fetcher">Callback reading the colour nibble per cell.</param>
        public void SetColorFetcher(Vic1ColorFetch fetcher) => _colorFetch = fetcher;

        /// <summary>The current raster line.</summary>
        public int RasterLine => _rasterLine;

        // ── Bus interface ──

        /// <inheritdoc/>
        public override byte Read(uint address)
        {
            Vic1Register reg = (Vic1Register)((address - _startAddress) & 0x0F);
            switch (reg)
            {
                case Vic1Register.ROWS:
                    // Bit 7 is bit 0 of the raster line, as it is now; bits 6 to 0 are the stored value
                    // (MOS 6560/6561 data sheet, February 1980, "Explanation of control register functions", CR3).
                    return (byte)((Regs[Vic1Register.ROWS] & 0x7F) | ((_rasterLine & 0x01) << 7));
                case Vic1Register.RASTER:
                    // raster bits 8-1 (i.e. the line counter shifted right by one).
                    return (byte)((_rasterLine >> 1) & 0xFF);
                case Vic1Register.LIGHTPEN_X:
                    return OnReadLightPenX?.Invoke() ?? 0x00;
                case Vic1Register.LIGHTPEN_Y:
                    return OnReadLightPenY?.Invoke() ?? 0x00;
                case Vic1Register.POTX:
                    return OnReadPaddleX?.Invoke() ?? 0xFF;
                case Vic1Register.POTY:
                    return OnReadPaddleY?.Invoke() ?? 0xFF;
                default:
                    return Regs[reg];
            }
        }

        /// <inheritdoc/>
        public override void Write(uint address, byte value)
        {
            Vic1Register reg = (Vic1Register)((address - _startAddress) & 0x0F);

            // The raster, light-pen and paddle registers are read-only.
            if (reg == Vic1Register.RASTER || reg == Vic1Register.LIGHTPEN_X ||
                reg == Vic1Register.LIGHTPEN_Y || reg == Vic1Register.POTX || reg == Vic1Register.POTY)
            {
                return;
            }

            Regs[reg] = value;

            // Mirror the sound registers into the sound section.
            if (reg >= Vic1Register.SOUND_BASS && reg <= Vic1Register.VOLUME_AUX)
            {
                UpdateSound();
            }
        }

        /// <summary>Side-effect-free read for the debugger (no analog-input callbacks).</summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>The register value, with the live raster bits folded in.</returns>
        public byte PeekByte(uint address)
        {
            Vic1Register reg = (Vic1Register)((address - _startAddress) & 0x0F);
            switch (reg)
            {
                case Vic1Register.ROWS:
                    return (byte)((Regs[Vic1Register.ROWS] & 0x7F) | ((_rasterLine & 0x01) << 7));
                case Vic1Register.RASTER:
                    return (byte)((_rasterLine >> 1) & 0xFF);
                default:
                    return Regs[reg];
            }
        }

        // ── Scheduler tick: raster + sound ──

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick) => Tick();

        /// <inheritdoc/>
        public override void Tick()
        {
            // Advance the sound resampler and push a sample when ready.
            _sound.Clock(1);
            if (_sound.SampleReady)
            {
                _mixer?.PushSample(this, _sound.LastSample);
                _sound.SampleReady = false;
            }

            // Advance the raster beam.
            _cycleInLine++;
            if (_cycleInLine >= CyclesPerLine)
            {
                _cycleInLine = 0;
                _rasterLine++;
                HSync();
                if (_rasterLine >= TotalLines)
                {
                    _rasterLine = 0;
                    RenderFrame();
                    HasFrame();
                    VSync();
                    RecordFrameRendered();
                }
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            Regs.Reset();
            _sound.Reset();
            _rasterLine = 0;
            _cycleInLine = 0;
            ResetVideoChip();
        }

        // ── Renderer ──

        /// <summary>
        /// Render the character-cell display into the framebuffer: border fill,
        /// then the programmable grid using the screen / colour / character memory.
        /// </summary>
        /// <remarks>
        /// Best-effort geometry — the grid is placed at the programmed origin and
        /// each cell decoded in normal (1bpp) or multicolour (2bpp) mode per its
        /// colour nibble. The VIC-20 address scrambling is the machine fetcher's job.
        /// </remarks>
        public void RenderFrame()
        {
            if (_displayBuffer is null)
            {
                return;
            }

            uint border = Vic1Palette.Colors[Regs.BorderColor];
            for (int i = 0; i < _displayBuffer.Length; i++)
            {
                _displayBuffer[i] = border;
            }

            int cols = Regs.Columns;
            int rows = Regs.Rows;
            if (cols <= 0 || rows <= 0 || _fetch is null)
            {
                return;
            }
            if (cols > 32) cols = 32;
            if (rows > 32) rows = 32;

            int charHeight = Regs.CharHeight;
            int screenBase = Regs.ScreenBase;
            int charBase = Regs.CharBase;
            uint background = Vic1Palette.Colors[Regs.BackgroundColor];
            uint borderColor = Vic1Palette.Colors[Regs.BorderColor];
            uint aux = Vic1Palette.Colors[Regs.AuxColor];
            bool normal = Regs.NormalVideo;

            int originX = (Regs.OriginX * 4) & 0xFF;
            int originY = Regs.OriginY & 0xFF;

            for (int row = 0; row < rows; row++)
            {
                for (int col = 0; col < cols; col++)
                {
                    int cell = row * cols + col;
                    byte screenCode = _fetch((ushort)((screenBase + cell) & 0x3FFF));
                    byte colorNibble = _colorFetch?.Invoke(cell) ?? 0x01;
                    bool multicolor = (colorNibble & 0x08) != 0;
                    uint fg = Vic1Palette.Colors[colorNibble & 0x07];

                    for (int line = 0; line < charHeight; line++)
                    {
                        byte bits = _fetch((ushort)((charBase + screenCode * charHeight + line) & 0x3FFF));
                        int py = originY + row * charHeight + line;
                        if (py < 0 || py >= CanvasHeight)
                        {
                            continue;
                        }
                        int rowBase = py * CanvasWidth;

                        if (multicolor)
                        {
                            // 4 double-wide pixels, each a 2-bit colour selector.
                            for (int p = 0; p < 4; p++)
                            {
                                int sel = (bits >> ((3 - p) * 2)) & 0x03;
                                uint color = sel switch
                                {
                                    0 => background,
                                    1 => borderColor,
                                    2 => fg,
                                    _ => aux
                                };
                                int px = originX + col * 8 + p * 2;
                                PlotPixel(rowBase, px, color);
                                PlotPixel(rowBase, px + 1, color);
                            }
                        }
                        else
                        {
                            for (int p = 0; p < 8; p++)
                            {
                                bool on = (bits & (0x80 >> p)) != 0;
                                if (!normal)
                                {
                                    on = !on;
                                }
                                uint color = on ? fg : background;
                                PlotPixel(rowBase, originX + col * 8 + p, color);
                            }
                        }
                    }
                }
            }
        }

        // ── ISoundChip ──

        /// <inheritdoc/>
        public void SetSampleRate(int hz)
        {
            if (hz <= 0)
            {
                return;
            }
            _sound.SampleRate = hz;
        }

        /// <inheritdoc/>
        public int Render(float[] buffer, int offset, int length)
        {
            if (!SoundState.Enabled || SoundState.Muted || length <= 0)
            {
                return 0;
            }
            UpdateSound();
            int frames = 0;
            for (int frame = 0; frame < length; frame++)
            {
                float sample = _sound.GenerateSample() * SoundState.Volume;
                int idx = offset + (frame * 2);
                buffer[idx] = sample;
                buffer[idx + 1] = sample;
                frames++;
            }
            return frames;
        }

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            _mixer = mixer;
            SoundState.RegisterWithSoundMixer(mixer);
        }

        // ── Helpers ──

        private void PlotPixel(int rowBase, int px, uint color)
        {
            if (px >= 0 && px < CanvasWidth)
            {
                _displayBuffer![rowBase + px] = color;
            }
        }

        private void UpdateSound()
        {
            _sound.SetRegisters(
                Regs[Vic1Register.SOUND_BASS],
                Regs[Vic1Register.SOUND_ALTO],
                Regs[Vic1Register.SOUND_SOPRANO],
                Regs[Vic1Register.SOUND_NOISE],
                Regs.Volume);
        }
    }
}
