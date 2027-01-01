//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The filter is ported, and changed since, from the SID of Old School Engine 2, Assets/Scripts/SID.cs:
//   https://github.com/cadaver/oldschoolengine2
//   Copyright (c) 2018-2024 Lasse Oorni, MIT licence
// which has it from jsSID by Hermit (Mihaly Horvath), http://hermit.sidrip.com
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.MOS.Sound.SID
{
    /// <summary>
    /// The SID sample-generation core: the 32-byte register file, the three
    /// voices, the multimode (LP/BP/HP) filter, and the clock-to-sample converter. The voices run
    /// on every clock. The mean of a few clocks at a time goes through a <see cref="BandLimitedConverter"/>,
    /// which makes the samples: the voices have overtones far above half the sample rate, and those would
    /// come back as tones the chip never played.
    /// </summary>
    internal sealed class SidEngine
    {
        private readonly byte[] _registers = new byte[0x20];
        private readonly SidVoice[] _voices = new SidVoice[3];

        private BandLimitedConverter _converter;
        private int _clocksPerInput;
        private float _previousBandPass;
        private float _previousLowPass;

        // Sums over the clocks of the input being made: voices sent past and into the filter.
        private float _directSum;
        private float _filterSum;
        private int _clocksInInput;

        // Worked out from registers $15-$18 when they are written.
        private float _masterVolume;
        private float _cutoff;
        private float _resonance;

        private float _volumeSum;
        private float _couplingStep;
        private double _coupled;     // a float would stop short of the level and leave a remainder

        // The last byte on the data bus, and the clocks it still stays there (s_busHoldClocks at first).
        private byte _busValue;
        private int _busClocks;

        private int _sampleRate = 44100;
        private float _cpuClockSpeed = 985248.0f; // PAL C64 φ2

        /// <summary>
        /// The value register $19 (POTX) reads; set by the machine from what is on the POTX pin.
        /// </summary>
        public byte PotX = PotNotConnected;

        /// <summary>
        /// The value register $1A (POTY) reads; set by the machine from what is on the POTY pin.
        /// </summary>
        public byte PotY = PotNotConnected;

        /// <summary>
        /// True when <see cref="Clock"/> produced a finished sample in <see cref="LastSample"/>.
        /// </summary>
        public bool SampleReady;

        /// <summary>
        /// The most recently produced mono sample.
        /// </summary>
        public float LastSample;

        // The converter gets at least this many inputs for each sample. The mean over the clocks of one
        // input takes out what lies far above that rate.
        private const int InputsPerSample = 5;

        // The lanes of the converter: the voices past the filter with the volume in them, the voices into
        // the filter, and the volume by itself for what comes out of the filter.
        private const int DirectLane = 0;
        private const int FilterLane = 1;
        private const int VolumeLane = 2;
        private const int Lanes = 3;

        // The amplifier of the 6581 sits at a constant level, and the volume register scales that level
        // with the voices, so a quick change of the volume is heard: programs play samples that way.
        // Here it is as high as one voice at full level is from end to end. That is a choice, not a
        // measurement: the published voltages (about 1.5 V for one voice, 5 to 6 V at the pin; the 6581 data
        // sheet has 6 V at full volume) do not say how far the pin moves when only the volume changes.
        private const float OutputLevel = 1f;

        // At full volume a sample of 1 is three voices at full level (half their swing each) on top of a
        // step of the constant level. Less room than that cuts off the peaks of loud music. A step rings when
        // everything above the audible range is taken out of it, up to 9 % past its height; that needs room
        // as well.
        private const float RingingRoom = 1.1f;
        private const float VolumeScale = 1f / (15f * RingingRoom * (3f * 0.5f + OutputLevel));

        // The board passes the output on through 10 uF into 1 kOhm, which takes a constant level away
        // in about 10 ms.
        private const float CouplingSeconds = 0.01f;

        // How long the last byte stays on the chip's data bus. For a 6581 it is about $1D00 clocks, measured
        // on a real chip by the programs bitfade and delayfrq0 of the C64 test collection. The bits of a real
        // chip go one by one, but no times are published for them: here they all go together.
        private static readonly int s_busHoldClocks = SidChipTimes.InUse.BusHold;

        /// <summary>
        /// What registers $19 (POTX) and $1A (POTY) read when nothing is connected to the two
        /// POT pins: $FF.
        /// </summary>
        /// <remarks>
        /// The 6581 specification (Commodore 64 Programmer's Reference Guide, Appendix O, p.469)
        /// gives the range: "values ranging from 0 at minimum resistance, to 255 ($FF) at maximum
        /// resistance". An open pin is a resistance above any paddle's, so $FF follows from that
        /// sentence; the specification has no line for the open pin itself. The Individual
        /// Computers hardware wiki (DB9-Joystick page) says the same for a floating POT line:
        /// "will read as $FF". Not measured on a chip here.
        /// </remarks>
        public const byte PotNotConnected = 0xFF;

        /// <summary>
        /// Construct the engine, wiring the three voices for sync/ring modulation.
        /// </summary>
        public SidEngine()
        {
            for (int i = 0; i < 3; i++)
            {
                _voices[i] = new SidVoice();
            }
            WireVoices();
            _converter = NewConverter();
            UpdateSampleRate();
            Reset();
        }

        /// <summary>
        /// Target output sample rate in Hz.
        /// </summary>
        public int SampleRate
        {
            get => _sampleRate;
            set
            {
                _sampleRate = value;
                UpdateSampleRate();
            }
        }

        /// <summary>
        /// CPU clock the SID is driven by — PAL 985248 Hz, NTSC 1022727 Hz. Sets
        /// the ratio of clocks to samples.
        /// </summary>
        public float CpuClockSpeed
        {
            get => _cpuClockSpeed;
            set
            {
                _cpuClockSpeed = value;
                UpdateSampleRate();
            }
        }

        /// <summary>
        /// How many clocks to go until <see cref="SampleReady"/> comes on; at least 1.
        /// </summary>
        public int ClocksUntilSample => (_converter.InputsUntilOutput * _clocksPerInput) - _clocksInInput;

        /// <summary>
        /// Makes the converter for the two rates.
        /// </summary>
        public void UpdateSampleRate()
        {
            _converter = NewConverter();
            _couplingStep = 1f / (1f + CouplingSeconds * _sampleRate);
        }

        /// <summary>
        /// Reset the register file, voices, and filter state.
        /// </summary>
        public void Reset()
        {
            for (int i = 0; i < _registers.Length; i++)
            {
                _registers[i] = 0;
            }
            for (int i = 0; i < 3; i++)
            {
                _voices[i].Reset();
            }
            UpdateFilter();
            _directSum = 0f;
            _filterSum = 0f;
            _volumeSum = 0f;
            _coupled = 0.0;
            _busValue = 0;
            _busClocks = 0;
            _clocksInInput = 0;
            _converter.Reset();
            _previousBandPass = 0f;
            _previousLowPass = 0f;
            SampleReady = false;
            LastSample = 0f;
        }

        /// <summary>
        /// Read a register (offset 0-31 within the SID block).
        /// </summary>
        /// <remarks>
        /// The data sheet has four registers that can be read: the two paddle converters, which
        /// show what is on the POT pins (<see cref="PotX"/>, <see cref="PotY"/>; $FF with nothing
        /// connected), never a value written to them, and the waveform and envelope of voice 3.
        /// The others are write only: a read gives the last byte that went to or came from the
        /// chip, until it fades.
        /// </remarks>
        /// <param name="address">
        /// Register offset.
        /// </param>
        /// <returns>
        /// What the CPU gets.
        /// </returns>
        public byte ReadByte(int address)
        {
            int register = address & 0x1F;
            if (register >= (int)SidRegister.POTX && register <= (int)SidRegister.ENV3)
            {
                HoldOnBus(PeekByte(register));
            }
            return _busValue;
        }

        /// <summary>
        /// Look at a register without a trace. A write-only one shows the value stored in it, which the
        /// CPU cannot see.
        /// </summary>
        /// <param name="address">
        /// Register offset.
        /// </param>
        /// <returns>
        /// The register value.
        /// </returns>
        public byte PeekByte(int address)
        {
            int register = address & 0x1F;
            switch ((SidRegister)register)
            {
                case SidRegister.POTX:
                    return PotX;
                case SidRegister.POTY:
                    return PotY;
                case SidRegister.OSC3:
                    return _voices[2].Shown;
                case SidRegister.ENV3:
                    return _voices[2].Envelope.Shown;
                default:
                    return _registers[register];
            }
        }

        /// <summary>
        /// Write a register (offset 0-31 within the SID block).
        /// </summary>
        /// <param name="address">
        /// Register offset.
        /// </param>
        /// <param name="data">
        /// Value to store.
        /// </param>
        public void WriteByte(int address, byte data)
        {
            int register = address & 0x1F;
            _registers[register] = data;
            HoldOnBus(data);
            if (register < (int)SidRegister.FCLO)
            {
                _voices[register / 7].Write(register % 7, data);
            }
            else if (register <= (int)SidRegister.SIGVOL)
            {
                UpdateFilter();
            }
        }

        /// <summary>
        /// Advance the SID by <paramref name="cpuCycles"/> SID clocks, emitting
        /// at most one finished sample (signalled via <see cref="SampleReady"/> /
        /// <see cref="LastSample"/>) per call when a sample is complete.
        /// </summary>
        /// <param name="cpuCycles">
        /// Number of SID clocks to run (typically 1).
        /// </param>
        public void Clock(int cpuCycles = 1)
        {
            for (int i = 0; i < cpuCycles; i++)
            {
                ClockOnce();
            }
        }

        /// <summary>
        /// Run the engine until one sample is ready and return it (pull-style,
        /// used by <c>Render</c>).
        /// </summary>
        /// <returns>
        /// The next mono sample.
        /// </returns>
        public float GenerateSample()
        {
            SampleReady = false;
            int guard = 0;
            while (!SampleReady && guard++ < 100000)
            {
                Clock(1);
            }
            SampleReady = false;
            return LastSample;
        }

        private void HoldOnBus(byte value)
        {
            _busValue = value;
            _busClocks = s_busHoldClocks;
        }

        private void ClockOnce()
        {
            SidVoice first = _voices[0];
            SidVoice second = _voices[1];
            SidVoice third = _voices[2];

            first.Clock();
            second.Clock();
            third.Clock();
            first.Synchronize();
            second.Synchronize();
            third.Synchronize();
            first.MakeOutput();
            second.MakeOutput();
            third.MakeOutput();

            byte filtered = _registers[(int)SidRegister.RESFILT];
            AddVoice(first, (filtered & (byte)SidResonanceFilterBits.FILT1) != 0);
            AddVoice(second, (filtered & (byte)SidResonanceFilterBits.FILT2) != 0);
            // Bit 7 of the volume register silences voice 3, unless it goes through the filter.
            bool thirdFiltered = (filtered & (byte)SidResonanceFilterBits.FILT3) != 0;
            if (thirdFiltered || (_registers[(int)SidRegister.SIGVOL] & (byte)SidModeVolumeBits.VOICE3OFF) == 0)
            {
                AddVoice(third, thirdFiltered);
            }

            if (_busClocks != 0 && --_busClocks == 0)
            {
                _busValue = 0;
            }

            _volumeSum += _masterVolume;
            _clocksInInput++;
            if (_clocksInInput == _clocksPerInput)
            {
                FinishInput();
            }
        }

        private void AddVoice(SidVoice voice, bool filtered)
        {
            if (voice.Envelope.Level == 0)
            {
                return;
            }
            if (filtered)
            {
                _filterSum += voice.Amplitude;
            }
            else
            {
                _directSum += voice.Amplitude;
            }
        }

        // Works out the volume and the filter settings (tuned slightly darker than jsSID).
        private void UpdateFilter()
        {
            _masterVolume = (_registers[0x18] & 0xf) * VolumeScale;
            float cutoff = 0.05f + 0.85f * (MathF.Sin((_registers[0x16] / 255.0f - 0.5f) * MathF.PI) * 0.5f + 0.5f);
            _cutoff = MathF.Pow(cutoff, 1.3f);
            _resonance = _registers[0x17] > 0x3f ? 7.0f / (_registers[0x17] >> 4) : 1.75f;
        }

        private BandLimitedConverter NewConverter()
        {
            _clocksPerInput = Math.Max(1, (int)(_cpuClockSpeed / _sampleRate / InputsPerSample));
            _clocksInInput = 0;
            _directSum = 0f;
            _filterSum = 0f;
            _volumeSum = 0f;
            return new BandLimitedConverter((double)_cpuClockSpeed / _clocksPerInput, _sampleRate, Lanes);
        }

        // The volume and the constant level are taken in before the converter, because a program that plays
        // samples changes them thousands of times a second.
        private void FinishInput()
        {
            float volume = _volumeSum / _clocksInInput;
            _converter.Put(DirectLane, ((_directSum / _clocksInInput) + OutputLevel) * volume);
            _converter.Put(FilterLane, _filterSum / _clocksInInput);
            _converter.Put(VolumeLane, volume);
            _volumeSum = 0f;
            _directSum = 0f;
            _filterSum = 0f;
            _clocksInInput = 0;
            if (_converter.Advance())
            {
                FinishSample();
            }
        }

        // Runs the filter for one sample and hands the sample over.
        private void FinishSample()
        {
            float output = 0f;
            float filterInput = _converter.Output(FilterLane);
            byte filterSelect = _registers[0x18];

            // High-pass
            float stage = filterInput + _previousBandPass * _resonance + _previousLowPass;
            if ((filterSelect & 0x40) != 0)
            {
                output -= stage;
            }
            // Band-pass
            stage = _previousBandPass - stage * _cutoff;
            _previousBandPass = stage;
            if ((filterSelect & 0x20) != 0)
            {
                output -= stage;
            }
            // Low-pass
            stage = _previousLowPass + stage * _cutoff;
            _previousLowPass = stage;
            if ((filterSelect & 0x10) != 0)
            {
                output += stage;
            }

            float amplified = _converter.Output(DirectLane) + (output * _converter.Output(VolumeLane));
            _coupled += (amplified - _coupled) * _couplingStep;
            LastSample = (float)(amplified - _coupled);
            SampleReady = true;
        }

        private void WireVoices()
        {
            _voices[0].SetSource(_voices[2]);
            _voices[1].SetSource(_voices[0]);
            _voices[2].SetSource(_voices[1]);
        }
    }
}
