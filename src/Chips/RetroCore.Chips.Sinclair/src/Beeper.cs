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

namespace RetroCore.Chips.Sinclair
{
    /// <summary>
    /// What the sound pin of the ULA drives.
    /// </summary>
    public enum BeeperCircuit
    {
        /// <summary>
        /// The loudspeaker of the 16K and 48K Spectrum, behind two silicon junctions.
        /// </summary>
        Loudspeaker = 0,

        /// <summary>
        /// The sound modulator of the Spectrum 128, which has no loudspeaker.
        /// </summary>
        Television,
    }

    /// <summary>
    /// The sound of the ZX Spectrum's ULA: one pin that two bits of port $FE set to one of four voltages.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Written from these documents, named in the comments by the words in front:
    /// </para>
    ///  - Manual 48: Sinclair, "Servicing Manual for ZX Spectrum".
    ///  - Manual 128: Sinclair, "Servicing Manual for Spectrum 128".
    ///  - Drawing: the circuit diagram of the ZX Spectrum, issue 3B.
    ///  - Reference: World of Spectrum, "48K ZX Spectrum Reference", the section on port $FE. It has the voltages, which
    ///    Sinclair does not give.
    /// <para>
    /// Bit 4 of the port is the loudspeaker bit (EAR), and bit 3 is the bit for the cassette recorder (MIC). Both work on
    /// the same pin, so the cassette bit is heard as far as the circuit behind the pin lets it through.
    /// </para>
    /// </remarks>
    [Chip(0,
        Name = "Beeper",
        Manufacturer = "Sinclair Research",
        Description = "1-bit loudspeaker of the ZX Spectrum, driven by the ULA",
        PartNumber = "1-bit speaker",
        Year = 1982,
        Channels = 1)]
    public sealed class Beeper : ChipBase, ISoundChip, IWakeableDevice
    {
        private const int DefaultClockHz = 3_500_000;
        private const int DefaultSampleRateHz = 44_100;

        // The sample value is summed in whole numbers, so it does not matter in how many parts a sample is made.
        private const int LevelOne = 1 << 20;

        private const int Mic = 1;
        private const int Ear = 2;

        // A silicon junction takes about 0.65 V. That is the usual round number for silicon and not a measurement on this
        // board. There are two of them between the pin and the loudspeaker: diode D9 and the base of TR7, which only
        // follows its base (Drawing).
        private const double TwoJunctionsVolts = 2 * 0.65;

        // The Spectrum 128 has C123, 1 microfarad, and R112, 68 kilohm, between the ULA and the modulator (Manual 128,
        // pages 1.13 and 5.7). What the input of the modulator adds to the resistor is not known.
        //
        // The 48K has no capacitor there, and its loudspeaker moves but makes no sound on a steady level. The same filter
        // takes the steady level away for it.
        private const double SteadyCornerHz = 1 / (2 * Math.PI * 68_000 * 1e-6);    // 2.3 Hz

        // The voltage on the pin of an issue 3 board for each setting of the two bits (Reference): MIC is bit 0 of the
        // index, EAR bit 1. An issue 2 board has 0.39, 0.73, 3.66 and 3.79 V. No measurement of the Spectrum 128 is known
        // to us; the same values are used for it.
        private static ReadOnlySpan<double> PinVolts => [0.34, 0.66, 3.56, 3.70];

        // The level for each setting of the bits. EAR alone is LevelOne.
        private readonly int[] _levels = new int[4];

        private DeviceWake? _wake;
        private FilterStage _steady = FilterStage.HighPass(SteadyCornerHz, DefaultSampleRateHz);
        private BeeperCircuit _circuit;
        private int _clockHz = DefaultClockHz;
        private int _sampleRate = DefaultSampleRateHz;
        private float _magnitude = 1f;
        private int _bits;

        // The sample being made. A clock lasts _sampleRate units and a sample _clockHz units, both whole numbers, so the
        // samples never drift against the clock.
        private long _unitsDone;
        private long _sum;

        // Clocks that have gone by and are not played yet, and how many of them fill the sample.
        private long _clocksOwed;
        private long _clocksToSample = 1;

