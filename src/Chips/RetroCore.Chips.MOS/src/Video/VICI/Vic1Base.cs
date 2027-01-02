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
        /// <summary>
        /// Raster lines per frame (PAL 312 / NTSC 261).
        /// </summary>
        protected readonly int TotalLines;

        /// <summary>
        /// Chip cycles per raster line (PAL 71 / NTSC 65).
        /// </summary>
        protected readonly int CyclesPerLine;

        /// <summary>
        /// The chip clock in Hz (PAL ≈ 1.108 MHz / NTSC ≈ 1.023 MHz).
        /// </summary>
        protected readonly float ClockHz;

        /// <summary>
        /// The 16-register file.
        /// </summary>
        protected readonly Vic1Registers Registers = new Vic1Registers();

        private readonly Vic1Sound _sound = new Vic1Sound();
        private ISoundMixer? _mixer;

        private Vic1MemoryFetch? _memoryFetch;
        private Vic1ColorFetch? _colorFetch;

        private int _rasterLine;
        private int _cycleInLine;

        /// <summary>
        /// Framebuffer canvas — fixed size that accommodates the maximum grid + border.
        /// </summary>
        protected const int CanvasWidth = 256;

        /// <summary>
        /// Framebuffer canvas height.
        /// </summary>
        protected const int CanvasHeight = 256;

        /// <summary>
        /// Raised when the guest reads the paddle-X A/D ($9008). Host returns the value.
        /// </summary>
        public event Vic1AnalogInput? OnReadPaddleX;

        /// <summary>
        /// Raised when the guest reads the paddle-Y A/D ($9009).
        /// </summary>
        public event Vic1AnalogInput? OnReadPaddleY;

        /// <summary>
        /// Raised when the guest reads the light-pen X position ($9006).
        /// </summary>
        public event Vic1AnalogInput? OnReadLightPenX;

        /// <summary>
        /// Raised when the guest reads the light-pen Y position ($9007).
        /// </summary>
        public event Vic1AnalogInput? OnReadLightPenY;

        /// <summary>
        /// Construct the engine at <paramref name="startAddress"/> (typically
        /// <c>$9000</c>) with the given raster geometry and clock.
        /// </summary>
        /// <param name="startAddress">
        /// Base address of the 16-register block.
        /// </param>
        /// <param name="totalLines">
        /// Raster lines per frame.
        /// </param>
        /// <param name="cyclesPerLine">
        /// Chip cycles per raster line.
        /// </param>
        /// <param name="clockHz">
        /// Chip clock in Hz.
        /// </param>
        /// <param name="refreshRate">
        /// Nominal refresh rate in Hz.
        /// </param>
        /// <param name="name">
        /// Diagnostic name.
        /// </param>
        protected Vic1Base(uint startAddress, int totalLines, int cyclesPerLine, float clockHz, double refreshRate, string name)
            : base(startAddress, Vic1Registers.Count, name)
        {
            TotalLines = totalLines;
            CyclesPerLine = cyclesPerLine;
            ClockHz = clockHz;
            _sound.ClockHz = clockHz;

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

        /// <summary>
        /// Per-chip sound state (volume / pan / mute / mixer binding).
        /// </summary>
        public SoundChipState SoundState { get; } = new SoundChipState();

        /// <summary>
        /// The current raster line.
        /// </summary>
        public int RasterLine => _rasterLine;

        /// <summary>
        /// Install the video-memory fetch callback.
        /// </summary>
        /// <param name="fetcher">
        /// Callback reading the VIC bank.
        /// </param>
        public void SetMemoryFetcher(Vic1MemoryFetch fetcher) => _memoryFetch = fetcher;

        /// <summary>
        /// Install the colour-RAM fetch callback.
        /// </summary>
        /// <param name="fetcher">
        /// Callback reading the colour nibble per cell.
        /// </param>
        public void SetColorFetcher(Vic1ColorFetch fetcher) => _colorFetch = fetcher;

        // ── Bus interface ──

        /// <inheritdoc/>
        public override byte Read(uint address)
        {
            Vic1Register register = (Vic1Register)((address - _startAddress) & 0x0F);
            switch (register)
            {
                case Vic1Register.ROWS:
                    // Bit 7 is bit 0 of the raster line, as it is now; bits 6 to 0 are the stored value
                    // (MOS 6560/6561 data sheet, February 1980, "Explanation of control register functions", CR3).
                    return (byte)((Registers[Vic1Register.ROWS] & 0x7F) | ((_rasterLine & 0x01) << 7));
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
                    return Registers[register];
            }
        }

        /// <inheritdoc/>
        public override void Write(uint address, byte value)
        {
            Vic1Register register = (Vic1Register)((address - _startAddress) & 0x0F);

            // The raster, light-pen and paddle registers are read-only.
            if (register == Vic1Register.RASTER || register == Vic1Register.LIGHTPEN_X ||
                register == Vic1Register.LIGHTPEN_Y || register == Vic1Register.POTX || register == Vic1Register.POTY)
            {
                return;
            }

            Registers[register] = value;

            // Mirror the sound registers into the sound section.
            if (register >= Vic1Register.SOUND_BASS && register <= Vic1Register.VOLUME_AUX)
            {
                UpdateSound();
            }
        }

        /// <summary>
        /// Side-effect-free read for the debugger (no analog-input callbacks).
        /// </summary>
        /// <param name="address">
        /// Full bus address.
        /// </param>
        /// <returns>
        /// The register value, with the live raster bits folded in.
        /// </returns>
        public override byte PeekByte(uint address)
        {
            Vic1Register register = (Vic1Register)((address - _startAddress) & 0x0F);
            switch (register)
            {
                case Vic1Register.ROWS:
                    return (byte)((Registers[Vic1Register.ROWS] & 0x7F) | ((_rasterLine & 0x01) << 7));
                case Vic1Register.RASTER:
                    return (byte)((_rasterLine >> 1) & 0xFF);
                default:
                    return Registers[register];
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
            Registers.Reset();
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

            uint border = Vic1Palette.Colors[Registers.BorderColor];
            for (int i = 0; i < _displayBuffer.Length; i++)
            {
                _displayBuffer[i] = border;
            }

            int columns = Registers.Columns;
            int rows = Registers.Rows;
            if (columns <= 0 || rows <= 0 || _memoryFetch is null)
            {
                return;
            }
            if (columns > 32)
            {
                columns = 32;
            }
            if (rows > 32)
            {
                rows = 32;
            }

            int characterHeight = Registers.CharacterHeight;
            int screenBase = Registers.ScreenBase;
            int characterBase = Registers.CharacterBase;
            uint background = Vic1Palette.Colors[Registers.BackgroundColor];
            uint borderColor = Vic1Palette.Colors[Registers.BorderColor];
            uint auxiliary = Vic1Palette.Colors[Registers.AuxiliaryColor];
            bool isNormalVideo = Registers.NormalVideo;

            int originX = (Registers.OriginX * 4) & 0xFF;
            int originY = Registers.OriginY & 0xFF;

            for (int row = 0; row < rows; row++)
            {
                for (int col = 0; col < columns; col++)
                {
                    int cell = row * columns + col;
                    byte screenCode = _memoryFetch((ushort)((screenBase + cell) & 0x3FFF));
                    byte colorNibble = _colorFetch?.Invoke(cell) ?? 0x01;
                    bool isMulticolor = (colorNibble & 0x08) != 0;
                    uint foreground = Vic1Palette.Colors[colorNibble & 0x07];

                    for (int line = 0; line < characterHeight; line++)
                    {
                        byte bits = _memoryFetch((ushort)((characterBase + screenCode * characterHeight + line) & 0x3FFF));
                        int y = originY + row * characterHeight + line;
                        if (y < 0 || y >= CanvasHeight)
                        {
                            continue;
                        }
                        int rowBase = y * CanvasWidth;

                        if (isMulticolor)
                        {
                            // 4 double-wide pixels, each a 2-bit colour selector.
                            for (int pixel = 0; pixel < 4; pixel++)
                            {
                                int selector = (bits >> ((3 - pixel) * 2)) & 0x03;
                                uint color = selector switch
                                {
                                    0 => background,
                                    1 => borderColor,
                                    2 => foreground,
                                    _ => auxiliary
                                };
                                int x = originX + col * 8 + pixel * 2;
                                PlotPixel(rowBase, x, color);
                                PlotPixel(rowBase, x + 1, color);
                            }
                        }
                        else
                        {
                            for (int pixel = 0; pixel < 8; pixel++)
                            {
                                bool on = (bits & (0x80 >> pixel)) != 0;
                                if (!isNormalVideo)
                                {
                                    on = !on;
                                }
                                uint color = on ? foreground : background;
                                PlotPixel(rowBase, originX + col * 8 + pixel, color);
                            }
                        }
                    }
                }
            }
        }

        #region ISoundChip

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
                int index = offset + (frame * 2);
                buffer[index] = sample;
                buffer[index + 1] = sample;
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

        #endregion

        // ── Helpers ──

        private void PlotPixel(int rowBase, int x, uint color)
        {
            if (x >= 0 && x < CanvasWidth)
            {
                _displayBuffer![rowBase + x] = color;
            }
        }

        private void UpdateSound()
        {
            _sound.SetRegisters(
                Registers[Vic1Register.SOUND_BASS],
                Registers[Vic1Register.SOUND_ALTO],
                Registers[Vic1Register.SOUND_SOPRANO],
                Registers[Vic1Register.SOUND_NOISE],
                Registers.Volume);
        }
    }
}
