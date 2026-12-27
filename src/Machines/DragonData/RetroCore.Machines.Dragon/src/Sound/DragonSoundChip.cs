//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Machines.Dragon.Cassette;

namespace RetroCore.Machines.Dragon.Sound
{
    /// <summary>
    /// The Dragon 32/64 sound output: a 6-bit DAC and other sources through an analogue
    /// multiplexer, plus the 1-bit sound line, all set by the two PIAs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The lines, from the Dragon/CoCo PIA register map:
    /// </para>
    /// <list type="bullet">
    /// <item><description>PIA1 port A bits 2-7 ($FF20): the 6-bit DAC.</description></item>
    /// <item><description>PIA1 port B bit 1 ($FF22): the 1-bit sound output. It only drives the sound line while the pin is an output (data direction bit 1 set).</description></item>
    /// <item><description>PIA1 CB2 ($FF23 bit 3, CB2 as a set/reset output): SOUND ENABLE. It switches the analogue multiplexer's output onto the sound line.</description></item>
    /// <item><description>PIA0 CA2 ($FF01 bit 3) and PIA0 CB2 ($FF03 bit 3): the multiplexer select, CA2 the low bit and CB2 the high bit. 0 = DAC, 1 = cassette, 2 = cartridge, 3 = none. The same two lines select the joystick axis and port, because it is the same multiplexer.</description></item>
    /// </list>
    /// <para>
    /// <b>Timing.</b> Programs make tones by changing the DAC or the 1-bit line thousands of times
    /// a second, so every change is applied at the CPU cycle it happened. Each setter takes the
    /// machine's cycle count; the chip first lets the old output level run up to that time
    /// (<see cref="AudioResampler.AdvanceTo(long, float)"/>), then applies the change. The resampler turns the
    /// stepped wave into host-rate samples and pushes them into the mixer. The machine's
    /// DeviceScheduler also calls <see cref="Clock"/> every few hundred cycles so a level that
    /// does not change still reaches the mixer on time.
    /// </para>
    /// <para>
    /// <b>Levels.</b> The output is the voltage on the sound line, divided by its 4.70 V maximum.
    /// The voltages are bench measurements of a real Dragon's audio output. The 1-bit line
    /// changes how the multiplexer's output is loaded, so each source has its own gain and offset
    /// for "1-bit not driven", "1-bit driven low" and "1-bit driven high".
    /// </para>
    /// <para>
    /// <b>Cassette.</b> The tape's own wave is the input of source 1 (<see cref="ConnectCassette"/>), so
    /// a tape is heard while it loads when the program puts that source on the sound line. The chip moves
    /// the tape on to the time it makes samples for, and takes each step of the wave at its own cycle.
    /// </para>
    /// <para>
    /// Not modelled, see BUGS.md: the cartridge input to the multiplexer carries no signal here, and
    /// that path's levels were never measured.
    /// </para>
    /// </remarks>
    // NOTE on Cli chip-browser decoration (retrocore-chip-cli-decoration skill):
    //
    // The Dragon sound subsystem has no bus-accessible registers of its own. All control goes
    // through the two PIAs, so:
    //   - [Chip] identity + sound metadata is in place.
    //   - NO [ChipRegisterMap]. To drive the sound, write the PIA registers
    //     (chip.write "MC6821 PIA" PeripheralA <value>).
    //   - sound.list / sound.info / sound.volume / sound.mute / sound.pan work through the
    //     ISoundChip surface.
    //   - DacValue / SingleBitEnabled / SingleBitLevel / SoundEnabled / MuxSource / OutputLevel
    //     are there for debug inspection and tests.
    [Chip(895_000,
        Name = "Dragon Sound",
        Description = "6-bit DAC, analogue multiplexer and 1-bit sound, driven by the PIAs",
        Manufacturer = "Dragon Data",
        PartNumber = "N/A",
        Year = 1982,
        Channels = 2,
        HasNoiseGenerator = false,
        HasEnvelopeGenerator = false)]
    public sealed class DragonSoundChip : IChip, ISoundChip, ISchedulableDevice
    {
        /// <summary>
        /// Multiplexer source 0: the 6-bit DAC.
        /// </summary>
        public const int SourceDac = 0;

        /// <summary>
        /// Multiplexer source 1: the cassette input.
        /// </summary>
        public const int SourceCassette = 1;

        /// <summary>
        /// Multiplexer source 2: the cartridge sound input.
        /// </summary>
        public const int SourceCartridge = 2;

        /// <summary>
        /// Multiplexer source 3: nothing connected.
        /// </summary>
        public const int SourceNone = 3;

        // Highest voltage measured on the sound line; levels are given as a fraction of it.
        private const float MaxVolts = 4.70f;

        // Bench measurements of a real Dragon's sound line, in volts. Row: the multiplexer
        // source (DAC, cassette, cartridge, none). Column: the 1-bit line, 0 = not driven (PB1 is
        // an input), 1 = driven low, 2 = driven high.
        // Output volts = source input (0..1) × gain + offset.
        //
        // The cartridge row is zero because it has no measurement (BUGS.md), not because the
        // real line reads 0 V.
        private static readonly float[] SourceGainVolts =
        {
            4.50f, 2.84f, 3.40f,   // DAC
            0.50f, 0.40f, 0.50f,   // cassette
            0.00f, 0.00f, 0.00f,   // cartridge (not measured)
            0.00f, 0.00f, 0.00f,   // none
        };

