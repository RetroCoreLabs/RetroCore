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
    /// voices, the multimode (LP/BP/HP) filter, and the cycle-to-sample
    /// resampler. Drives one mono output sample every <c>cpuClock / sampleRate</c>
    /// SID clocks.
    /// </summary>
    internal sealed class SidEngine
    {
        private readonly byte[] _regs = new byte[0x20];
        private readonly SidChannel[] _channels = new SidChannel[3];

        private float _cutoffRatio;
        private float _cyclesPerSample;
        private float _cycleAccumulator;
        private float _prevBandPass;
        private float _prevLowPass;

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

        /// <summary>Recompute the resampler ratio and filter cutoff scaling.</summary>
        public void UpdateSampleRate()
        {
            _cyclesPerSample = _cpuClockSpeed / _sampleRate;
            _cutoffRatio = -2f * MathF.PI * (18000f / 256f) / _sampleRate; // 6581 filter scaling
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
            WireVoices();
            _cycleAccumulator = 0f;
            _prevBandPass = 0f;
            _prevLowPass = 0f;
            SampleReady = false;
            LastSample = 0f;
        }

        /// <summary>Read a register (offset 0-31 within the SID block).</summary>
        /// <param name="address">Register offset.</param>
        /// <returns>The stored register value.</returns>
        public byte ReadByte(int address)
        {
            return _regs[address & 0x1F];
        }

        /// <summary>Write a register (offset 0-31 within the SID block).</summary>
        /// <param name="address">Register offset.</param>
        /// <param name="data">Value to store.</param>
        public void WriteByte(int address, byte data)
        {
            _regs[address & 0x1F] = data;
        }

        /// <summary>
        /// Advance the SID by <paramref name="cpuCycles"/> SID clocks, emitting
        /// at most one finished sample (signalled via <see cref="SampleReady"/> /
        /// <see cref="LastSample"/>) per call when the resampler crosses a sample
        /// boundary.
        /// </summary>
        /// <param name="cpuCycles">Number of SID clocks to run (typically 1).</param>
        public void Clock(int cpuCycles = 1)
        {
            if (cpuCycles == 0)
            {
                return;
            }

            // Latch the per-voice control parameters from the register file.
            for (int i = 0; i < 3; i++)
            {
                int ioBase = i * 7;
                _channels[i].frequency = (ushort)(_regs[ioBase] | (_regs[ioBase + 1] << 8));
                _channels[i].pulse = (ushort)(_regs[ioBase + 2] | (_regs[ioBase + 3] << 8));
                _channels[i].waveform = _regs[ioBase + 4];
                _channels[i].ad = _regs[ioBase + 5];
                _channels[i].sr = _regs[ioBase + 6];
            }

            float masterVol = (_regs[0x18] & 0xf) / 22.5f;
            byte filterSelect = (byte)(_regs[0x18] & 0x70);
            byte filterCtrl = _regs[0x17];

            // Filter cutoff & resonance (tuned slightly darker than jsSID).
            float cutoff = 0.05f + 0.85f * (MathF.Sin((_regs[0x16] / 255.0f - 0.5f) * MathF.PI) * 0.5f + 0.5f);
            cutoff = MathF.Pow(cutoff, 1.3f);
            float resonance = _regs[0x17] > 0x3f ? 7.0f / (_regs[0x17] >> 4) : 1.75f;

            while (cpuCycles > 0)
            {
                int cyclesToRun = Math.Min(cpuCycles, (int)MathF.Ceiling(_cyclesPerSample - _cycleAccumulator));

                for (int j = 0; j < 3; j++)
                {
                    _channels[j].Clock(cyclesToRun);
                }
                for (int j = 0; j < 3; j++)
                {
                    if (_channels[j].doSync && (_channels[j].syncTarget.waveform & 0x2) != 0)
                    {
                        _channels[j].syncTarget.ResetAccumulator();
                    }
                }

                _cycleAccumulator += cyclesToRun;

                if (_cycleAccumulator >= _cyclesPerSample)
                {
                    _cycleAccumulator -= _cyclesPerSample;

                    float output = 0f;
                    float filterInput = 0f;

                    if ((filterCtrl & 1) == 0)
                    {
                        output += _channels[0].GetOutput();
                    }
                    else
                    {
                        filterInput += _channels[0].GetOutput();
                    }

                    if ((filterCtrl & 2) == 0)
                    {
                        output += _channels[1].GetOutput();
                    }
                    else
                    {
                        filterInput += _channels[1].GetOutput();
                    }

                    if ((filterCtrl & 4) == 0)
                    {
                        output += _channels[2].GetOutput();
                    }
                    else
                    {
                        filterInput += _channels[2].GetOutput();
                    }

                    // High-pass
                    float temp = filterInput + _prevBandPass * resonance + _prevLowPass;
                    if ((filterSelect & 0x40) != 0)
                    {
                        output -= temp;
                    }
                    // Band-pass
                    temp = _prevBandPass - temp * cutoff;
                    _prevBandPass = temp;
                    if ((filterSelect & 0x20) != 0)
                    {
                        output -= temp;
                    }
                    // Low-pass
                    temp = _prevLowPass + temp * cutoff;
                    _prevLowPass = temp;
                    if ((filterSelect & 0x10) != 0)
                    {
                        output += temp;
                    }

                    output *= masterVol;

                    SampleReady = true;
                    LastSample = output;
                }

                cpuCycles -= cyclesToRun;
            }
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
            _channels[0].syncTarget = _channels[1];
            _channels[1].syncTarget = _channels[2];
            _channels[2].syncTarget = _channels[0];
            _channels[0].syncSource = _channels[2];
            _channels[1].syncSource = _channels[0];
            _channels[2].syncSource = _channels[1];
        }
    }
}
