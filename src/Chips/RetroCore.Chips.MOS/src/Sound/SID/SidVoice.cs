//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Sound.SID
{
    /// <summary>
    /// One voice of the 6581: the 24-bit phase, the four waveforms made from it, and the envelope.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// The registers and the waveforms are in the 6581 data sheet (Commodore 64 Programmer's Reference
    /// Guide, appendix O). The wiring behind them, such as the taps of the noise register, the fold of the
    /// triangle and the direct line from the sawtooth output back to the phase, is described in the notes
    /// that come with the SID programs of the C64 test collection (noisewriteback, ringmod, osc_topbit,
    /// oscinit). What is known only from the results of those programs is said so where it is used.
    /// <para><b>Joined waveforms</b></para>
    /// Each waveform drives the same twelve output lines. With two or more selected a line is high only when
    /// all of them have it high, and because the lines are weak, low ones pull their neighbours down.
    /// How far is an analogue matter that differs from chip to chip; the rules here are our own.
    /// </remarks>
    internal sealed class SidVoice
    {
        /// <summary>
        /// The envelope of this voice.
        /// </summary>
        public readonly SidEnvelope Envelope = new SidEnvelope();

        private int _noiseStep;                // the next step of s_noiseFill
        private int _fadeStep;                 // the next step of s_fadingLines

        private SidVoice _source = null!;    // the voice that synchronizes and ring-modulates this one
        private uint _phase = PowerOnPhase;
        private uint _frequency;
        private bool _topRose;                 // the top bit of the phase went from 0 to 1 in this clock
        private int _control;
        private int _pulseWidth;
        private bool _pulse;                   // the pulse compare of the last clock
        private int _output;                   // the twelve lines
        private uint _noise;
        private int _noiseLines;               // the noise register on the twelve lines
        private int _clocksToShift;
        private int _clocksToFill;
        private int _clocksToFade;

        // The control register.
        private const int GateBit = 0x01;
        private const int SyncBit = 0x02;
        private const int RingBit = 0x04;
        private const int TestBit = 0x08;
        private const int TriangleBit = 0x10;
        private const int SawtoothBit = 0x20;
        private const int PulseBit = 0x40;
        private const int NoiseBit = 0x80;

        private const uint PhaseMask = 0xFFFFFF;
        private const uint PhaseTop = 0x800000;
        private const uint NoiseClockBit = 0x080000;   // the noise register shifts when this phase bit rises
        private const uint PowerOnPhase = 0x555555;    // oscinit: read on real chips; a reset leaves the phase alone

        private const int AllLines = 0xFFF;
        private const int TopLine = 0x800;
        private const int NoiseLinesMask = 0xFF0;      // noise drives the upper eight of the twelve lines

        // The noise register: 23 bits, eight of them on the output.
        private const uint NoiseMask = 0x7FFFFF;
        private const uint NoiseAtReset = 0x7FFFFE;
        private const uint NoiseTaps = (1u << 20) | (1u << 18) | (1u << 14) | (1u << 11) | (1u << 9) | (1u << 5) | (1u << 2) | 1u;
        private const uint LowestThreeTaps = (1u << 5) | (1u << 2) | 1u;

        // Clocks from the rise of the phase bit to the shift: the register is in two halves, and each
        // takes a clock (noisewriteback).
        private const int NoiseShiftDelay = 2;

        // How long the noise register and the output lines keep what nothing drives.
        private static readonly SidChipTimes s_times = SidChipTimes.InUse;
        private static readonly int s_noiseFillStart = s_times.NoiseStep(0);
        private static readonly int s_fadeStart = s_times.FadeStep(0);

        // The bits of the noise register that turn to one together while the test bit is on, step by step.
        // Seen on a real chip (wf12nsr of the C64 test collection, register $1B with noise and pulse): the
        // output taps turn one by one, first those of $1B bits 4, 6, 7, 3, 5 and 2.
        // Nobody has seen the rest, so it is a choice: bits 1 and 0 come last, and the bits between two taps
        // turn with the tap below them.
        private static readonly uint[] s_noiseFill =
        {
            0x003800,    // bits 11-13, $1B bit 4
            0x0C0000,    // bits 18-19, $1B bit 6
            0x700000,    // bits 20-22, $1B bit 7
            0x000600,    // bits 9-10, $1B bit 3
            0x03C000,    // bits 14-17, $1B bit 5
            0x0001E0,    // bits 5-8, $1B bit 2
            0x00001C,    // bits 2-4, $1B bit 1
            0x000003,    // bits 0-1, $1B bit 0
        };

        // The lines that fall together when no waveform is selected, step by step. The order of the upper
        // eight was measured on a 6581R4AR (SidChipTimes names the source); that it holds for other types
        // is a choice. The lower four cannot be read and nothing is known of them; they fall with the last.
        private static readonly int[] s_fadingLines =
        {
            0x400, 0x800, 0x200, 0x100, 0x040, 0x080, 0x020, 0x01F
        };

        // The middle of the 12-bit output is silence. Half the swing at full level is 0.5.
        private const int OutputMiddle = 0x800;
        private const float AmplitudeScale = 1f / (0x800 * 512);

        // The twelve lines for each value the joined waveforms would give without pulling at each other.
        private static readonly ushort[] s_triangleWithSawtooth = MakeTriangleWithSawtooth();
        private static readonly ushort[] s_withPulse = MakeWithPulse();

        /// <summary>
        /// Creates a voice as it is after power-on.
        /// </summary>
        public SidVoice() => Reset();

        /// <summary>
        /// The upper eight of the twelve output lines, as register $D41B shows them.
        /// </summary>
        public byte Shown => (byte)(_output >> 4);

        /// <summary>
        /// The voice's output: the waveform times the level, about -0.5 to 0.5.
        /// </summary>
        public float Amplitude => (_output - OutputMiddle) * Envelope.Level * AmplitudeScale;

        /// <summary>
        /// Says which voice this one takes its synchronization and ring modulation from.
        /// </summary>
        /// <param name="source">
        /// That voice.
        /// </param>
        public void SetSource(SidVoice source) => _source = source;

        /// <summary>
        /// Clears the registers. The phase stays what it was.
        /// </summary>
        public void Reset()
        {
            Envelope.Reset();
            _frequency = 0;
            _topRose = false;
            _control = 0;
            _pulseWidth = 0;
            _pulse = false;
            _output = 0;
            SetNoise(NoiseAtReset);
            _clocksToShift = 0;
            _clocksToFill = 0;
            _clocksToFade = 0;
        }

        /// <summary>
        /// Writes one of the voice's seven registers.
        /// </summary>
        /// <param name="register">
        /// Its number, from 0.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public void Write(int register, byte value)
        {
            switch (register)
            {
                case 0:
                    _frequency = (_frequency & 0xFF00) | value;
                    break;
                case 1:
                    _frequency = (_frequency & 0x00FF) | ((uint)value << 8);
                    break;
                case 2:
                    _pulseWidth = (_pulseWidth & 0xF00) | value;
                    break;
                case 3:
                    _pulseWidth = (_pulseWidth & 0x0FF) | ((value & 0x0F) << 8);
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

        /// <summary>
        /// First part of a clock: moves the phase, the noise register and the envelope on.
        /// </summary>
        public void Clock()
        {
            Envelope.Clock();
            if ((_control & TestBit) != 0)
            {
                if (_clocksToFill != 0 && --_clocksToFill == 0)
                {
                    FillNoise();
                }
                return;
            }

            uint next = (_phase + _frequency) & PhaseMask;
            uint rose = next & ~_phase;
            _phase = next;
            _topRose = (rose & PhaseTop) != 0;
            if (_clocksToShift != 0 && --_clocksToShift == 0)
            {
                ShiftJoinedNoise();
            }
            if ((rose & NoiseClockBit) != 0)
            {
                _clocksToShift = NoiseShiftDelay;
            }
        }

        /// <summary>
        /// Second part of a clock, after all voices had their first: hard synchronization. The phase starts
        /// again when the top bit of the source's phase rises, but not when the source is started again by
        /// its own source in the same clock.
        /// </summary>
        public void Synchronize()
        {
            if ((_control & SyncBit) == 0 || !_source._topRose)
            {
                return;
            }
            if ((_source._control & SyncBit) == 0 || !_source._source._topRose)
            {
                _phase = 0;
            }
        }

        /// <summary>
        /// Last part of a clock: puts the selected waveforms on the output lines.
        /// </summary>
        public void MakeOutput()
        {
            bool pulse = _pulse;       // the compare of the clock before
            switch (_control >> 4)
            {
                case 0:
                    if (_clocksToFade != 0 && --_clocksToFade == 0)
                    {
                        Fade();
                    }
                    break;
                case TriangleBit >> 4:
                    _output = Triangle();
                    break;
                case SawtoothBit >> 4:
                    _output = (int)(_phase >> 12);
                    break;
                case PulseBit >> 4:
                    _output = pulse ? AllLines : 0;
                    break;
                case NoiseBit >> 4:
                    _output = _noiseLines;
                    break;
                default:
                    MakeJoinedOutput(pulse);
                    break;
            }
            _pulse = (int)(_phase >> 12) >= _pulseWidth || (_control & TestBit) != 0;
        }

        // Our own rule for the 6581: a line stays high only when the four below it are high as well.
        private static ushort[] MakeTriangleWithSawtooth()
        {
            ushort[] table = new ushort[AllLines + 1];
            for (int lines = 0; lines < table.Length; lines++)
            {
                table[lines] = (ushort)(lines & (lines << 1) & (lines << 2) & (lines << 3) & (lines << 4));
            }
            return table;
        }

        // Our own rule for the 6581: with pulse, a low line pulls down the two above it.
        private static ushort[] MakeWithPulse()
        {
            ushort[] table = new ushort[AllLines + 1];
            for (int lines = 0; lines < table.Length; lines++)
            {
                table[lines] = (ushort)(lines & (lines << 1) & (lines << 2));
            }
            return table;
        }

        private void WriteControl(byte value)
        {
            int before = _control;
            _control = value;
            Envelope.SetGate((value & GateBit) != 0);

            if ((value & ~before & TestBit) != 0)
            {
                _phase = 0;
                _topRose = false;
                _pulse = true;
                _clocksToShift = 0;
                _clocksToFill = s_noiseFillStart;
                _noiseStep = 0;
            }
            else if ((before & ~value & TestBit) != 0)
            {
                LetNoiseGo(before, before & value);
                _clocksToFill = 0;
            }

            if (value >> 4 == 0 && before >> 4 != 0)
            {
                _clocksToFade = s_fadeStart;
                _fadeStep = 0;
            }
        }

        // The triangle is the phase folded over at its middle: with the top bit set the others are turned
        // over. Ring modulation takes the exclusive or of that bit with the inverted top bit of the
        // source for it (ringmod: "MSB EOR NOT sync_source MSB"), but the sawtooth switch turns it off.
        private int Triangle()
        {
            uint fold = _phase;
            if ((_control & (RingBit | SawtoothBit)) == RingBit)
            {
                fold ^= ~_source._phase;
            }
            uint folded = (fold & PhaseTop) != 0 ? ~_phase : _phase;
            return (int)(folded >> 11) & 0xFFE;
        }

        private void MakeJoinedOutput(bool pulse)
        {
            int selected = _control & 0xF0;
            if (selected == (NoiseBit | PulseBit))
            {
                // Pulse alone lets the noise lines fight it out: one low line takes them all down.
                // While the test bit holds the noise register it drives the lines hard enough.
                bool stays = (_control & TestBit) != 0 || _noiseLines == NoiseLinesMask;
                _output = pulse && stays ? _noiseLines : 0;
                return;
            }

            int lines = JoinedWithoutNoise(selected, pulse);
            if ((selected & NoiseBit) != 0)
            {
                lines &= _noiseLines;
                if ((_control & TestBit) == 0)
                {
                    PullNoise(lines);
                }
            }
            _output = lines;

            // The top line of the sawtooth is the top bit of the phase itself, with nothing in between: a
            // low line clears that bit (osc_topbit).
            if ((selected & SawtoothBit) != 0 && (lines & TopLine) == 0)
            {
                _phase &= ~PhaseTop;
            }
        }

        // What triangle, sawtooth and pulse give together.
        private int JoinedWithoutNoise(int selected, bool pulse)
        {
            if ((selected & PulseBit) != 0 && !pulse)
            {
                return 0;
            }
            int lines = AllLines;
            if ((selected & TriangleBit) != 0)
            {
                lines &= Triangle();
            }
            if ((selected & SawtoothBit) != 0)
            {
                lines &= (int)(_phase >> 12);
            }
            if ((selected & (TriangleBit | SawtoothBit)) == (TriangleBit | SawtoothBit))
            {
                lines = s_triangleWithSawtooth[lines];
            }
            return (selected & PulseBit) != 0 ? s_withPulse[lines] : lines;
        }

        private void SetNoise(uint value)
        {
            _noise = value;
            _noiseLines = (int)(((value >> 20) & 1) << 11
                | ((value >> 18) & 1) << 10
                | ((value >> 14) & 1) << 9
                | ((value >> 11) & 1) << 8
                | ((value >> 9) & 1) << 7
                | ((value >> 5) & 1) << 6
                | ((value >> 2) & 1) << 5
                | (value & 1) << 4);
        }

        // One step of the noise register. The bottom bit is the exclusive or of bits 22 and 17; the test
        // bit puts a one in place of bit 22.
        private void ShiftNoise(uint testBit)
        {
            uint bottom = ((_noise >> 22) | testBit) ^ (_noise >> 17);
            SetNoise(((_noise << 1) | (bottom & 1)) & NoiseMask);
        }

        // Joined with pulse alone the lines pull at the register only while it shifts, but then in both
        // halves of the shift (noisewriteback, wf12nsr).
        private void ShiftJoinedNoise()
        {
            bool pulled = (_control & 0xF0) == (NoiseBit | PulseBit);
            if (pulled && (_noiseLines != NoiseLinesMask || !_pulse))
            {
                SetNoise(_noise & ~NoiseTaps);
            }
            ShiftNoise(0);
            if (pulled && (_noiseLines != NoiseLinesMask || !_pulse))
            {
                SetNoise(_noise & ~NoiseTaps);
            }
        }

        // The output taps of the noise register are on the lines with no buffer in between, so a line that
        // another waveform holds low clears its bit.
        private void PullNoise(int lines)
        {
            int low = _noiseLines & ~lines;
            if (low == 0)
            {
                return;
            }
            uint cleared = 0;
            cleared |= (uint)((low >> 11) & 1) << 20;
            cleared |= (uint)((low >> 10) & 1) << 18;
            cleared |= (uint)((low >> 9) & 1) << 14;
            cleared |= (uint)((low >> 8) & 1) << 11;
            cleared |= (uint)((low >> 7) & 1) << 9;
            cleared |= (uint)((low >> 6) & 1) << 5;
            cleared |= (uint)((low >> 5) & 1) << 2;
            cleared |= (uint)((low >> 4) & 1);
            SetNoise(_noise & ~cleared);
        }

        // The test bit lets go. While it was on, the register stood in the first half of a shift: the second
        // half of its cells followed the first half and the lines. Letting go ends that shift.
        // Which lines still count at that moment was read off the 63 tables of the noise_writeback_check
        // programs, taken from real 6581 chips: those of a triangle or sawtooth that is selected both
        // before and after. When only pulse stays, and a triangle or sawtooth is taken away, the three
        // lowest taps are still low. The programs call the last case unsteady.
        private void LetNoiseGo(int before, int both)
        {
            if ((both & NoiseBit) != 0)
            {
                if ((both & (TriangleBit | SawtoothBit)) != 0)
                {
                    PullNoise(JoinedWithoutNoise(both & 0xF0, pulse: true));
                }
                else if ((both & PulseBit) != 0 && (before & (TriangleBit | SawtoothBit)) != 0)
                {
                    SetNoise(_noise & ~LowestThreeTaps);
                }
            }
            ShiftNoise(1);
        }

        // One step of the filling with ones, and the wait for the next.
        private void FillNoise()
        {
            SetNoise(_noise | s_noiseFill[_noiseStep]);
            _noiseStep++;
            if (_noiseStep < SidChipTimes.NoiseSteps)
            {
                _clocksToFill = s_times.NoiseStep(_noiseStep);
            }
        }

        // One step of the output falling to zero, and the wait for the next.
        private void Fade()
        {
            _output &= ~s_fadingLines[_fadeStep];
            _fadeStep++;
            if (_fadeStep < SidChipTimes.FadeSteps)
            {
                _clocksToFade = s_times.FadeStep(_fadeStep);
            }
        }
    }
}
