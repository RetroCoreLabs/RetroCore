//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICI
{
    /// <summary>
    /// The VIC-I sound section: three square-wave tone voices (bass / alto /
    /// soprano, an octave apart) plus a noise voice, summed and scaled by the
    /// 4-bit master volume.
    /// </summary>
    /// <remarks>
    /// Each voice is enabled by bit 7 of its register and pitched by bits 0-6,
    /// with higher values giving a higher pitch (as on hardware). The exact divisor
    /// constants are a functional model, not a cycle-exact reproduction — the
    /// register direction, enable gating and volume scaling match hardware, which
    /// is what the tests pin. The resampler mirrors the SID engine: one mono sample
    /// every <c>chipClock / sampleRate</c> chip cycles.
    /// </remarks>
    internal sealed class Vic1Sound
    {
        // Octave shifts: bass is the lowest voice, soprano the highest.
        private static readonly int[] OctaveShift = { 3, 2, 1, 0 }; // bass, alto, soprano, noise

        private readonly int[] _counter = new int[4];
        private readonly bool[] _toggle = new bool[4];
        private uint _noiseLfsr = 0x7FFFF;

        private float _cyclesPerSample = 1108405f / 44100f;
        private float _cycleAccumulator;
        private int _sampleRate = 44100;
        private float _clock = 1108405f;

        /// <summary>True when <see cref="Clock"/> produced a finished sample.</summary>
        public bool SampleReady;

        /// <summary>The most recently produced mono sample.</summary>
        public float LastSample;

        // Per-voice register snapshot (enable + 7-bit frequency) and the volume.
        private readonly byte[] _voiceReg = new byte[4];
        private int _volume;

        /// <summary>Target output sample rate in Hz.</summary>
        public int SampleRate
        {
            get => _sampleRate;
            set
            {
                _sampleRate = value;
                _cyclesPerSample = _clock / _sampleRate;
            }
        }

        /// <summary>The chip clock the sound section runs at, in Hz (PAL/NTSC differ).</summary>
        public float ClockHz
        {
            get => _clock;
            set
            {
                _clock = value;
                _cyclesPerSample = _clock / _sampleRate;
            }
        }

        /// <summary>Update the latched register state the sound section reads each tick.</summary>
        /// <param name="bass">$900A.</param>
        /// <param name="alto">$900B.</param>
        /// <param name="soprano">$900C.</param>
        /// <param name="noise">$900D.</param>
        /// <param name="volume">Master volume 0-15.</param>
        public void SetRegisters(byte bass, byte alto, byte soprano, byte noise, int volume)
        {
            _voiceReg[0] = bass;
            _voiceReg[1] = alto;
            _voiceReg[2] = soprano;
            _voiceReg[3] = noise;
            _volume = volume;
        }

        /// <summary>Reset every voice and the resampler.</summary>
        public void Reset()
        {
            for (int i = 0; i < 4; i++)
            {
                _counter[i] = 0;
                _toggle[i] = false;
                _voiceReg[i] = 0;
            }
            _noiseLfsr = 0x7FFFF;
            _cycleAccumulator = 0f;
            _volume = 0;
            SampleReady = false;
            LastSample = 0f;
        }

        /// <summary>
        /// Advance the sound section by <paramref name="cycles"/> chip cycles,
        /// emitting at most one finished sample per call.
        /// </summary>
        /// <param name="cycles">Chip cycles to run (typically 1).</param>
        public void Clock(int cycles = 1)
        {
            for (int c = 0; c < cycles; c++)
            {
                // Advance the three tone voices + noise toggle dividers.
                for (int v = 0; v < 4; v++)
                {
                    byte reg = _voiceReg[v];
                    if ((reg & 0x80) == 0)
                    {
                        continue; // voice disabled
                    }
                    // Higher register value → shorter period → higher pitch.
                    int period = (128 - (reg & 0x7F)) << OctaveShift[v];
                    if (period < 1)
                    {
                        period = 1;
                    }
                    if (--_counter[v] <= 0)
                    {
                        _counter[v] = period;
                        _toggle[v] = !_toggle[v];
                        if (v == 3 && _toggle[v])
                        {
                            ClockNoise();
                        }
                    }
                }

                _cycleAccumulator += 1f;
                if (_cycleAccumulator >= _cyclesPerSample)
                {
                    _cycleAccumulator -= _cyclesPerSample;
                    LastSample = MixSample();
                    SampleReady = true;
                }
            }
        }

        /// <summary>Run the engine until one sample is ready and return it (pull-style).</summary>
        /// <returns>The next mono sample.</returns>
        public float GenerateSample()
        {
            SampleReady = false;
            int guard = 0;
            while (!SampleReady && guard++ < 1000000)
            {
                Clock(1);
            }
            SampleReady = false;
            return LastSample;
        }

        private void ClockNoise()
        {
            // 19-bit Fibonacci LFSR.
            uint bit = ((_noiseLfsr >> 0) ^ (_noiseLfsr >> 1)) & 1;
            _noiseLfsr = (_noiseLfsr >> 1) | (bit << 18);
        }

        private float MixSample()
        {
            if (_volume == 0)
            {
                return 0f;
            }

            float sum = 0f;
            // Three tone voices: square ±1 when enabled.
            for (int v = 0; v < 3; v++)
            {
                if ((_voiceReg[v] & 0x80) != 0)
                {
                    sum += _toggle[v] ? 0.25f : -0.25f;
                }
            }
            // Noise voice: current LFSR low bit when enabled.
            if ((_voiceReg[3] & 0x80) != 0)
            {
                sum += ((_noiseLfsr & 1) != 0 ? 0.25f : -0.25f);
            }

            return sum * (_volume / 15f);
        }
    }
}
