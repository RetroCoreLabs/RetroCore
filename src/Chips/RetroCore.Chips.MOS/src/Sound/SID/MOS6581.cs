//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.MOS.Sound.SID
{
    /// <summary>
    /// The MOS 6581 / 8580 SID (Sound Interface Device): three voices with
    /// independent oscillators + ADSR envelopes, ring modulation, hard sync, and
    /// a programmable multimode analog filter. The primary sound chip of the
    /// Commodore 64 and 128.
    /// </summary>
    /// <remarks>
    /// The chip is attached to the system bus by the owning machine (typically at
    /// <c>$D400</c>); register selection uses the low 5 bits of the offset from
    /// <see cref="StartAddress"/> (the SID decodes 5 address lines, so its 25
    /// registers mirror every 32 bytes through the <c>$D400-$D7FF</c> page).
    ///
    /// Audio is delivered push-style: <see cref="Tick"/> advances the engine one
    /// SID clock and pushes a mono sample into the registered
    /// <see cref="ISoundMixer"/> whenever the resampler crosses a sample boundary.
    /// A pull-style <see cref="Render"/> path is also provided for hosts that pull
    /// frames on demand. The waveform / ADSR / filter model is the Cadaver/jsSID
    /// port in <see cref="SidEngine"/>.
    /// </remarks>
    [Chip(985248,
        Name = "MOS 6581 SID",
        Description = "Sound Interface Device (SID) — 3 voices, ADSR, ring mod, sync, multimode filter",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6581",
        Year = 1982,
        Channels = 3,
        HasNoiseGenerator = true,
        HasEnvelopeGenerator = true)]
    [ChipRegisterMap(typeof(SidRegister))]
    public sealed class MOS6581 : ChipBase, IMemoryDevice, ISoundChip
    {
        private SidEngine _engine = new SidEngine();
        private ISoundMixer? _mixer;

        private uint _startAddress;
        private uint _endAddress;
        private ushort _memoryType;

        /// <summary>
        /// Construct a SID mapped at <paramref name="startAddress"/> (typically
        /// <c>$D400</c> on the C64). The chip owns a 32-byte register window.
        /// </summary>
        /// <param name="startAddress">Base address of the register block.</param>
        /// <param name="name">Diagnostic name.</param>
        public MOS6581(uint startAddress = 0xD400, string name = "MOS6581")
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + 0x1F;
        }

        /// <summary>Per-chip sound state (volume / pan / mute / mixer binding).</summary>
        public SoundChipState SoundState { get; } = new SoundChipState();

        /// <summary>
        /// CPU clock driving the SID — PAL 985248 Hz, NTSC 1022727 Hz. Affects the
        /// pitch/sample-rate relationship.
        /// </summary>
        public float CpuClockSpeed
        {
            get => _engine.CpuClockSpeed;
            set => _engine.CpuClockSpeed = value;
        }

        // ── IMemoryDevice ──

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

        /// <summary>Configure the address window owned by this chip on the system bus.</summary>
        /// <param name="startAddress">First address (inclusive).</param>
        /// <param name="endAddress">Last address (inclusive).</param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            return _engine.ReadByte((int)((address - _startAddress) & 0x1F));
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            _engine.WriteByte((int)((address - _startAddress) & 0x1F), value);
        }

        /// <summary>
        /// Side-effect-free register read for the debugger / CLI chip browser.
        /// A write-only register shows the value stored in it; a real read
        /// (<see cref="ReadByte"/>) gives the last byte on the chip's data lines instead.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>The stored register value.</returns>
        public byte PeekByte(uint address)
        {
            return _engine.PeekByte((int)((address - _startAddress) & 0x1F));
        }

        // ── ChipBase ──

        /// <summary>
        /// Advance the SID one SID clock and push a finished sample into the mixer
        /// when the resampler produces one.
        /// </summary>
        public override void Tick()
        {
            _engine.Clock(1);
            if (_engine.SampleReady)
            {
                _mixer?.PushSample(this, _engine.LastSample);
                _engine.SampleReady = false;
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _engine.Reset();
        }

        // ── ISoundChip ──

        /// <inheritdoc/>
        public void SetSampleRate(int hz)
        {
            if (hz <= 0)
            {
                return;
            }
            // SoundState.SampleRate is owned by the mixer; we only retune the engine.
            _engine.SampleRate = hz;
        }

        /// <inheritdoc/>
        public int Render(float[] buffer, int offset, int length)
        {
            if (!SoundState.Enabled || SoundState.Muted || length <= 0)
            {
                return 0;
            }

            int framesRendered = 0;
            for (int frame = 0; frame < length; frame++)
            {
                float sample = _engine.GenerateSample() * SoundState.Volume;

                // Equal-power-ish constant stereo pan (matches the legacy SID pan path).
                float left = sample * (1.0f - System.Math.Max(0, SoundState.Pan));
                float right = sample * (1.0f + System.Math.Min(0, SoundState.Pan));

                int idx = offset + (frame * 2);
                buffer[idx] = left;
                buffer[idx + 1] = right;
                framesRendered++;
            }
            return framesRendered;
        }

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            _mixer = mixer;
            SoundState.RegisterWithSoundMixer(mixer);
        }
    }
}