        private static readonly float[] SourceOffsetVolts =
        {
            0.20f, 0.18f, 1.30f,   // DAC
            2.05f, 1.60f, 2.35f,   // cassette
            0.00f, 0.00f, 0.00f,   // cartridge (not measured)
            0.00f, 0.00f, 0.00f,   // none
        };

        // With SOUND ENABLE low the multiplexer is off the line and only the 1-bit output drives
        // it: 0 V when driven low, 3.90 V when driven high.
        private const float SingleBitHighVolts = 3.90f;

        private readonly SoundChipState _state;
        private readonly AudioResampler _resampler;

        private byte _dacValue;
        private bool _singleBitEnabled;
        private bool _singleBitLevel;
        private bool _soundEnabled;
        private int _muxSource;

        // The tape on multiplexer source 1 and its signal, 0..1. No recorder connected: 0.
        private DragonCassette? _cassette;
        private float _cassetteLevel;

        // The sound line level the current state gives, 0..1 of MaxVolts.
        private float _outputLevel;

        /// <summary>Friendly identifier for diagnostics and the Cli chip browser.</summary>
        public string Name => "Dragon Sound";

        /// <summary>Chip-family identifier.</summary>
        public string ChipType => "Sound";

        /// <summary>Whether the chip is enabled.</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>
        /// Creates the Dragon sound output.
        /// </summary>
        /// <param name="cpuClockHz">
        /// The CPU clock in Hz. The cycle times given to the setters count cycles of this clock.
        /// </param>
        public DragonSoundChip(long cpuClockHz)
        {
            _state = new SoundChipState
            {
                Volume = 0.5f,
                Pan = 0.0f
            };
            _resampler = new AudioResampler(cpuClockHz, 44100, PushSample);
            _muxSource = SourceDac;
            _outputLevel = ComputeOutputLevel();
        }

        /// <inheritdoc/>
        public SoundChipState SoundState => _state;

        /// <summary>
        /// The 6-bit DAC value last written through PIA1 port A (0..63).
        /// </summary>
        public byte DacValue => _dacValue;

        /// <summary>
        /// True while PIA1 PB1 is an output, so the 1-bit line drives the sound line.
        /// </summary>
        public bool SingleBitEnabled => _singleBitEnabled;

        /// <summary>
        /// The level PIA1 PB1 drives.
        /// </summary>
        public bool SingleBitLevel => _singleBitLevel;

        /// <summary>
        /// True while PIA1 CB2 (SOUND ENABLE) is high.
        /// </summary>
        public bool SoundEnabled => _soundEnabled;

        /// <summary>
        /// The multiplexer source PIA0 CA2 / CB2 select: <see cref="SourceDac"/>,
        /// <see cref="SourceCassette"/>, <see cref="SourceCartridge"/> or <see cref="SourceNone"/>.
        /// </summary>
        public int MuxSource => _muxSource;

        /// <summary>
        /// The sound line level the current state gives, as a fraction of 4.70 V.
        /// </summary>
        public float OutputLevel => _outputLevel;

        /// <summary>
        /// The cycle time up to which the output has been turned into samples.
        /// </summary>
        public long SampledUpToTick => _resampler.LastTick;

        /// <summary>
        /// Connects the cassette recorder's output to multiplexer source 1.
        /// </summary>
        /// <param name="cassette">
        /// The machine's cassette recorder, on the same CPU clock.
        /// </param>
        public void ConnectCassette(DragonCassette cassette)
        {
            _cassette = cassette;
            _cassetteLevel = cassette.Level;
            cassette.LevelChanged = WriteCassetteLevel;
            _outputLevel = ComputeOutputLevel();
        }

        /// <inheritdoc/>
        public void SetSampleRate(int hz)
        {
            _resampler.SetSampleRate(hz);
        }

        /// <summary>
        /// Back to the power-on state: DAC 0, 1-bit line not driven, SOUND ENABLE low, DAC selected.
        /// </summary>
        /// <remarks>
        /// The resampler keeps its time, so samples already in flight are not lost; the next
        /// change or <see cref="Clock"/> carries on from there.
        /// </remarks>
        public void Reset()
        {
            _dacValue = 0;
            _singleBitEnabled = false;
            _singleBitLevel = false;
            _soundEnabled = false;
            _muxSource = SourceDac;
            _outputLevel = ComputeOutputLevel();
        }

        /// <summary>
        /// The DAC value changes (PIA1 port A bits 2-7).
        /// </summary>
        /// <param name="value6bit">
        /// DAC value, 0..63 (the port value shifted right by 2).
        /// </param>
        /// <param name="cpuTick">
        /// The CPU cycle time of the write.
        /// </param>
        public void WriteDac(byte value6bit, long cpuTick)
        {
            RunTo(cpuTick);
            _dacValue = (byte)(value6bit & 0x3F);
            _outputLevel = ComputeOutputLevel();
        }