        /// <summary>
        /// Makes the loudspeaker. <see cref="Initialize"/> sets its clock.
        /// </summary>
        /// <param name="name">
        /// The name shown in logs and chip lists.
        /// </param>
        public Beeper(string name = "Beeper")
        {
            Name = name;
            MakeLevels();
        }

        /// <inheritdoc/>
        public SoundChipState SoundState { get; } = new SoundChipState();

        /// <summary>
        /// The last sample, without its steady part.
        /// </summary>
        public float CurrentSample { get; private set; }

        /// <summary>
        /// What the pin drives.
        /// </summary>
        public BeeperCircuit Circuit
        {
            get => _circuit;
            set
            {
                CatchUp();
                _circuit = value;
                MakeLevels();
            }
        }

        /// <summary>
        /// Sets the clock, the sample rate and the loudness.
        /// </summary>
        /// <param name="cpuFrequencyHz">
        /// How often <see cref="Tick"/> is called in a second.
        /// </param>
        /// <param name="audioSampleRate">
        /// The sample rate in Hz.
        /// </param>
        /// <param name="magnitude">
        /// The step that the loudspeaker bit alone makes in the samples.
        /// </param>
        public void Initialize(int cpuFrequencyHz, int audioSampleRate, float magnitude)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cpuFrequencyHz);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(audioSampleRate);
            CatchUp();
            _clockHz = cpuFrequencyHz;
            _magnitude = magnitude;
            SetSampleRate(audioSampleRate);
        }

        /// <summary>
        /// Sets the loudspeaker bit, with the cassette bit off.
        /// </summary>
        /// <param name="soundOn">
        /// Bit 4 of port $FE.
        /// </param>
        public void SetSound(bool soundOn) => SetOutput(soundOn, false);

        /// <summary>
        /// Sets both bits that work on the sound pin.
        /// </summary>
        /// <param name="ear">
        /// Bit 4 of port $FE, the loudspeaker.
        /// </param>
        /// <param name="mic">
        /// Bit 3 of port $FE as a level: true is the higher voltage on the pin.
        /// </param>
        public void SetOutput(bool ear, bool mic)
        {
            int bits = (ear ? Ear : 0) | (mic ? Mic : 0);
            if (bits == _bits) return;
            CatchUp();
            _bits = bits;
        }

        /// <summary>
        /// Sets the rate of the samples. The one being made is dropped, because its length changes.
        /// </summary>
        /// <param name="hz">
        /// The rate in Hz. Values of 0 and less are ignored.
        /// </param>
        public void SetSampleRate(int hz)
        {
            if (hz <= 0) return;
            CatchUp();
            _sampleRate = hz;
            _steady = FilterStage.HighPass(SteadyCornerHz, hz);
            DropSample();
        }

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            CatchUp();
            SoundState.RegisterWithSoundMixer(mixer);
        }

        /// <summary>
        /// Runs the loudspeaker for a number of samples and gives them for both sides, with the volume, pan and mute of
        /// <see cref="SoundState"/>.
        /// </summary>
        /// <param name="buffer">
        /// Takes the samples: left, right, left, right.
        /// </param>
        /// <param name="offset">
        /// Where the first one goes.
        /// </param>
        /// <param name="length">
        /// The number of pairs.
        /// </param>
        /// <returns>
        /// The number of pairs made.
        /// </returns>
        public int Render(float[] buffer, int offset, int length)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            CatchUp();
            float volume = SoundState.Enabled && !SoundState.Muted ? SoundState.Volume : 0f;
            float pan = SoundState.Pan;

            // The same rule as the mixer: panning to one side turns the other side down.
            float left = pan > 0f ? volume * (1f - pan) : volume;
            float right = pan < 0f ? volume * (1f + pan) : volume;

            for (int i = 0; i < length; i++)
            {
                while (!PlayClocks(long.MaxValue, out _))
                {
                }

                buffer[offset + (2 * i)] = CurrentSample * left;
                buffer[offset + (2 * i) + 1] = CurrentSample * right;
            }

            _clocksToSample = 1;
            return length;
        }

        /// <summary>
        /// Turns both bits off and empties the capacitor.
        /// </summary>
        public override void Reset()
        {
            CatchUp();
            _bits = 0;
            _steady.Reset();
            CurrentSample = 0f;
            DropSample();
        }

        /// <summary>
        /// Lets one clock of the processor go by.
        /// </summary>
        public override void Tick()
        {
            if (IsEnabled && ++_clocksOwed >= _clocksToSample) Play(0);
        }

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick)
        {
            if (IsEnabled) Play(tick.Clocks);
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <inheritdoc/>
        public long ClocksUntilWork()
        {
            if (!IsEnabled) return 0;    // it can be enabled again without a wake

            long clocks = ClocksToSample() - _clocksOwed - 1;
            return clocks > 0 ? clocks : 0;
        }

        private void DropSample()
        {
            _clocksToSample = 1;
            _unitsDone = 0;
            _sum = 0;
        }

        private void MakeLevels()
        {
            // Manual 48, page 1.10: saving to tape is barely heard from the loudspeaker, and the loudspeaker bit "boosts"
            // the pin. With these voltages the cassette bit alone stays below the two junctions and is silent; together
            // with the loudspeaker bit it is a step of 6 %. In the Spectrum 128 nothing is in the way, and the cassette
            // bit alone is 10 % of the loudspeaker bit: "barely sufficient to modulate the sound carrier" (Manual 128,
            // page 1.17).
            double lost = _circuit == BeeperCircuit.Loudspeaker ? TwoJunctionsVolts : 0.0;
            double silence = Math.Max(PinVolts[0] - lost, 0.0);
            double ear = Math.Max(PinVolts[Ear] - lost, 0.0) - silence;
            for (int bits = 0; bits < _levels.Length; bits++)
            {
                double volts = Math.Max(PinVolts[bits] - lost, 0.0) - silence;
                _levels[bits] = (int)Math.Round(volts / ear * LevelOne);
            }
        }

        // Plays all clocks up to now with the pin as it is. Whatever changes the sound calls this first, and the scheduler
        // then hands over the clocks the loudspeaker slept through.
        private void CatchUp()
        {
            _wake?.Invoke();
            if (_clocksOwed != 0) Play(0);
        }

        private void Play(long clocks)
        {
            clocks += _clocksOwed;
            _clocksOwed = 0;

            // The mixer puts in the volume, pan and mute of SoundState.
            while (PlayClocks(clocks, out clocks)) SoundState.Mixer?.PushSample(this, CurrentSample);

            _clocksToSample = ClocksToSample();
        }

        private long ClocksToSample() => (_clockHz - _unitsDone + _sampleRate - 1) / _sampleRate;

        /// <summary>
        /// Runs until a sample is full or the clocks are used up, whichever comes first.
        /// </summary>
        /// <remarks>
        /// A sample is the mean of the voltage over the time the sample lasts. Programs that make several tones, or levels
        /// in between, switch the bit many times within a sample.
        /// </remarks>
        /// <param name="clocks">
        /// The clocks to run.
        /// </param>
        /// <param name="clocksLeft">
        /// The clocks not run.
        /// </param>
        /// <returns>
        /// True when <see cref="CurrentSample"/> is a new sample.
        /// </returns>
        private bool PlayClocks(long clocks, out long clocksLeft)
        {
            // At a sample rate above the clock one clock can fill more than one sample, and nothing is to run then.
            long part = 0;
            if (_unitsDone < _clockHz)
            {
                part = Math.Min(clocks, ClocksToSample());
                _sum += _levels[_bits] * (part * _sampleRate);
                _unitsDone += part * _sampleRate;
            }

            clocksLeft = clocks - part;
            if (_unitsDone < _clockHz) return false;

            // What the last clock has too much belongs to the next sample.
            _unitsDone -= _clockHz;
            long rest = _levels[_bits] * _unitsDone;
            double mean = (double)(_sum - rest) / _clockHz;
            _sum = rest;
            CurrentSample = (float)_steady.Next(mean * _magnitude / LevelOne);
            return true;
        }
    }
}
