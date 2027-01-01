//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Machines.Base.Cassette;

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
        /// Input 3 of the multiplexer, tied to 0 V.
        /// </summary>
        public const int SourceNone = 3;

        // The sound line as a resistor network. Parts and values from the Dragon 32 circuit diagram, Dragon Data drawing
        // SA 2120, sheet 2; the line goes on to sheet 3 and the power supply board SA 2121, where it is the sound pin of
        // the UHF modulator.
        //
        //   PA2 to PA7 - 4050 buffers (IC34) - R60 330K, R59 160K, R58 80K6, R61 40K2, R57 20K, R62 10K -+- DAC
        //   +5 V - R64 100K ----------------------------------------------------------------------------+
        //   0 V  - R16 33K - R29 68K -------------------------------------------------------------------+
        //   DAC, cassette, cartridge, 0 V - 4529 (IC20) -+- SOUND
        //   PB1 (IC35) - R56 10K ------------------------+
        private const double SupplyVolts = 5.0;
        private const double DacPullUpOhms = 100_000.0;
        private const double DacToTapeOutOhms = 68_000.0 + 33_000.0;

        // 4050 at 5 V and 25 C, typical (CD4050B data sheet, section 5.3): sinks 6.4 mA at 0.4 V, and sources 1.2 mA at
        // 4.6 V, 0.4 V below the supply.
        private const double BufferLowOhms = 0.4 / 0.0064;
        private const double BufferHighOhms = 0.4 / 0.0012;

        // A switch of the 4529 that is on, 5 V, 25 C, typical (HCF4529B data sheet, "ON resistance").
        private const double MuxOhms = 470.0;

        // PB1 through R56. 6821 data sheet: port B gives 2.5 mA at 1.5 V, typical, and at most 0.4 V at 3.2 mA when low.
        // CHOICE: 4.0 V with no load, one volt of threshold of the upper transistor below the supply; the data sheet only
        // says at least 2.4 V under load. A straight line through the two points gives the output resistance.
        private const double SingleBitSeriesOhms = 10_000.0;
        private const double SingleBitHighVolts = 4.0;
        private const double SingleBitHighOhms = (SingleBitHighVolts - 1.5) / 0.0025;
        private const double SingleBitLowOhms = 0.4 / 0.0032;

        // Cassette: C35 takes the tape signal to the middle of R31 and R30, 4K7 each, between +5 V and 0 V. The signal
        // itself comes through R71 (drawn as 270 to 470 ohm, 370 here) to R46, 220 ohm. CHOICE: 5 V from peak to peak at
        // the recorder's plug, as "output from tape" is drawn for the same circuit in the TRS-80 Color Computer Technical
        // Reference Manual, figure 12 on page 32; on a real recorder it is the volume knob.
        private const double TapeVolts = 5.0;
        private const double TapeSeriesOhms = 370.0;
        private const double TapeLoadOhms = 1.0 / ((1.0 / 220.0) + (2.0 / 4_700.0));
        private const double TapeSwingVolts = TapeVolts * TapeLoadOhms / (TapeLoadOhms + TapeSeriesOhms);
        private const double TapeMiddleVolts = SupplyVolts / 2.0;
        private const double TapeSourceOhms = TapeLoadOhms * TapeSeriesOhms / (TapeLoadOhms + TapeSeriesOhms);

        // State of PB1 in the tables: an input, an output that is low, an output that is high.
        private const int SingleBitStates = 3;
        private const int DacSteps = 64;

        private static readonly double[] DacLadderOhms = { 330_000.0, 160_000.0, 80_600.0, 40_200.0, 20_000.0, 10_000.0 };
        private static readonly float[] DacLevels = BuildDacLevels();
        private static readonly float[] GroundLevels = BuildLevels(0.0, 0.0);
        private static readonly float[] TapeLowLevels = BuildLevels(TapeMiddleVolts - (TapeSwingVolts / 2.0), TapeSourceOhms);
        private static readonly float[] TapeHighLevels = BuildLevels(TapeMiddleVolts + (TapeSwingVolts / 2.0), TapeSourceOhms);
        private static readonly float[] OpenLevels = BuildOpenLevels();

        private readonly SoundChipState _state;
        private readonly AudioResampler _resampler;

        private byte _dacValue;
        private bool _singleBitEnabled;
        private bool _singleBitLevel;
        private bool _soundEnabled;
        private int _muxSource;

        // The tape on multiplexer source 1 and its signal, 0..1. No recorder connected: 0.
        private CasTape? _cassette;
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
        public void ConnectCassette(CasTape cassette)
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

        /// <summary>
        /// Voltage of the sound line as a part of the 5 V supply, for the lines as they are now.
        /// </summary>
        /// <remarks>
        /// <para><b>Calculation</b></para>
        /// Every node is the sum of source voltage times conductance, divided by the sum of the conductances:
        ///  - DAC, all bits high: each ladder resistor with the 333 ohm of its buffer to 5 V gives 192.25 uS, R64 10 uS to
        ///    5 V, and R29 with R16 9.90 uS to 0 V. 5 V x 202.25 / 212.15 = 4.77 V behind 4.7 kOhm.
        ///  - DAC, all bits low: each with 62.5 ohm to 0 V gives 195.74 uS. 5 V x 10 / 215.64 = 0.23 V.
        ///  - The Color Computer, with the same circuit, is described with 0.25 V and 4.75 V (Technical Reference Manual,
        ///    page 30).
        ///  - The sound line adds the 470 ohm of the multiplexer, and 10 kOhm to PB1 when PB1 is an output. With PB1 an
        ///    input no current flows, and the line has the voltage of the source.
        /// <para><b>Load</b></para>
        /// CHOICE: the sound pin of the modulator takes no current. The diagram gives the modulator as one part, and no
        /// document was found with the resistance of that pin.
        /// <para><b>Sources of the multiplexer</b></para>
        /// Input 3 is tied to 0 V. The cartridge input is open when no cartridge drives it, and so is the line when the
        /// multiplexer is off (its strobe is CB2): then only PB1 is left, and with PB1 an input nothing. CHOICE: such a
        /// line is at 0 V.
        /// </remarks>
        /// <returns>
        /// The level, 0 to 1.
        /// </returns>
        private float ComputeOutputLevel()
        {
            int singleBit = !_singleBitEnabled ? 0 : _singleBitLevel ? 2 : 1;
            if (!_soundEnabled) return OpenLevels[singleBit];

            switch (_muxSource)
            {
                case SourceDac:
                    return DacLevels[(singleBit * DacSteps) + (_dacValue & (DacSteps - 1))];
                case SourceCassette:
                    float low = TapeLowLevels[singleBit];
                    return low + (_cassetteLevel * (TapeHighLevels[singleBit] - low));
                case SourceCartridge:
                    return OpenLevels[singleBit];
                default:
                    return GroundLevels[singleBit];
            }
        }

        // The DAC node for each of the 64 values, then the sound line for the three states of PB1.
        private static float[] BuildDacLevels()
        {
            float[] levels = new float[SingleBitStates * DacSteps];
            for (int value = 0; value < DacSteps; value++)
            {
                double siemens = (1.0 / DacPullUpOhms) + (1.0 / DacToTapeOutOhms);
                double amperes = SupplyVolts / DacPullUpOhms;
                for (int bit = 0; bit < DacLadderOhms.Length; bit++)
                {
                    bool high = ((value >> bit) & 1) != 0;
                    double branch = 1.0 / (DacLadderOhms[bit] + (high ? BufferHighOhms : BufferLowOhms));
                    siemens += branch;
                    if (high) amperes += SupplyVolts * branch;
                }

                float[] line = BuildLevels(amperes / siemens, 1.0 / siemens);
                for (int state = 0; state < SingleBitStates; state++) levels[(state * DacSteps) + value] = line[state];
            }
            return levels;
        }

        // The sound line with one input of the multiplexer on it, for the three states of PB1.
        private static float[] BuildLevels(double volts, double ohms)
        {
            double source = 1.0 / (ohms + MuxOhms);
            double low = 1.0 / (SingleBitSeriesOhms + SingleBitLowOhms);
            double high = 1.0 / (SingleBitSeriesOhms + SingleBitHighOhms);
            return new float[]
            {
                (float)(volts / SupplyVolts),
                (float)(volts * source / (source + low) / SupplyVolts),
                (float)(((volts * source) + (SingleBitHighVolts * high)) / (source + high) / SupplyVolts),
            };
        }

        // The sound line with nothing on it but PB1.
        private static float[] BuildOpenLevels()
            => new float[] { 0.0f, 0.0f, (float)(SingleBitHighVolts / SupplyVolts) };
    }
}