        /// <summary>
        /// The 1-bit sound pin changes (PIA1 PB1).
        /// </summary>
        /// <param name="isOutput">
        /// True when PB1 is set as an output in the data direction register.
        /// </param>
        /// <param name="level">
        /// The level PB1 drives.
        /// </param>
        /// <param name="cpuTick">
        /// The CPU cycle time of the write.
        /// </param>
        public void WriteSingleBit(bool isOutput, bool level, long cpuTick)
        {
            RunTo(cpuTick);
            _singleBitEnabled = isOutput;
            _singleBitLevel = level;
            _outputLevel = ComputeOutputLevel();
        }

        /// <summary>
        /// SOUND ENABLE changes (PIA1 CB2).
        /// </summary>
        /// <param name="enabled">
        /// The CB2 level; high switches the multiplexer onto the sound line.
        /// </param>
        /// <param name="cpuTick">
        /// The CPU cycle time of the write.
        /// </param>
        public void SetSoundEnable(bool enabled, long cpuTick)
        {
            RunTo(cpuTick);
            _soundEnabled = enabled;
            _outputLevel = ComputeOutputLevel();
        }

        /// <summary>
        /// The low multiplexer select bit changes (PIA0 CA2).
        /// </summary>
        /// <param name="high">
        /// The CA2 level.
        /// </param>
        /// <param name="cpuTick">
        /// The CPU cycle time of the write.
        /// </param>
        public void SetMuxSelectLow(bool high, long cpuTick)
        {
            RunTo(cpuTick);
            _muxSource = high ? (_muxSource | 1) : (_muxSource & 2);
            _outputLevel = ComputeOutputLevel();
        }

        /// <summary>
        /// The high multiplexer select bit changes (PIA0 CB2).
        /// </summary>
        /// <param name="high">
        /// The CB2 level.
        /// </param>
        /// <param name="cpuTick">
        /// The CPU cycle time of the write.
        /// </param>
        public void SetMuxSelectHigh(bool high, long cpuTick)
        {
            RunTo(cpuTick);
            _muxSource = high ? (_muxSource | 2) : (_muxSource & 1);
            _outputLevel = ComputeOutputLevel();
        }

        /// <summary>
        /// Called by the DeviceScheduler: turns the output up to this cycle into samples, so a
        /// level that is not changing still reaches the mixer on time.
        /// </summary>
        /// <param name="tick">
        /// The scheduler tick; its CPU cycle count is the time reached.
        /// </param>
        public void Clock(in SchedulerTick tick)
        {
            RunTo(tick.CpuTick);
        }

        /// <summary>
        /// Pull rendering is not used: the chip pushes its samples into the mixer as machine time
        /// passes. Always returns 0 frames.
        /// </summary>
        /// <param name="buffer">
        /// Not used.
        /// </param>
        /// <param name="offset">
        /// Not used.
        /// </param>
        /// <param name="length">
        /// Not used.
        /// </param>
        /// <returns>
        /// Always 0.
        /// </returns>
        public int Render(float[] buffer, int offset, int length) => 0;

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            _state.RegisterWithSoundMixer(mixer);
        }

        // Makes the output up to this cycle. The tape goes first: it calls WriteCassetteLevel for each step of its wave on
        // the way, so those land before the rest of the stretch.
        private void RunTo(long cpuTick)
        {
            _cassette?.MoveTo(cpuTick);
            _resampler.AdvanceTo(cpuTick, _outputLevel);
        }

        private void WriteCassetteLevel(float level, long cpuTick)
        {
            // Off the sound line the level is only remembered: nothing changes there.
            bool heard = _soundEnabled && _muxSource == SourceCassette;
            if (heard)
            {
                _resampler.AdvanceTo(cpuTick, _outputLevel);
            }

            _cassetteLevel = level;
            if (heard)
            {
                _outputLevel = ComputeOutputLevel();
            }
        }

        private void PushSample(float sample)
        {
            ISoundMixer? mixer = _state.Mixer;
            if (mixer != null && IsEnabled) mixer.PushSample(this, sample);
        }

        // The voltage on the sound line for the current state, as a fraction of MaxVolts.
        private float ComputeOutputLevel()
        {
            int singleBitIndex = _singleBitEnabled ? (_singleBitLevel ? 2 : 1) : 0;

            if (!_soundEnabled)
            {
                // Multiplexer off the line: only a driven-high 1-bit pin puts a voltage on it.
                // With the pin not driven either, nothing drives the line.
                return singleBitIndex == 2 ? SingleBitHighVolts / MaxVolts : 0.0f;
            }

            // The cartridge input is not fed (BUGS.md).
            float input = 0.0f;
            if (_muxSource == SourceDac)
            {
                input = _dacValue / 63.0f;
            }
            else if (_muxSource == SourceCassette)
            {
                input = _cassetteLevel;
            }

            int index = (_muxSource * 3) + singleBitIndex;
            float volts = (input * SourceGainVolts[index]) + SourceOffsetVolts[index];
            return volts / MaxVolts;
        }
    }
}
