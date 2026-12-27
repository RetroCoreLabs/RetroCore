//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Sound.SID
{
    /// <summary>
    /// One of the three SID voices, run one clock at a time: a 24-bit phase counter with
    /// triangle, sawtooth, pulse and noise outputs, hard sync and ring modulation from the voice
    /// before it, and an envelope.
    /// </summary>
    /// <remarks>
    /// The waveforms, sync and ring modulation are those of the 6581 data sheet. The delays (noise
    /// two clocks after its phase bit, pulse one clock after its compare), what the test bit does
    /// to the noise register, and what joined waveforms do are not in it: other implementations
    /// agree on them, and the SID programs of the C64 test collection check them.
    /// </remarks>
    internal sealed class SidChannel
    {
        private const byte Sync = (byte)VoiceControlBits.SYNC;
        private const byte Ring = (byte)VoiceControlBits.RINGMOD;
        private const byte Test = (byte)VoiceControlBits.TEST;
        private const byte Triangle = (byte)VoiceControlBits.TRI;
        private const byte Saw = (byte)VoiceControlBits.SAW;
        private const byte Pulse = (byte)VoiceControlBits.PUL;
        private const byte Noise = (byte)VoiceControlBits.NOI;
        private const byte WaveformBits = Triangle | Saw | Pulse | Noise;

        private const uint PhaseMask = 0xFFFFFF;
        private const uint PhaseTop = 0x800000;
        private const uint NoiseClockBit = 0x080000;    // phase bit 19 clocks the noise register

        // The bits of the noise register that reach the output.
        private const uint NoiseTaps = 1 << 20 | 1 << 18 | 1 << 14 | 1 << 11 | 1 << 9 | 1 << 5 | 1 << 2 | 1 << 0;

        // A 6581 noise register held by the test bit fills with ones, starting after so many
        // clocks and going on in steps of so many. It hangs on the temperature of the chip.
        private const int NoiseFillStart = 35000;
        private const int NoiseFillStep = 1000;

        // The 12 output bits of noise and pulse on their way up from zero, as the test bit lets go.
        private const uint NoiseAndPulseRisen = 0xF80;

        // The output with no waveform selected stays and then fades, after and in steps of so many clocks.
        private const int FadeStart = 182000;
        private const int FadeStep = 1500;

        private SidChannel _source = null!;     // the voice that syncs and ring-modulates this one

        private byte _control;
        private uint _frequency;
        private uint _pulseWidth;
        private uint _phase = 0x555555;     // every other bit is high at power-on; reset does not change it
        private bool _topRose;          // phase bit 23 went from 0 to 1 on this clock
        private uint _noise;
        private int _noiseWait;         // clocks until the noise register shifts; 0 = none waiting
        private int _noiseFill;
        private int _fade;
        private uint _pulseLevel;       // $FFF or 0, as compared on the previous clock
        private uint _output;           // the 12 bits sent to the converter

        /// <summary>The envelope of this voice.</summary>
        public readonly SidEnvelope Envelope = new SidEnvelope();

        /// <summary>The top eight output bits, as $D41B shows them for voice 3.</summary>
        public byte Shown => (byte)(_output >> 4);

        /// <summary>The sound level now, about -1.0 to +1.0 before the volume.</summary>
        public float Amplitude => ((int)_output - 0x800) * Envelope.Level * (1f / (0x800 * 512));

        /// <summary>Connects the voice whose phase syncs and ring-modulates this one.</summary>
        /// <param name="source">The voice before this one; voice 3 for voice 1.</param>
        public void SetSource(SidChannel source)
        {
            _source = source;
        }

        /// <summary>Resets the voice. The phase keeps its value, as on the chip.</summary>
        public void Reset()
        {
            _control = 0;
            _frequency = 0;
            _pulseWidth = 0;
            _topRose = false;
            _noise = 0x7FFFFE;  // all ones, shifted once when reset ends
            _noiseWait = 0;
            _noiseFill = 0;
            _fade = 0;
            _pulseLevel = 0xFFF;
            _output = 0;
            Envelope.Reset();
        }

        /// <summary>Writes one of the voice's seven registers.</summary>
        /// <param name="register">Register number within the voice, 0-6.</param>
        /// <param name="value">Value written.</param>
        public void Write(int register, byte value)
        {
            switch (register)
            {
                case 0:
                    _frequency = (_frequency & 0xFF00) | value;
                    break;
                case 1:
                    _frequency = (_frequency & 0x00FF) | (uint)(value << 8);
                    break;
                case 2:
                    _pulseWidth = (_pulseWidth & 0xF00) | value;
                    ComparePulse();
                    break;
                case 3:
                    _pulseWidth = (_pulseWidth & 0x0FF) | (uint)((value & 0x0F) << 8);
                    ComparePulse();
                    break;
                case 4:
                    WriteControl(value);
                    break;
                case 5:
                    Envelope.SetAttackDecay(value);
                    break;
                case 6:
                    Envelope.SetSustainRelease(value);
                    break;
            }
        }

        /// <summary>Moves the phase and the noise register on by one clock.</summary>
        public void Clock()
        {
            Envelope.Clock();

            if ((_control & Test) != 0)
            {
                // The phase stands at zero. The top bit cannot rise.
                _topRose = false;
                _pulseLevel = 0xFFF;
                if (_noiseFill != 0 && --_noiseFill == 0)
                {
                    _noise |= 1;
                    _noise = (_noise | (_noise << 1)) & 0x7FFFFF;
                    _noiseFill = _noise == 0x7FFFFF ? 0 : NoiseFillStep;
                }
                return;
            }

            uint next = (_phase + _frequency) & PhaseMask;
            uint risen = next & ~_phase;
            _phase = next;
            _topRose = (risen & PhaseTop) != 0;
            if ((risen & NoiseClockBit) != 0)
            {
                _noiseWait = 2;
            }
            else if (_noiseWait != 0 && --_noiseWait == 0)
            {
                if ((_control & WaveformBits) == (Noise | Pulse))
                {
                    WriteNoiseBack(_output);    // pulse alone pulls only in the shift, see PullsNoise
                }
                ShiftNoise((_noise >> 22) & 1);
            }
        }

        /// <summary>
        /// Starts this voice again when its source passes the middle of its cycle. Called when all
        /// three phases have moved. A source that is itself restarted on this clock does not count.
        /// </summary>
        public void Synchronize()
        {
            if ((_control & Sync) != 0 && _source._topRose
                && !((_source._control & Sync) != 0 && _source._source._topRose))
            {
                _phase = 0;
            }
        }

        /// <summary>Works out the 12 output bits of this clock.</summary>
        public void MakeOutput()
        {
            if ((_control & WaveformBits) != 0)
            {
                Mix();
            }
            else if (_fade != 0 && --_fade == 0)
            {
                _output &= _output >> 1;
                _fade = _output == 0 ? 0 : FadeStep;
            }

            // The compare is heard one clock later.
            ComparePulse();
        }

        private void ComparePulse()
        {
            if ((_control & Test) == 0)
            {
                _pulseLevel = (_phase >> 12) >= _pulseWidth ? 0xFFFu : 0u;
            }
        }

        private void WriteControl(byte value)
        {
            byte before = _control;
            _control = value;

            bool held = (before & Test) != 0;
            bool holds = (value & Test) != 0;
            if (holds && !held)
            {
                _phase = 0;
                _noiseWait = 0;
                _noiseFill = NoiseFillStart;
                _pulseLevel = 0xFFF;
            }
            else if (held && !holds)
            {
                // Letting go shifts the noise register once, with a one in place of its top bit.
                // Until then the waveforms selected both before and after pull it low. The rules
                // are worked out from the noise_writeback_check programs of the C64 test
                // collection, which hold what real 6581 chips gave for every pair of waveforms.
                byte kept = (byte)(before & value);
                if (PullsNoise(kept))
                {
                    WriteNoiseBack(_output);
                }
                else if (PullsNoise(before) && (kept & (Noise | Pulse)) == (Noise | Pulse))
                {
                    // The lines were held at zero, and noise and pulse alone let them rise this far.
                    WriteNoiseBack(NoiseAndPulseRisen);
                }
                else if ((before & WaveformBits) == (Noise | Pulse) && _output == 0)
                {
                    WriteNoiseBack(0);
                }
                ShiftNoise(1);
            }

            if ((value & WaveformBits) != 0)
            {
                Mix();
            }
            else if ((before & WaveformBits) != 0)
            {
                _fade = FadeStart;
            }

            Envelope.SetGate((value & (byte)VoiceControlBits.GATE) != 0);
        }

        // The new bottom bit is the top bit, or a one while the test bit lets go, against bit 17.
        private void ShiftNoise(uint top)
        {
            _noise = ((_noise << 1) | (top ^ ((_noise >> 17) & 1))) & 0x7FFFFF;
        }

        // The eight noise bits at the top of the 12 output bits.
        private uint NoiseOutput()
        {
            return ((_noise >> 9) & 0x800) | ((_noise >> 8) & 0x400) | ((_noise >> 5) & 0x200) | ((_noise >> 3) & 0x100)
                | ((_noise >> 2) & 0x080) | ((_noise << 1) & 0x040) | ((_noise << 3) & 0x020) | ((_noise << 4) & 0x010);
        }

        // Joined waveforms pull output lines low, and the noise register bits on them with it.
        private void WriteNoiseBack(uint o)
        {
            _noise &= ~NoiseTaps | ((o & 0x800) << 9) | ((o & 0x400) << 8) | ((o & 0x200) << 5) | ((o & 0x100) << 3)
                | ((o & 0x080) << 2) | ((o & 0x040) >> 1) | ((o & 0x020) >> 3) | ((o & 0x010) >> 4);
        }

        // True when noise is joined with triangle or sawtooth, which pull the noise register low all
        // the time on a 6581. Pulse alone is weaker: it only decides what a shift passes on to the
        // next bit. Both come from real chips. In the noise_writeback_check programs of the C64 test
        // collection the voice stands still, and pulse leaves the register as it is; in wf12nsr it
        // runs, and three shifts turn $7FFFFE into $040200.
        private static bool PullsNoise(byte control)
        {
            return (control & Noise) != 0 && (control & (Triangle | Saw)) != 0;
        }

        // Joins the selected waveforms into the output.
        private void Mix()
        {
            uint output = 0xFFF;
            uint saw = _phase >> 12;

            if ((_control & Triangle) != 0)
            {
                // The top phase bit folds the ramp. Ring modulation swaps the fold with the top bit
                // of the source, but not while sawtooth is selected too.
                bool fold = (_phase & PhaseTop) != 0;
                if ((_control & (Ring | Saw)) == Ring)
                {
                    fold ^= (_source._phase & PhaseTop) == 0;
                }
                output = ((fold ? ~_phase : _phase) >> 11) & 0xFFE;
            }
            if ((_control & Saw) != 0)
            {
                output &= saw;
                if ((_control & Triangle) != 0)
                {
                    // Triangle and sawtooth together tie each output line to its neighbours: a bit
                    // stays high only when the four below it are high. An approximation, on average
                    // 16 of 4096 away from samples taken of a 6581.
                    output &= (output << 1) & (output << 2) & (output << 3) & (output << 4);
                }
            }
            if ((_control & Pulse) != 0)
            {
                if ((_control & (Triangle | Saw)) != 0)
                {
                    // The pulse line ties neighbouring bits together: a low bit pulls down the ones
                    // beside it. An approximation; a real chip differs from piece to piece.
                    output &= (output >> 1) & (output << 1);
                    output = System.Math.Min(output << 1, 0xFFFu);
                }
                output &= _pulseLevel;
            }
            if ((_control & Noise) != 0)
            {
                output &= NoiseOutput();
                if ((_control & WaveformBits) == (Noise | Pulse) && (_control & Test) == 0 && output != 0xFF0)
                {
                    // One low noise line pulls all the others down: wf12nsr reads zero with only the
                    // lowest of them low. The test bit holds the lines up.
                    output = 0;
                }
                else if ((_control & Pulse) != 0)
                {
                    output = output < 0xF00 ? 0 : output & (output << 1) & (output << 2);
                }
            }
            _output = output;

            // Sawtooth joined with another waveform can pull the top phase bit low.
            if ((_control & Saw) != 0 && (_control & (Triangle | Pulse | Noise)) != 0)
            {
                _phase &= (output << 12) | 0x7FFFFF;
            }
            if (PullsNoise(_control) && (_control & Test) == 0 && _noiseWait != 1)
            {
                WriteNoiseBack(_output);
            }
        }
    }
}
