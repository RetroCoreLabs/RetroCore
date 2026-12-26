//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.MOS.Sound.SID
{
    /// <summary>
    /// The SID sample-generation core: the 32-byte register file, the three
    /// voices, the multimode (LP/BP/HP) filter, and the clock-to-sample converter. The voices run
    /// on every clock. A sample is the mean of the voices over its <c>cpuClock / sampleRate</c>
    /// clocks: taking their value at one moment only would fold tones above half the sample rate
    /// back into the audible range.
    /// </summary>
    internal sealed class SidEngine
    {
        private readonly byte[] _regs = new byte[0x20];
        private readonly SidChannel[] _channels = new SidChannel[3];

        private float _cyclesPerSample;
        private float _cycleAccumulator;
        private float _prevBandPass;
        private float _prevLowPass;

        // Sums over the clocks of the sample being made: voices sent past and into the filter.
        private float _directSum;
        private float _filterSum;
        private int _clocksInSample;

        // Worked out from registers $15-$18 when they are written.
        private float _masterVolume;
        private float _cutoff;
        private float _resonance;

        // The amplifier of the 6581 sits at a constant level, and the volume register scales that level
        // with the voices, so a quick change of the volume is heard: programs play samples that way.
        // Size against a voice at full level: a reference model of the chip gives 0.89 of its swing;
        // not measured on a real chip.
        private const float OutputLevel = 0.89f;

        // At full volume a sample of 1 is three voices at full level (half their swing each) on top of a
        // step of the constant level. Less room than that cuts off the peaks of loud music.
        private const float VolumeScale = 1f / (15f * (3f * 0.5f + OutputLevel));

        // The board passes the output on through 10 uF into 1 kOhm, which takes a constant level away
        // in about 10 ms.
        private const float CouplingSeconds = 0.01f;

        private float _volumeSum;
        private float _couplingStep;
        private double _coupled;     // a float would stop short of the level and leave a remainder

        // The chip keeps the last byte of a transfer on its data lines, and that is what a read of a
        // write-only register gives until it fades. Other implementations use this many clocks for the
        // 6581; not measured here.
        private const int BusHoldClocks = 0x1D00;
        private byte _busValue;
        private int _busClocks;

        private int _sampleRate = 44100;
        private float _cpuClockSpeed = 985248.0f; // PAL C64 φ2

        /// <summary>True when <see cref="Clock"/> produced a finished sample in <see cref="LastSample"/>.</summary>
        public bool SampleReady;

        /// <summary>The most recently produced mono sample.</summary>
        public float LastSample;

        /// <summary>Construct the engine, wiring the three voices for sync/ring modulation.</summary>
        public SidEngine()
        {
            for (int i = 0; i < 3; i++)
            {
                _channels[i] = new SidChannel();
            }
            WireVoices();
            UpdateSampleRate();
            Reset();
        }

        /// <summary>Target output sample rate in Hz.</summary>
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
        /// the cycles-per-sample ratio.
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

        /// <summary>Recompute the number of clocks in one sample.</summary>
        public void UpdateSampleRate()
        {
            _cyclesPerSample = _cpuClockSpeed / _sampleRate;
            _couplingStep = 1f / (1f + CouplingSeconds * _sampleRate);
        }

        /// <summary>Reset the register file, voices, and filter state.</summary>
        public void Reset()
        {
            for (int i = 0; i < _regs.Length; i++)
            {
                _regs[i] = 0;
            }
            for (int i = 0; i < 3; i++)
            {
                _channels[i].Reset();
            }
            UpdateFilter();
            _directSum = 0f;
            _filterSum = 0f;
            _volumeSum = 0f;
            _coupled = 0.0;
            _busValue = 0;
            _busClocks = 0;
            _clocksInSample = 0;
            _cycleAccumulator = 0f;
            _prevBandPass = 0f;
            _prevLowPass = 0f;
            SampleReady = false;
            LastSample = 0f;
        }

        /// <summary>Read a register (offset 0-31 within the SID block).</summary>
        /// <remarks>
        /// The data sheet has four registers that can be read: the two paddle inputs, which show
        /// $FF with nothing connected, and the waveform and envelope of voice 3. The others are
        /// write only: a read gives the last byte that went to or came from the chip, until it fades.
        /// </remarks>
        /// <param name="address">Register offset.</param>
        /// <returns>What the CPU gets.</returns>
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
        /// <param name="address">Register offset.</param>
        /// <returns>The register value.</returns>
        public byte PeekByte(int address)
        {
            int register = address & 0x1F;
            switch ((SidRegister)register)
            {
                case SidRegister.POTX:
                case SidRegister.POTY:
                    return 0xFF;
                case SidRegister.OSC3:
                    return _channels[2].Shown;
                case SidRegister.ENV3:
                    return _channels[2].Envelope.Shown;
                default:
                    return _regs[register];
            }
        }

        /// <summary>Write a register (offset 0-31 within the SID block).</summary>
        /// <param name="address">Register offset.</param>
        /// <param name="data">Value to store.</param>
        public void WriteByte(int address, byte data)
        {
            int register = address & 0x1F;
            _regs[register] = data;
            HoldOnBus(data);
            if (register < (int)SidRegister.FCLO)
            {
                _channels[register / 7].Write(register % 7, data);
            }
            else if (register <= (int)SidRegister.SIGVOL)
            {
                UpdateFilter();
            }
        }

        private void HoldOnBus(byte value)
        {
            _busValue = value;
            _busClocks = BusHoldClocks;
        }

        /// <summary>
        /// Advance the SID by <paramref name="cpuCycles"/> SID clocks, emitting
        /// at most one finished sample (signalled via <see cref="SampleReady"/> /
        /// <see cref="LastSample"/>) per call when a sample is complete.
        /// </summary>
        /// <param name="cpuCycles">Number of SID clocks to run (typically 1).</param>
        public void Clock(int cpuCycles = 1)
        {
            for (int i = 0; i < cpuCycles; i++)
            {
                ClockOnce();
            }
        }

        private void ClockOnce()
        {
            SidChannel first = _channels[0];
            SidChannel second = _channels[1];
            SidChannel third = _channels[2];

            first.Clock();
            second.Clock();
            third.Clock();
            first.Synchronize();
            second.Synchronize();
            third.Synchronize();
            first.MakeOutput();
            second.MakeOutput();
            third.MakeOutput();

            byte filtered = _regs[(int)SidRegister.RESFILT];
            AddVoice(first, (filtered & (byte)ResonanceFilterBits.FILT1) != 0);
            AddVoice(second, (filtered & (byte)ResonanceFilterBits.FILT2) != 0);
            // Bit 7 of the volume register silences voice 3, unless it goes through the filter.
            bool thirdFiltered = (filtered & (byte)ResonanceFilterBits.FILT3) != 0;
            if (thirdFiltered || (_regs[(int)SidRegister.SIGVOL] & (byte)ModeVolumeBits.VOICE3OFF) == 0)
            {
                AddVoice(third, thirdFiltered);
            }

            if (_busClocks != 0 && --_busClocks == 0)
            {
                _busValue = 0;
            }

            _volumeSum += _masterVolume;
            _clocksInSample++;
            _cycleAccumulator += 1f;
            if (_cycleAccumulator >= _cyclesPerSample)
            {
                _cycleAccumulator -= _cyclesPerSample;
                FinishSample();
            }
        }

        private void AddVoice(SidChannel voice, bool filtered)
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
            _masterVolume = (_regs[0x18] & 0xf) * VolumeScale;
            float cutoff = 0.05f + 0.85f * (MathF.Sin((_regs[0x16] / 255.0f - 0.5f) * MathF.PI) * 0.5f + 0.5f);
            _cutoff = MathF.Pow(cutoff, 1.3f);
            _resonance = _regs[0x17] > 0x3f ? 7.0f / (_regs[0x17] >> 4) : 1.75f;
        }

        // Filters the mean of the voices and hands over the sample.
        private void FinishSample()
        {
            float output = _directSum / _clocksInSample;
            float filterInput = _filterSum / _clocksInSample;
            float volume = _volumeSum / _clocksInSample;
            _volumeSum = 0f;
            _directSum = 0f;
            _filterSum = 0f;
            _clocksInSample = 0;
            byte filterSelect = _regs[0x18];

            // High-pass
            float temp = filterInput + _prevBandPass * _resonance + _prevLowPass;
            if ((filterSelect & 0x40) != 0)
            {
                output -= temp;
            }
            // Band-pass
            temp = _prevBandPass - temp * _cutoff;
            _prevBandPass = temp;
            if ((filterSelect & 0x20) != 0)
            {
                output -= temp;
            }
            // Low-pass
            temp = _prevLowPass + temp * _cutoff;
            _prevLowPass = temp;
            if ((filterSelect & 0x10) != 0)
            {
                output += temp;
            }

            float amplified = (output + OutputLevel) * volume;
            _coupled += (amplified - _coupled) * _couplingStep;
            LastSample = (float)(amplified - _coupled);
            SampleReady = true;
        }

        /// <summary>
        /// Run the engine until one sample is ready and return it (pull-style,
        /// used by <c>Render</c>).
        /// </summary>
        /// <returns>The next mono sample.</returns>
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

        private void WireVoices()
        {
            _channels[0].SetSource(_channels[2]);
            _channels[1].SetSource(_channels[0]);
            _channels[2].SetSource(_channels[1]);
        }
    }
}
