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
        private readonly int[] _counters = new int[4];
        private readonly bool[] _toggles = new bool[4];

        // Per-voice register snapshot (enable + 7-bit frequency).
        private readonly byte[] _voiceRegisters = new byte[4];

        private uint _noiseShiftRegister = 0x7FFFF;

        private float _cyclesPerSample = 1108405f / 44100f;
        private float _cycleAccumulator;
        private int _sampleRate = 44100;
        private float _clockHz = 1108405f;

        /// <summary>
        /// True when <see cref="Clock"/> produced a finished sample.
        /// </summary>
        public bool SampleReady;

        /// <summary>
        /// The most recently produced mono sample.
        /// </summary>
        public float LastSample;

        // The volume of the same snapshot.
        private int _volume;

        // Octave shifts: bass is the lowest voice, soprano the highest.
        private static readonly int[] s_octaveShift = { 3, 2, 1, 0 }; // bass, alto, soprano, noise

        /// <summary>
        /// Target output sample rate in Hz.
        /// </summary>
        public int SampleRate
        {
            get => _sampleRate;
            set
            {
                _sampleRate = value;
                _cyclesPerSample = _clockHz / _sampleRate;
            }
        }

        /// <summary>
        /// The chip clock the sound section runs at, in Hz (PAL/NTSC differ).
        /// </summary>
        public float ClockHz
        {
            get => _clockHz;
            set
            {
                _clockHz = value;
                _cyclesPerSample = _clockHz / _sampleRate;
            }
        }

        /// <summary>
        /// Update the latched register state the sound section reads each tick.
        /// </summary>
        /// <param name="bass">
        /// $900A.
        /// </param>
        /// <param name="alto">
        /// $900B.
        /// </param>
        /// <param name="soprano">
        /// $900C.
        /// </param>
        /// <param name="noise">
        /// $900D.
        /// </param>
        /// <param name="volume">
        /// Master volume 0-15.
        /// </param>
        public void SetRegisters(byte bass, byte alto, byte soprano, byte noise, int volume)
        {
            _voiceRegisters[0] = bass;
            _voiceRegisters[1] = alto;
            _voiceRegisters[2] = soprano;
            _voiceRegisters[3] = noise;
            _volume = volume;
        }

        /// <summary>
        /// Reset every voice and the resampler.
        /// </summary>
        public void Reset()
        {
            for (int i = 0; i < 4; i++)
            {
                _counters[i] = 0;
                _toggles[i] = false;
                _voiceRegisters[i] = 0;
            }
            _noiseShiftRegister = 0x7FFFF;
            _cycleAccumulator = 0f;
            _volume = 0;
            SampleReady = false;
            LastSample = 0f;
        }

        /// <summary>
        /// Advance the sound section by <paramref name="cycles"/> chip cycles,
        /// emitting at most one finished sample per call.
        /// </summary>
        /// <param name="cycles">
        /// Chip cycles to run (typically 1).
        /// </param>
        public void Clock(int cycles = 1)
        {
            for (int cycle = 0; cycle < cycles; cycle++)
            {
                // Advance the three tone voices + noise toggle dividers.
                for (int voice = 0; voice < 4; voice++)
                {
                    byte register = _voiceRegisters[voice];
                    if ((register & 0x80) == 0)
                    {
                        continue; // voice disabled
                    }
                    // Higher register value → shorter period → higher pitch.
                    int period = (128 - (register & 0x7F)) << s_octaveShift[voice];
                    if (period < 1)
                    {
                        period = 1;
                    }
                    if (--_counters[voice] <= 0)
                    {
                        _counters[voice] = period;
                        _toggles[voice] = !_toggles[voice];
                        if (voice == 3 && _toggles[voice])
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

        /// <summary>
        /// Run the engine until one sample is ready and return it (pull-style).
        /// </summary>
        /// <returns>
        /// The next mono sample.
        /// </returns>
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
            uint bit = ((_noiseShiftRegister >> 0) ^ (_noiseShiftRegister >> 1)) & 1;
            _noiseShiftRegister = (_noiseShiftRegister >> 1) | (bit << 18);
        }

        private float MixSample()
        {
            if (_volume == 0)
            {
                return 0f;
            }

            float sum = 0f;
            // Three tone voices: square ±1 when enabled.
            for (int voice = 0; voice < 3; voice++)
            {
                if ((_voiceRegisters[voice] & 0x80) != 0)
                {
                    sum += _toggles[voice] ? 0.25f : -0.25f;
                }
            }
            // Noise voice: current LFSR low bit when enabled.
            if ((_voiceRegisters[3] & 0x80) != 0)
            {
                sum += ((_noiseShiftRegister & 1) != 0 ? 0.25f : -0.25f);
            }

            return sum * (_volume / 15f);
        }
    }
}
