//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Yamaha
{
    /// <summary>
    /// The sound half of the YM3812: 18 operator slots, their phase and envelope generators,
    /// the nine channels and the output.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// What the Application Manual says is cited by page. Where the manual says nothing, the
    /// behaviour below follows chip-level descriptions traced from the die, and the comment
    /// says "not in Yamaha's documents". The envelope design in particular is not in the
    /// manual; the tests check it against the manual's own attack and decay time table
    /// (Table 3-6, p.16), which it matches to within a few samples on every rate.
    /// <para><b>One sample</b></para>
    /// The slots are worked in order 1 to 18 (manual p.7: the 18 slots pass one operator cell
    /// in turn), so a channel's modulator (its first slot) is done before its carrier. For
    /// each slot: feedback, envelope, phase, then the operator output. The channel outputs are
    /// summed, converted to the 3-bit exponent and 10-bit mantissa the MO pin carries
    /// (p.22, Fig. 3-4), and handed to the host's mixer.
    /// <para><b>Rhythm mode</b></para>
    /// With register BD D5 set, channels 7-9 become the five drums (p.20, Table 3-9): the bass
    /// drum on slots 13 and 16, the high hat on 14, the tom tom on 15, the snare drum on 17 and
    /// the top cymbal on 18, each keyed by its own bit of register BD. The manual gives only
    /// the slots and the key bits. How the high hat, snare drum and top cymbal take their phase
    /// from slots 14 and 18 and from a noise generator, and that the drum channels are heard
    /// twice as loud, are not in Yamaha's documents; they follow chip-level descriptions of
    /// the real part (see the BUGS row on the YM3812).
    /// </remarks>
    public sealed partial class YM3812
    {
        // ── Slots and channels ───────────────────────────────────────────

        private readonly Operator[] _operators = new Operator[SlotCount];

        // The master clock in Hz; the sample rate is this divided by 72 (p.17).
        private readonly int _masterClockHz;

        // ── Low-frequency counters (not in Yamaha's documents) ───────────

        // Sample periods since reset. Tremolo steps every 64 and vibrato every 1024.
        private uint _lfoCounter;

        // Tremolo: a triangle of 210 steps (up 0..104, then down), one step every 64 sample
        // periods, so one cycle is 13440 sample periods: 3.7 Hz at 3.6 MHz (manual p.12 says
        // 3.7 Hz). The value in envelope steps is the position shifted right 2 (DEP-AM = 1,
        // up to 26 steps = 4.875 dB; the manual says 4.8 dB) or 4 (DEP-AM = 0, up to 6 steps
        // = 1.125 dB; the manual says 1 dB). Worked out at the end of a sample period and used
        // in the next one.
        private int _tremoloPosition;
        private int _tremolo;

        // Vibrato: 8 positions, one every 1024 sample periods (6.1 Hz at 3.6 MHz; the manual,
        // p.12, says 6.4 Hz - see the BUGS row).
        private int _vibratoPosition;

        // ── Envelope clock (not in Yamaha's documents) ───────────────────

        // The envelope generators step on every second sample period; _envelopeHalf says which
        // half this is. _envelopeTimer counts the stepping periods; the number of trailing
        // zero bits of its low 13 bits (plus 1) sets which rates step on this period.
        private bool _envelopeHalf;
        private uint _envelopeTimer;
        private int _envelopeTimerShift;
        private int _envelopeTimerLow;

        // ── Output ───────────────────────────────────────────────────────

        // The value the MO pin carried for the last sample period, as a signed number.
        private int _lastOutput;

        // The mixer's sample rate and the step down to it from the chip's rate. The chip makes
        // masterClock / 72 samples a second; each mixer sample is the average of the chip
        // samples that fall in its window.
        private int _mixerSampleRate;
        private long _resampleAccumulator;
        private long _resampleSum;
        private int _resampleCount;

        // ── Rhythm (not in Yamaha's documents) ───────────────────────────

        // The noise generator: a 23-bit shift register that steps once for every slot worked
        // (18 times a sample period). Its output bit is bit 22 XOR bit 9 XOR bit 8 XOR bit 0,
        // and that bit is shifted in at the bottom.
        private uint _noise;

        // Phase bits the high hat, snare drum and top cymbal are built from: bits 2, 3, 7 and 8
        // of slot 14's phase and bits 3 and 5 of slot 18's, as last worked.
        private int _highHatBit2;
        private int _highHatBit3;
        private int _highHatBit7;
        private int _highHatBit8;
        private int _cymbalBit3;
        private int _cymbalBit5;

        // ── Composite sine speech mode ───────────────────────────────────

        // Set when a timer 1 overflow keyed every slot on; the key is let go after one sample
        // period (manual p.9: "set to Key-ON (voicing), and then immediately to Key-OFF").
        private bool _csmKeyed;

        // ── Constants ────────────────────────────────────────────────────

        private const int SlotCount = 18;
        private const int ChannelCount = 9;

        // Register addresses (manual p.8).
        private const int RegisterTest = 0x01;
        private const int RegisterCsmNoteSelect = 0x08;
        private const int RegisterRhythm = 0xBD;

        // Envelope generator states.
        private const int EnvelopeAttack = 0;
        private const int EnvelopeDecay = 1;
        private const int EnvelopeSustain = 2;
        private const int EnvelopeRelease = 3;

        // Envelope attenuation is 9 bits of 0.1875 dB: 0 is full level, 0x1FF is 96 dB down
        // (manual p.21: "dynamic range 96dB (resolution of 0.1875)").
        private const int EnvelopeMaximum = 0x1FF;

        // The operator's log-domain sum saturates at 13 bits; anything that large is silent.
        private const int LevelMaximum = 0x1FFF;

        // The attenuation that makes an operator silent (the empty halves of wave select 1
        // and 3).
        private const int SilentLevel = 0x1000;

        // Key sources a slot can be keyed on by (rhythm and CSM come later).
        private const byte KeyNormal = 0x01;
        private const byte KeyDrum = 0x02;
        private const byte KeyCsm = 0x04;

        // The drum slots, 0-based (manual p.20, Table 3-9 numbers them from 1).
        private const int SlotBassDrumModulator = 12;
        private const int SlotHighHat = 13;
        private const int SlotTomTom = 14;
        private const int SlotBassDrumCarrier = 15;
        private const int SlotSnareDrum = 16;
        private const int SlotTopCymbal = 17;

        // The first channel (0-based) rhythm mode takes over.
        private const int FirstDrumChannel = 6;

        // The accumulator is "sign + 15 bits" (manual p.22, Fig. 3-4).
        private const int AccumulatorMaximum = 32767;
        private const int AccumulatorMinimum = -32768;

        // Register offset (from 20, 40, 60, 80, E0) of each slot (manual p.7, Table 2-3).
        private static readonly byte[] s_slotOffset =
        {
            0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x08, 0x09, 0x0A,
            0x0B, 0x0C, 0x0D, 0x10, 0x11, 0x12, 0x13, 0x14, 0x15,
        };

        // For rates of 12 and above: how much the step size grows on each of the four
        // envelope periods, by the low two bits of the rate (not in Yamaha's documents).
        private static readonly byte[,] s_rateStep =
        {
            { 0, 0, 0, 0 },
            { 1, 0, 0, 0 },
            { 1, 0, 1, 0 },
            { 1, 1, 1, 0 },
        };

        // ── Properties ───────────────────────────────────────────────────

        /// <inheritdoc/>
        public SoundChipState SoundState { get; } = new SoundChipState();

        /// <summary>
        /// Gets the master clock frequency in Hz.
        /// </summary>
        public int MasterClockHz => _masterClockHz;

        /// <summary>
        /// Gets the value the MO pin carried for the last sample period, as a signed number
        /// (the 13-bit floating point value of p.22 turned back into an integer).
        /// </summary>
        public int LastOutput => _lastOutput;

        // ── ISoundChip ───────────────────────────────────────────────────

        /// <inheritdoc/>
        public void SetSampleRate(int hz)
        {
            _mixerSampleRate = hz;
            _resampleAccumulator = 0;
            _resampleSum = 0;
            _resampleCount = 0;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The chip pushes its samples to the mixer from <see cref="Tick"/>, so this pull-based
        /// render is not used and returns 0.
        /// </remarks>
        public int Render(float[] buffer, int offset, int length)
        {
            return 0;
        }

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            SoundState.RegisterWithSoundMixer(mixer);
            SetSampleRate(mixer.SampleRate);
        }

        // ── Internal methods (tests) ─────────────────────────────────────

        // The envelope attenuation of a slot (0-17), 9 bits of 0.1875 dB.
        internal int SlotEnvelope(int slot)
        {
            return _operators[slot].Envelope;
        }

        // The envelope generator state of a slot: 0 attack, 1 decay, 2 sustain, 3 release.
        internal int SlotEnvelopeState(int slot)
        {
            return _operators[slot].EnvelopeState;
        }

        // The output of a slot's operator for the last sample period.
        internal int SlotOutput(int slot)
        {
            return _operators[slot].Output;
        }

        // The 10-bit phase a slot's operator used in the last sample period (for a drum slot
        // in rhythm mode, the phase built for the drum).
        internal int SlotPhaseOut(int slot)
        {
            return _operators[slot].PhaseOut;
        }

        // The phase accumulator of a slot, 19 bits, 2^19 to one cycle.
        internal uint SlotPhase(int slot)
        {
            return _operators[slot].Phase;
        }

        // Turns a signed accumulator value into the MO pin's exponent and mantissa (p.22,
        // Fig. 3-4).
        //  - The internal value is "sign + 15 bits", offset binary: the sign bit is 1 for a
        //    value of 0 or more.
        //  - The exponent is 7 minus the number of bits after the sign that equal the opposite
        //    of the sign, counting at most 6.
        //  - For an exponent of 2 or more the first bit that differs is not sent; the mantissa
        //    is the sign and the 9 bits after it. For exponent 1 the mantissa is the sign and
        //    the low 9 bits.
        internal static void EncodeOutput(int value, out int exponent, out int mantissa)
        {
            int sign = value >= 0 ? 1 : 0;
            // For a negative number the run is of 1 bits; inverting makes it a run of 0 bits.
            int magnitudeBits = sign == 1 ? value : ~value;
            int run = 0;
            for (int bit = 14; bit >= 9; bit--)
            {
                if (((magnitudeBits >> bit) & 1) != 0)
                {
                    break;
                }
                run++;
            }
            exponent = 7 - run;
            int dropped = exponent >= 2 ? exponent - 2 : 0;
            mantissa = (sign << 9) | ((value >> dropped) & 0x1FF);
        }

        // Turns the MO pin's exponent and mantissa back into the signed value they stand for.
        // The bits Fig. 3-4 does not send come back as 0 in offset binary, so a value is rounded
        // down to a multiple of 2 ^ (exponent - 2).
        internal static int DecodeOutput(int exponent, int mantissa)
        {
            int sign = (mantissa >> 9) & 1;
            int low = mantissa & 0x1FF;
            if (exponent < 2)
            {
                return sign == 1 ? low : low - 512;
            }
            int dropped = exponent - 2;
            // The first differing bit, which Fig. 3-4 does not send, sits just above the
            // mantissa: a 1 for a positive value, a 0 (under a run of 1s) for a negative one.
            int leading = 1 << 9;
            int magnitude = (leading | low) << dropped;
            if (sign == 1)
            {
                return magnitude;
            }
            // Negative: the bits above the first differing bit are all 1, the bit itself 0.
            int top = -(1 << (dropped + 10));
            return top | (low << dropped);
        }

        // Key scale level (40-55 D7-D6, manual p.14) in envelope steps of 0.1875 dB, from the
        // top four bits of the F-number and the block.
        //  - Table 3-5 at block 7, less 3 dB (32 steps at 6 dB/octave) for each block below,
        //    and never below 0.
        //  - KSL 00 = none, 01 = 3 dB/octave, 10 = 1.5 dB/octave, 11 = 6 dB/octave (Table 3-4).
        internal static int KeyScaleAttenuation(int fnum, int block, int kslCode)
        {
            int keyScale = YM3812Tables.KeyScaleLevelBlock7[fnum >> 6] - ((7 - block) << 5);
            if (keyScale < 0)
            {
                keyScale = 0;
            }
            switch (kslCode)
            {
                case 0:
                    return 0;
                case 1:
                    return keyScale >> 1;
                case 2:
                    return keyScale >> 2;
                default:
                    return keyScale;
            }
        }

        // The operator (p.22): looks the phase up in the log-sine ROM for the selected wave,
        // adds the envelope (shifted left 3: one envelope step is 8 log-sine steps), and turns
        // the sum back into a linear value with the exponent ROM. A negative half gives the
        // value with every bit inverted (not in Yamaha's documents).
        internal static int OperatorOutput(int phase, int waveform, int envelopeOut)
        {
            int quarter = phase & 0xFF;
            if ((phase & 0x100) != 0)
            {
                quarter ^= 0xFF;
            }
            int attenuation;
            bool negative = false;
            // The four waves (p.21, Table 3-10).
            switch (waveform)
            {
                case 0:
                    // Sine.
                    attenuation = YM3812Tables.LogSin[quarter];
                    negative = (phase & 0x200) != 0;
                    break;
                case 1:
                    // Half sine: the negative half is silent.
                    attenuation = (phase & 0x200) != 0 ? SilentLevel : YM3812Tables.LogSin[quarter];
                    break;
                case 2:
                    // Absolute sine: the negative half is turned up.
                    attenuation = YM3812Tables.LogSin[quarter];
                    break;
                default:
                    // Rising quarter of a sine, then silence, twice a cycle.
                    attenuation = (phase & 0x100) != 0 ? SilentLevel : YM3812Tables.LogSin[phase & 0xFF];
                    break;
            }
            int level = attenuation + (envelopeOut << 3);
            if (level > LevelMaximum)
            {
                level = LevelMaximum;
            }
            int value = ((YM3812Tables.Exponent[(level & 0xFF) ^ 0xFF] | 0x400) << 1) >> (level >> 8);
            return negative ? ~value : value;
        }

        // ── Private methods ──────────────────────────────────────────────

        // Clears the sound state (the IC pin; manual p.5). Every envelope starts at full
        // attenuation in the release state (not in Yamaha's documents: the manual only says the
        // chip is initialised).
        private void ResetSound()
        {
            for (int i = 0; i < SlotCount; i++)
            {
                ref Operator op = ref _operators[i];
                op.Phase = 0;
                op.PhaseOut = 0;
                op.Envelope = EnvelopeMaximum;
                op.EnvelopeState = EnvelopeRelease;
                op.EnvelopeOut = EnvelopeMaximum;
                op.Key = 0;
                op.PhaseReset = false;
                op.Output = 0;
                op.PreviousOutput = 0;
                op.FeedbackModulation = 0;
            }
            _lfoCounter = 0;
            _tremoloPosition = 0;
            _tremolo = 0;
            _vibratoPosition = 0;
            _envelopeHalf = false;
            _envelopeTimer = 0;
            _envelopeTimerShift = 0;
            _envelopeTimerLow = 0;
            _noise = 1;
            _highHatBit2 = 0;
            _highHatBit3 = 0;
            _highHatBit7 = 0;
            _highHatBit8 = 0;
            _cymbalBit3 = 0;
            _cymbalBit5 = 0;
            _csmKeyed = false;
            _lastOutput = 0;
            _resampleAccumulator = 0;
            _resampleSum = 0;
            _resampleCount = 0;
        }

        // A data write to a register the sound part uses (the value is already in _registers).
        private void OnSoundRegisterWritten(byte address, byte value)
        {
            if (address >= 0xB0 && address <= 0xB8)
            {
                // KEY-ON (B0-B8 D5, manual p.18) keys both slots of the channel.
                int channel = address - 0xB0;
                int first = YM3812Tables.ChannelFirstSlot[channel];
                SetKey(first, KeyNormal, (value & 0x20) != 0);
                SetKey(first + 3, KeyNormal, (value & 0x20) != 0);
                return;
            }
            if (address == RegisterRhythm)
            {
                // The drum key bits (BD D4-D0, p.20) work only in rhythm mode; leaving rhythm
                // mode lets every drum key go.
                bool rhythm = (value & 0x20) != 0;
                SetKey(SlotHighHat, KeyDrum, rhythm && (value & 0x01) != 0);
                SetKey(SlotTopCymbal, KeyDrum, rhythm && (value & 0x02) != 0);
                SetKey(SlotTomTom, KeyDrum, rhythm && (value & 0x04) != 0);
                SetKey(SlotSnareDrum, KeyDrum, rhythm && (value & 0x08) != 0);
                SetKey(SlotBassDrumModulator, KeyDrum, rhythm && (value & 0x10) != 0);
                SetKey(SlotBassDrumCarrier, KeyDrum, rhythm && (value & 0x10) != 0);
            }
        }

        // Timer 1 overflowed. In composite sine speech mode (register 08 D7) "all slots are
        // set to Key-ON (voicing), and then immediately to Key-OFF" (manual p.9): the key is
        // held for this sample period and let go after it.
        private void OnTimer1Overflow()
        {
            if ((_registers[RegisterCsmNoteSelect] & 0x80) == 0)
            {
                return;
            }
            for (int slot = 0; slot < SlotCount; slot++)
            {
                SetKey(slot, KeyCsm, true);
            }
            _csmKeyed = true;
        }

        private void SetKey(int slot, byte source, bool on)
        {
            ref Operator op = ref _operators[slot];
            if (on)
            {
                op.Key |= source;
            }
            else
            {
                op.Key &= (byte)~source;
            }
        }

        // One sample period of sound.
        private void GenerateSample()
        {
            bool noteSelect = (_registers[RegisterCsmNoteSelect] & 0x40) != 0;
            bool waveSelectEnable = (_registers[RegisterTest] & 0x20) != 0;
            bool rhythm = (_registers[RegisterRhythm] & 0x20) != 0;
            for (int slot = 0; slot < SlotCount; slot++)
            {
                ProcessSlot(slot, noteSelect, waveSelectEnable, rhythm);
                StepNoise();
            }
            if (_csmKeyed)
            {
                for (int slot = 0; slot < SlotCount; slot++)
                {
                    SetKey(slot, KeyCsm, false);
                }
                _csmKeyed = false;
            }

            // The accumulator (manual p.22): each channel's carrier, plus its modulator when
            // the connection bit (C0-C8 D0, p.19) asks for the two in parallel.
            int sum = 0;
            int melodyChannels = rhythm ? FirstDrumChannel : ChannelCount;
            for (int channel = 0; channel < melodyChannels; channel++)
            {
                int first = YM3812Tables.ChannelFirstSlot[channel];
                sum += _operators[first + 3].Output;
                if ((_registers[0xC0 + channel] & 0x01) != 0)
                {
                    sum += _operators[first].Output;
                }
            }
            if (rhythm)
            {
                // The drums, each heard twice (not in Yamaha's documents): the bass drum is its
                // carrier alone, whatever the connection bit; the other four are their slots.
                sum += 2 * _operators[SlotBassDrumCarrier].Output;
                sum += 2 * (_operators[SlotHighHat].Output + _operators[SlotSnareDrum].Output);
                sum += 2 * (_operators[SlotTomTom].Output + _operators[SlotTopCymbal].Output);
            }
            // What the accumulator does when nine channels add up past 15 bits is not in
            // Yamaha's documents; it stops at the ends here.
            if (sum > AccumulatorMaximum)
            {
                sum = AccumulatorMaximum;
            }
            else if (sum < AccumulatorMinimum)
            {
                sum = AccumulatorMinimum;
            }
            EncodeOutput(sum, out int exponent, out int mantissa);
            _lastOutput = DecodeOutput(exponent, mantissa);

            AdvanceCounters();
            PushToMixer(_lastOutput);
        }

        // Feedback, envelope, phase and output of one slot.
        private void ProcessSlot(int slot, bool noteSelect, bool waveSelectEnable, bool rhythm)
        {
            ref Operator op = ref _operators[slot];
            int offset = s_slotOffset[slot];
            int channel = YM3812Tables.SlotToChannel[slot];
            byte r20 = _registers[0x20 + offset];
            byte r40 = _registers[0x40 + offset];
            byte r60 = _registers[0x60 + offset];
            byte r80 = _registers[0x80 + offset];
            byte rA0 = _registers[0xA0 + channel];
            byte rB0 = _registers[0xB0 + channel];
            byte rC0 = _registers[0xC0 + channel];
            int fnum = rA0 | ((rB0 & 0x03) << 8);
            int block = (rB0 >> 2) & 0x07;
            bool isModulator = (slot % 6) < 3;
            // In rhythm mode the high hat, tom tom, snare drum and top cymbal take no
            // modulation and no feedback (not in Yamaha's documents).
            bool unmodulated = rhythm && channel >= FirstDrumChannel && slot != SlotBassDrumModulator && slot != SlotBassDrumCarrier;

            // Feedback (C0-C8 D3-D1, manual p.19, Table 3-8): the sum of the slot's last two
            // outputs, shifted so FB = 1 is a modulation of pi/16 and FB = 7 of 4 pi. An output
            // of 4096 is a phase of 4 cycles (4096 / 1024), so (2 x 4096) >> 8 = 32 phase
            // steps = pi/16 for FB = 1. Using the last two outputs is not in Yamaha's documents.
            int feedback = (rC0 >> 1) & 0x07;
            op.FeedbackModulation = feedback != 0 ? (op.PreviousOutput + op.Output) >> (9 - feedback) : 0;
            op.PreviousOutput = op.Output;

            StepEnvelope(ref op, r20, r40, r60, r80, fnum, block, noteSelect);
            StepPhase(ref op, r20, fnum, block);
            if (slot == SlotHighHat || slot == SlotSnareDrum || slot == SlotTopCymbal)
            {
                DrumPhase(ref op, slot, rhythm);
            }

            // The modulating input: a modulator takes its own feedback; a carrier takes the
            // modulator's output in FM connection (C0 D0 = 0) and nothing in parallel (p.19).
            int modulation;
            if (unmodulated)
            {
                modulation = 0;
            }
            else if (isModulator)
            {
                modulation = op.FeedbackModulation;
            }
            else
            {
                modulation = (rC0 & 0x01) == 0 ? _operators[slot - 3].Output : 0;
            }
            int waveform = waveSelectEnable ? _registers[0xE0 + offset] & 0x03 : 0;
            op.Output = OperatorOutput((op.PhaseOut + modulation) & 0x3FF, waveform, op.EnvelopeOut);
        }

        // The phase of the high hat, snare drum and top cymbal (not in Yamaha's documents).
        //  - The high hat and top cymbal share a select bit: (bit 2 XOR bit 7 of slot 14's
        //    phase) OR (bit 3 of slot 14 XOR bit 5 of slot 18) OR (bit 3 XOR bit 5 of slot 18).
        //  - High hat: the select bit on top, and 0xD0 or 0x34 below it by the select bit XOR
        //    the noise bit.
        //  - Snare drum: bit 8 of slot 14's phase on top, and that bit XOR the noise bit below.
        //  - Top cymbal: the select bit on top, and 0x80 below it.
        // Slot 18 is worked after slot 14, so the high hat uses slot 18's bits from the sample
        // period before. The bits are taken whether or not rhythm mode is on.
        private void DrumPhase(ref Operator op, int slot, bool rhythm)
        {
            int noise = NoiseBit();
            if (slot == SlotHighHat)
            {
                _highHatBit2 = (op.PhaseOut >> 2) & 1;
                _highHatBit3 = (op.PhaseOut >> 3) & 1;
                _highHatBit7 = (op.PhaseOut >> 7) & 1;
                _highHatBit8 = (op.PhaseOut >> 8) & 1;
                if (rhythm)
                {
                    int select = DrumSelect();
                    op.PhaseOut = (select << 9) | ((select ^ noise) != 0 ? 0xD0 : 0x34);
                }
            }
            else if (slot == SlotSnareDrum)
            {
                if (rhythm)
                {
                    op.PhaseOut = (_highHatBit8 << 9) | ((_highHatBit8 ^ noise) << 8);
                }
            }
            else
            {
                _cymbalBit3 = (op.PhaseOut >> 3) & 1;
                _cymbalBit5 = (op.PhaseOut >> 5) & 1;
                if (rhythm)
                {
                    op.PhaseOut = (DrumSelect() << 9) | 0x80;
                }
            }
        }

        private int DrumSelect()
        {
            return (_highHatBit2 ^ _highHatBit7) | (_highHatBit3 ^ _cymbalBit5) | (_cymbalBit3 ^ _cymbalBit5);
        }

        // The noise generator's output bit.
        private int NoiseBit()
        {
            return (int)(((_noise >> 22) ^ (_noise >> 9) ^ (_noise >> 8) ^ _noise) & 1);
        }

        // One step of the noise generator.
        private void StepNoise()
        {
            _noise = ((_noise << 1) | (uint)NoiseBit()) & 0x7FFFFF;
        }

        // The envelope generator of one slot for one sample period.
        private void StepEnvelope(ref Operator op, byte r20, byte r40, byte r60, byte r80, int fnum, int block, bool noteSelect)
        {
            // Key scale number (p.11 and p.13, Table 3-2): BLOCK x 2 plus one F-number bit,
            // bit 9 (the MSB) when NOTE SEL is 1 and bit 8 when it is 0 (see the BUGS row).
            int keyScaleNumber = (block << 1) | ((fnum >> (noteSelect ? 9 : 8)) & 1);
            int rks = (r20 & 0x10) != 0 ? keyScaleNumber : keyScaleNumber >> 2;

            // Total level (p.13: 0.75 dB steps = 4 envelope steps) and key scale level
            // (p.14). The sum is what the envelope output adds to the envelope.
            int keyScaleAttenuation = KeyScaleAttenuation(fnum, block, r40 >> 6);
            int totalLevel = (r40 & 0x3F) << 2;
            int tremolo = (r20 & 0x80) != 0 ? _tremolo : 0;

            // The envelope output for this sample period uses the attenuation before this
            // period's step (not in Yamaha's documents).
            op.EnvelopeOut = op.Envelope + totalLevel + keyScaleAttenuation + tremolo;

            // A key on reaches a slot that is in release: it starts the attack and resets the
            // phase (not in Yamaha's documents).
            bool reset = op.Key != 0 && op.EnvelopeState == EnvelopeRelease;
            op.PhaseReset = reset;

            // The rate register of the state the slot is in (p.15): AR, DR, then RR in sustain
            // for a diminishing sound (EG-TYP = 0) or nothing for a continuing one, RR in release.
            int state = reset ? EnvelopeAttack : op.EnvelopeState;
            int rateRegister;
            if (state == EnvelopeAttack)
            {
                rateRegister = r60 >> 4;
            }
            else if (state == EnvelopeDecay)
            {
                rateRegister = r60 & 0x0F;
            }
            else if (state == EnvelopeSustain)
            {
                rateRegister = (r20 & 0x20) != 0 ? 0 : r80 & 0x0F;
            }
            else
            {
                rateRegister = r80 & 0x0F;
            }

            // RATE = 4R + Rks, and 0 when R = 0 (p.13); the top part stops at 15.
            int rate = (rateRegister << 2) + rks;
            int rateHigh = rate >> 2;
            if (rateHigh > 15)
            {
                rateHigh = 15;
            }
            int rateLow = rate & 0x03;

            // How big this period's step is, as a shift: 0 means no step (not in Yamaha's
            // documents; checked against Table 3-6 by the tests).
            int shift = 0;
            if (rateRegister != 0)
            {
                if (rateHigh < 12)
                {
                    if (_envelopeHalf)
                    {
                        int timed = rateHigh + _envelopeTimerShift;
                        if (timed == 12)
                        {
                            shift = 1;
                        }
                        else if (timed == 13)
                        {
                            shift = (rateLow >> 1) & 1;
                        }
                        else if (timed == 14)
                        {
                            shift = rateLow & 1;
                        }
                    }
                }
                else
                {
                    shift = (rateHigh & 0x03) + s_rateStep[rateLow, _envelopeTimerLow];
                    if ((shift & 0x04) != 0)
                    {
                        shift = 3;
                    }
                    if (shift == 0)
                    {
                        shift = _envelopeHalf ? 1 : 0;
                    }
                }
            }

            int envelope = op.Envelope;
            int increment = 0;

            // Rate 15.x attack takes no time (Table 3-6: 0.00 ms for 15.0 to 15.3).
            if (reset && rateHigh == 15)
            {
                envelope = 0;
            }
            // Once the top six bits are all 1 (93 dB down) a falling envelope goes straight to
            // the bottom (not in Yamaha's documents).
            bool off = (op.Envelope & 0x1F8) == 0x1F8;
            if (op.EnvelopeState != EnvelopeAttack && !reset && off)
            {
                envelope = EnvelopeMaximum;
            }

            switch (op.EnvelopeState)
            {
                case EnvelopeAttack:
                    if (op.Envelope == 0)
                    {
                        // Attack ends at 0 dB (p.21: "The crossover from attack to decay
                        // occurs at the 0dB point").
                        op.EnvelopeState = EnvelopeDecay;
                    }
                    else if (op.Key != 0 && shift > 0 && rateHigh != 15)
                    {
                        // The attack is exponential (p.21): each step takes off a part of
                        // what is left. ~x is -(x + 1), so this moves toward 0.
                        increment = ~op.Envelope >> (4 - shift);
                    }
                    break;
                case EnvelopeDecay:
                    // Decay ends at the sustain level (p.15; SL 15 is 93 dB, p.15).
                    if ((op.Envelope >> 4) == SustainLevel(r80))
                    {
                        op.EnvelopeState = EnvelopeSustain;
                    }
                    else if (!off && !reset && shift > 0)
                    {
                        // Decay, sustain and release are linear (p.21).
                        increment = 1 << (shift - 1);
                    }
                    break;
                default:
                    if (!off && !reset && shift > 0)
                    {
                        increment = 1 << (shift - 1);
                    }
                    break;
            }
            op.Envelope = (envelope + increment) & EnvelopeMaximum;

            if (reset)
            {
                op.EnvelopeState = EnvelopeAttack;
            }
            if (op.Key == 0)
            {
                op.EnvelopeState = EnvelopeRelease;
            }
        }

        // SL (80-95 D7-D4) in the envelope's top five bits: 3 dB steps, and all ones is
        // 93 dB (p.15), which is 31 x 3 dB.
        private static int SustainLevel(byte r80)
        {
            int level = r80 >> 4;
            return level == 0x0F ? 0x1F : level;
        }

        // The phase generator of one slot for one sample period (p.17-18 and p.21).
        private void StepPhase(ref Operator op, byte r20, int fnum, int block)
        {
            if ((r20 & 0x40) != 0)
            {
                // Vibrato (p.12): the F-number moves by up to 1/128 of itself (14 cents) or
                // 1/256 (7 cents, DEP-VIB = 0). The 8-position pattern is 0, half, full, half,
                // 0, -half, -full, -half (not in Yamaha's documents).
                int range = (fnum >> 7) & 0x07;
                if ((_vibratoPosition & 0x03) == 0)
                {
                    range = 0;
                }
                else if ((_vibratoPosition & 0x01) != 0)
                {
                    range >>= 1;
                }
                if ((_registers[RegisterRhythm] & 0x40) == 0)
                {
                    range >>= 1;
                }
                if ((_vibratoPosition & 0x04) != 0)
                {
                    range = -range;
                }
                fnum += range;
            }

            // dP = F-NUM x 2^(BLOCK - 1) x MULTI, with 2^19 to a cycle (p.17-18). In whole
            // numbers: (F-NUM shifted left BLOCK, halved), times twice MULTI, halved.
            uint increment = (uint)((((fnum << block) >> 1) * YM3812Tables.MultipleTimesTwo[r20 & 0x0F]) >> 1);

            // The operator uses the phase from before this period's step.
            op.PhaseOut = (int)(op.Phase >> 9);
            if (op.PhaseReset)
            {
                op.Phase = 0;
            }
            op.Phase = (op.Phase + increment) & 0x7FFFF;
        }

        // The counters that run once per sample period, after every slot is done (not in
        // Yamaha's documents).
        private void AdvanceCounters()
        {
            if ((_lfoCounter & 0x3F) == 0x3F)
            {
                _tremoloPosition++;
                if (_tremoloPosition == 210)
                {
                    _tremoloPosition = 0;
                }
            }
            int tremoloShift = (_registers[RegisterRhythm] & 0x80) != 0 ? 2 : 4;
            _tremolo = (_tremoloPosition < 105 ? _tremoloPosition : 210 - _tremoloPosition) >> tremoloShift;

            if ((_lfoCounter & 0x3FF) == 0x3FF)
            {
                _vibratoPosition = (_vibratoPosition + 1) & 0x07;
            }
            _lfoCounter++;

            if (_envelopeHalf)
            {
                // Only the low 13 bits of the envelope timer are read.
                uint low = _envelopeTimer & 0x1FFF;
                if (low == 0)
                {
                    _envelopeTimerShift = 0;
                }
                else
                {
                    int zeros = 0;
                    while (((low >> zeros) & 1) == 0)
                    {
                        zeros++;
                    }
                    _envelopeTimerShift = zeros + 1;
                }
                _envelopeTimerLow = (int)(_envelopeTimer & 0x03);
                _envelopeTimer++;
            }
            _envelopeHalf = !_envelopeHalf;
        }

        // Hands the sample to the mixer at the mixer's rate: the average of the chip samples in
        // each mixer sample's window. This is the host's conversion, not part of the chip.
        private void PushToMixer(int value)
        {
            ISoundMixer? mixer = SoundState.Mixer;
            if (mixer == null || _mixerSampleRate <= 0 || !SoundState.Enabled || SoundState.Muted)
            {
                return;
            }
            _resampleSum += value;
            _resampleCount++;
            // The chip makes masterClock / 72 samples a second; compare in whole numbers.
            _resampleAccumulator += (long)_mixerSampleRate * MasterClocksPerSample;
            if (_resampleAccumulator < _masterClockHz)
            {
                return;
            }
            _resampleAccumulator -= _masterClockHz;
            float sample = (float)_resampleSum / _resampleCount / 32768f;
            _resampleSum = 0;
            _resampleCount = 0;
            mixer.PushSample(this, sample);
        }

        // ── Nested types ─────────────────────────────────────────────────

        // One operator slot.
        private struct Operator
        {
            // Phase accumulator, 19 bits (2^19 to a cycle, p.18).
            public uint Phase;

            // The 10-bit phase the operator uses this sample period.
            public int PhaseOut;

            // Envelope attenuation, 9 bits of 0.1875 dB.
            public int Envelope;

            // Attack, decay, sustain or release.
            public int EnvelopeState;

            // Envelope plus total level, key scale level and tremolo for this sample period.
            public int EnvelopeOut;

            // Which sources hold the key on (bit 0: KEY-ON of the channel).
            public byte Key;

            // Set on the sample period a key on starts the attack: the phase goes back to 0.
            public bool PhaseReset;

            // The operator's output for the last sample period and the one before.
            public int Output;
            public int PreviousOutput;

            // The feedback this slot feeds itself (used when it is a modulator).
            public int FeedbackModulation;
        }
    }
}
