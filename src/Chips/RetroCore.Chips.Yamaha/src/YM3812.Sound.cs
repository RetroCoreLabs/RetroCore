//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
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
    /// behaviour below follows published measurements of real chips, named where they are used:
    ///  - "OPLx decapsulated", Matthew Gambrell and Olli Niemitalo, 2008: the two ROMs of a YM3812.
    ///  - "Yamaha OPL-3 research", forums.submarine.org.uk, posts by carbon14 and opl3, 2010 to
    ///    2012: a YMF262, which plays YM3812 music unchanged.
    ///  - "YM2413 Reverse Engineering Notes", Wouter Vermaelen, 2015 to 2020: a YM2413, the small
    ///    member of the family.
    /// The manual does not describe how the envelope steps, but its attack and decay time table
    /// (Table 3-6, p.16) checks it: with the shared counter at 1 on the first sample of the note,
    /// every time of the 0 dB - 96 dB columns comes out to the sample.
    /// <para><b>One sample</b></para>
    /// One sample period is 72 master clocks (p.17), four for each slot. The slots are worked in
    /// order 1 to 18 (manual p.7: the 18 slots pass one operator cell in turn), so a channel's
    /// modulator (its first slot) is done before its carrier. For each slot: level,
    /// envelope, phase, modulation, then the operator output. The channel outputs are
    /// summed, converted to the 3-bit exponent and 10-bit mantissa the MO pin carries
    /// (p.22, Fig. 3-4), and handed to the host's mixer.
    /// <para><b>Rhythm mode</b></para>
    /// With register BD D5 set, channels 7-9 become the five drums (p.20, Table 3-9): the bass
    /// drum on slots 13 and 16, the high hat on 14, the tom tom on 15, the snare drum on 17 and
    /// the top cymbal on 18, each keyed by its own bit of register BD. The manual gives only
    /// the slots and the key bits. How the high hat, snare drum and top cymbal take their phase
    /// from slots 14 and 18 and from a noise generator follows measurements of a YM2413 and a
    /// YMF262. That the drums are heard twice as loud is what Yamaha prints for the YM2413
    /// (YM2413 Application Manual, 3-4: "the same percussion sounds are output twice").
    /// </remarks>
    public sealed partial class YM3812
    {
        // ── Slots and channels ───────────────────────────────────────────

        private readonly Operator[] _operators = new Operator[SlotCount];

        // The master clock in Hz; the sample rate is this divided by 72 (p.17).
        private readonly int _masterClockHz;

        // ── The shared counter ───────────────────────────────────────────

        // Sample periods since reset. All slots share it: its bits time the envelope steps
        // (StepSize), the tremolo steps (every 64) and the eight vibrato positions (every 1024,
        // so 6.1 Hz at 3.6 MHz; the manual, p.13, says 6.4 Hz, but 1024 was measured on both a
        // YMF262 and a YM2413).
        private uint _clock;

        // Tremolo: the position of an up and down counter, 0 to 105, which way it goes, and
        // the attenuation it gives in envelope steps (AdvanceCounters).
        private int _tremoloPosition;
        private bool _tremoloFalling;
        private int _tremolo;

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

        // ── Rhythm ───────────────────────────────────────────────────────

        // The noise generator: a 23-bit shift register, the newest bit at the bottom (StepNoise).
        private uint _noise;

        // The 10-bit phases of slots 14 and 18 as last worked; the high hat, the snare drum and
        // the top cymbal are made from them (DrumPhase).
        private int _highHatPhase;
        private int _cymbalPhase;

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

        // From this rate after key scaling on, the attack takes no time (manual p.16, Table 3-6).
        private const int InstantAttackRate = 60;

        // Where in each half of the cycle the top cymbal reads the wave. A choice: see DrumPhase.
        private const int CymbalPhasePlace = 0x080;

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

        // When a rate moves the envelope (Application Manual p.16, Table 3-6, and the step
        // patterns measured on real parts of the family; see StepSize). One byte for each of
        // the two low bits of the rate; bit n of the byte says whether place n of the pattern
        // steps.
        //  - Rates 4 to 47: eight places, 0 1 0 1 0 1 0 1, 0 1 0 1 1 1 0 1, 0 1 1 1 0 1 1 1 and
        //    0 1 1 1 1 1 1 1: 4, 5, 6 or 7 steps in 8 ("YM2413 Reverse Engineering Notes",
        //    Wouter Vermaelen, 2016-02-10, measured; carbon14 measured the same step lengths
        //    on a YMF262, forums.submarine.org.uk, "Envelopes", 2012-05-21).
        //  - Rates 48 and up: four places of two sample periods each, 0 0 0 0, 1 0 0 0, 1 0 1 0
        //    and 1 1 1 0. Yamaha prints no pattern for these. Of the patterns with one place
        //    for 1, 2, 4 or 8 sample periods, only two-period places give every attack and
        //    decay time of Table 3-6 for rates 48 to 59 when all start on the same count.
        private static ReadOnlySpan<byte> SlowStepPattern => new byte[] { 0xAA, 0xBA, 0xEE, 0xFE };

        private static ReadOnlySpan<byte> FastStepPattern => new byte[] { 0x00, 0x01, 0x05, 0x07 };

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
                op.Key = 0;
                op.Output = 0;
                op.PreviousOutput = 0;
            }
            _clock = 0;
            _tremoloPosition = 0;
            _tremoloFalling = false;
            _tremolo = 0;
            // Any value but 0 would do: a register of all zeros makes zeros for ever. What the
            // real part starts with is not known.
            _noise = 1;
            _highHatPhase = 0;
            _cymbalPhase = 0;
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
                // The drums, each heard twice (see the class remarks): the bass drum is its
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

        // One slot's turn in the operator cell: level, envelope, phase, modulation, operator.
        private void ProcessSlot(int slot, bool noteSelect, bool waveSelectEnable, bool rhythm)
        {
            ref Operator op = ref _operators[slot];
            int offset = s_slotOffset[slot];
            int channel = YM3812Tables.SlotToChannel[slot];
            byte r20 = _registers[0x20 + offset];
            byte r40 = _registers[0x40 + offset];
            int octave = _registers[0xB0 + channel];
            int fnum = ((octave & 0x03) << 8) | _registers[0xA0 + channel];
            int block = (octave >> 2) & 0x07;

            // The level the operator gets: the envelope, total level (0.75 dB = 4 steps a unit,
            // manual p.13), key scale level (p.14) and tremolo (p.13), added as attenuations
            // ("The effects of total level, level key scaling, and amplitude modulation are
            // added", p.21). The sum stops at the bottom of the range (measured on the YM2413:
            // the total attenuation never passes its maximum; Vermaelen, 2016-07-16).
            // A new envelope level reaches the operator one sample period after the envelope
            // generator made it. That puts the envelope's steps 1 sample past a multiple of 8
            // after the tremolo's steps, as measured on a YMF262 (carbon14, "Envelopes",
            // 2012-06-13).
            int level = op.Envelope + ((r40 & 0x3F) << 2) + KeyScaleAttenuation(fnum, block, r40 >> 6);
            if ((r20 & 0x80) != 0)
            {
                level += _tremolo;
            }
            if (level > EnvelopeMaximum)
            {
                level = EnvelopeMaximum;
            }
            StepEnvelope(ref op, r20, _registers[0x60 + offset], _registers[0x80 + offset], fnum, block, noteSelect);

            // The phase counter's top ten bits address the wave (manual p.17-18: 2^19 to a
            // cycle, 2^10 places in the sine). The counter moves on after it is used, so the
            // first sample of a note is at phase 0.
            int phase = (int)(op.Phase >> 9);
            StepPhase(ref op, r20, fnum, block);

            if (slot >= SlotHighHat)
            {
                phase = DrumPhase(slot, phase, rhythm);
            }
            op.PhaseOut = phase;

            // What is added to the phase (manual p.19).
            int connection = _registers[0xC0 + channel];
            int modulation = 0;
            if (rhythm && slot >= SlotHighHat && slot != SlotBassDrumCarrier)
            {
                // A drum made from one slot takes none: it is made from the phase and noise
                // generators alone (p.28).
                modulation = 0;
            }
            else if (slot == YM3812Tables.ChannelFirstSlot[channel])
            {
                // First slot: feedback. The slot's last two outputs are added and shifted down
                // together by the FB setting, so both are kept whole whatever FB is (measured
                // on a YMF262: carbon14, "FM Synthesis", 2011-07-06 and 2011-08-09). Two full
                // outputs are 8168; shifted down 2 for FB = 7 that is two cycles of 1024 = 4 pi,
                // and each FB step below halves it, down to pi/16 (p.19, Table 3-8).
                int feedback = (connection >> 1) & 0x07;
                if (feedback != 0)
                {
                    modulation = (op.Output + op.PreviousOutput) >> (9 - feedback);
                }
            }
            else if ((connection & 0x01) == 0)
            {
                // Second slot in the FM connection: the first slot's output of this same sample
                // period, added to the phase as it is (measured on a YMF262: carbon14,
                // "FM Synthesis", 2011-06-14 and 2011-06-22). The first slot went through the
                // operator three turns ago.
                modulation = _operators[slot - 3].Output;
            }

            int waveform = waveSelectEnable ? _registers[0xE0 + offset] & 0x03 : 0;
            op.PreviousOutput = op.Output;
            op.Output = OperatorOutput(phase + modulation, waveform, level);
        }

        // The phase a slot of the rhythm section hands to the operator. Yamaha says only that
        // the drums combine the phases of channels 8 and 9 with white noise (manual p.28).
        //  - In and out of rhythm mode the phases of slots 14 and 18 are kept as they pass,
        //    each until its slot comes round again. Slot 14 is worked before slot 18, so the
        //    high hat meets slot 18's phase of the sample period before.
        //  - High hat: 034 or 0D0 in the first half of the cycle, 2D0 or 234 in the second. The
        //    select signal picks the half and the noise picks which of the two (measured on a
        //    YMF262: carbon14, "Rhythm mode", 2012-08-01; and on a YM2413: Vermaelen, "YM2413
        //    Rhythm mode").
        //  - Snare drum: bit 8 of slot 14's phase picks the half of the cycle; the noise turns
        //    the wave between nothing and its peak (YM2413, the same article).
        //  - Top cymbal: one place in the first half of the cycle or the same place in the
        //    second, by the select signal. CHOICE: the place is 080 (3 dB below the peak). No
        //    Yamaha document gives it, and on the YM2413 it was measured to be the peak (100).
        //  - Tom tom and bass drum: the slot's own phase.
        private int DrumPhase(int slot, int phase, bool rhythm)
        {
            if (slot == SlotHighHat)
            {
                _highHatPhase = phase;
                if (!rhythm)
                {
                    return phase;
                }
                if (DrumSelect() == 0)
                {
                    return NoiseBit() == 0 ? 0x034 : 0x0D0;
                }
                return NoiseBit() == 0 ? 0x2D0 : 0x234;
            }
            if (slot == SlotTopCymbal)
            {
                _cymbalPhase = phase;
                return rhythm ? (DrumSelect() << 9) | CymbalPhasePlace : phase;
            }
            if (slot == SlotSnareDrum && rhythm)
            {
                int half = (_highHatPhase >> 8) & 1;
                return (half << 9) | ((half ^ NoiseBit()) << 8);
            }
            return phase;
        }

        // The signal the high hat and the top cymbal share: 1 when bits 7 and 2 of slot 14's
        // phase differ, or bit 3 of slot 14 and bit 5 of slot 18 differ, or bits 3 and 5 of slot
        // 18 differ. Found by Vermaelen ("YM2413 Rhythm mode") by trying every function of these
        // five bits against recordings of a YM2413. His recordings fit sixteen of them equally
        // well, as they cannot show where the phases start; this is the one that gives 0 for
        // two phases of 0.
        private int DrumSelect()
        {
            int differs = (_highHatPhase >> 7) ^ (_highHatPhase >> 2);
            differs |= (_highHatPhase >> 3) ^ (_cymbalPhase >> 5);
            differs |= (_cymbalPhase >> 3) ^ (_cymbalPhase >> 5);
            return differs & 1;
        }

        // The noise generator's newest bit.
        private int NoiseBit()
        {
            return (int)(_noise & 1);
        }

        // One step of the noise generator: a 23-bit shift register whose next bit is the
        // exclusive OR of its 9th and 23rd last bits (x^23 + x^9 + 1), stepped after every slot.
        // Measured on a YM2413 (Vermaelen, "YM2413 Rhythm mode", update of 2020-01-02): the high
        // hat and the snare drum, three slots apart, hear the same sequence three steps apart.
        // A drum hears every 18th bit, and those follow x^23 + x^9 + x^8 + x + 1, the sequence
        // that was also read out of a YMF262 (forums.submarine.org.uk, "Rhythm mode", 2012).
        private void StepNoise()
        {
            uint next = ((_noise >> 22) ^ (_noise >> 8)) & 1;
            _noise = ((_noise << 1) | next) & 0x7FFFFF;
        }

        // The envelope generator of one slot for one sample period (manual p.13 Fig. 3-1, p.16
        // Table 3-6 and p.21).
        //  - Key on starts the attack from the level the envelope is at, and the phase from 0.
        //  - The attack ends at level 0, the decay at the sustain level. The sample period that
        //    finds the end reached only changes the state, so the level stands still for one
        //    period there (measured on a YMF262: at least two samples at the peak and at least
        //    two at the sustain level; carbon14, "Envelopes", 2012-07-03).
        //  - From the sustain level on, a continuing sound (EG-TYP 1) stands still and a
        //    diminishing one falls at the release rate. EG-TYP is looked at all the time, so
        //    clearing it in a held note lets the note fall (same thread, 2012-07-11).
        //  - Key off goes to the release from any state.
        //  - CHOICE: key on and key off use their new rate in the sample period they are seen in.
        //    No document says whether the first step waits one period more.
        private void StepEnvelope(ref Operator op, byte r20, byte r60, byte r80, int fnum, int block, bool noteSelect)
        {
            int rate;
            if (op.Key == 0)
            {
                op.EnvelopeState = EnvelopeRelease;
                if (op.Envelope == EnvelopeMaximum)
                {
                    return;
                }
                rate = r80 & 0x0F;
            }
            else
            {
                switch (op.EnvelopeState)
                {
                    case EnvelopeRelease:
                        op.EnvelopeState = EnvelopeAttack;
                        op.Phase = 0;
                        if (ScaledRate(r60 >> 4, r20, fnum, block, noteSelect) >= InstantAttackRate)
                        {
                            // "0.00 ms" in Table 3-6: the note starts at its peak.
                            op.Envelope = 0;
                            return;
                        }
                        rate = r60 >> 4;
                        break;

                    case EnvelopeAttack:
                        if (op.Envelope == 0)
                        {
                            op.EnvelopeState = EnvelopeDecay;
                            return;
                        }
                        rate = r60 >> 4;
                        break;

                    case EnvelopeDecay:
                        // Only the top five bits are compared, and for equality: a fast decay
                        // cannot jump over the level, and a level set above the envelope while
                        // it falls is not met (measured on the YM2413: Vermaelen, "envelope",
                        // 2015-12-31, experiments b2 and b3). CHOICE: a note on the YMF262
                        // ("Envelopes", 2012) says a changed level is met or exceeded instead;
                        // the two differ only when 80-95 is written during the decay.
                        if ((op.Envelope >> 4) == SustainLevel(r80))
                        {
                            op.EnvelopeState = EnvelopeSustain;
                            return;
                        }
                        rate = r60 & 0x0F;
                        break;

                    default:
                        if ((r20 & 0x20) != 0)
                        {
                            return;
                        }
                        rate = r80 & 0x0F;
                        break;
                }
            }

            int scaled = ScaledRate(rate, r20, fnum, block, noteSelect);
            int step = StepSize(scaled);
            if (step == 0)
            {
                return;
            }
            if (op.EnvelopeState != EnvelopeAttack)
            {
                // A straight line in dB (p.21), down to the last step (the release of a YM2413
                // ends at the last step too: Vermaelen, 2017-01-26, section 2.9).
                op.Envelope = Math.Min(op.Envelope + step, EnvelopeMaximum);
            }
            else if (scaled < InstantAttackRate)
            {
                // The attack takes away an eighth (a quarter and a half for the double and the
                // fourfold step) of the level, and one more, so it slows down towards the peak:
                // "exponential" (p.21). Measured on a YMF262 (opl3 and carbon14, "Envelopes",
                // 2012-01-16, 2012-03-19 and 2012-06-13); from 511 it takes 35 steps, or 19
                // double ones, which is Table 3-6.
                op.Envelope -= ((op.Envelope * step) >> 3) + 1;
            }
            // An attack already under way stands still when its rate becomes 60 or more: only
            // key on looks for the attack that takes no time (measured on the YM2413: Vermaelen,
            // 2017-01-26, section 2.8).
        }

        // The rate after key scaling: 4 x R + Rks, at most 63, and 0 when R is 0 (manual p.12
        // and Table 3-2). Rks is the key scaling number N, or a quarter of it when KSR is 0. N is
        // twice the block plus the F-number's second bit, or its first bit when NOTE SEL is 1
        // (p.11).
        private static int ScaledRate(int rate, byte r20, int fnum, int block, bool noteSelect)
        {
            if (rate == 0)
            {
                return 0;
            }
            int scaling = (block << 1) | ((fnum >> (noteSelect ? 9 : 8)) & 1);
            if ((r20 & 0x10) == 0)
            {
                scaling >>= 2;
            }
            return Math.Min((rate << 2) + scaling, 63);
        }

        // How far a rate moves the envelope in this sample period: 0, 1, 2 or 4 steps of
        // 0.1875 dB. All slots share one free-running counter, so the first step after a key on
        // comes sooner or later with the count (measured: Vermaelen, 2016-02-10; carbon14,
        // "Envelopes", 2012-07-03).
        //  - The top four bits of the rate say which bit of the counter has to roll over: every
        //    2048 sample periods for rates 4 to 7, half of that for each four rates above, and
        //    every 2 for rates 44 to 47.
        //  - The next three counter bits pick a place in the pattern of the two low rate bits.
        //  - Rates 48 to 51 step on every even count and where the fast pattern has a 1. Rates 52
        //    to 55 step every period by 1, and by 2 where it has a 1; 56 to 59 twice that; 60 to
        //    63 are all 4 (Table 3-6: the same time for all four).
        private int StepSize(int rate)
        {
            int group = rate >> 2;
            if (group < 12)
            {
                int shift = 12 - group;
                if (group == 0 || (_clock & ((1u << shift) - 1)) != 0)
                {
                    return 0;
                }
                return (SlowStepPattern[rate & 3] >> (int)((_clock >> shift) & 7)) & 1;
            }
            if (group == 15)
            {
                return 4;
            }
            int more = (FastStepPattern[rate & 3] >> (int)((_clock >> 1) & 3)) & 1;
            if (group == 12)
            {
                return more | (int)(~_clock & 1);
            }
            return (group - 12) << more;
        }

        // The sustain level (80-95 D7-D4) as the top five bits of the envelope: 3 dB = 16
        // envelope steps a unit, and 93 dB when all four bits are 1 (manual p.15).
        private static int SustainLevel(byte r80)
        {
            int level = r80 >> 4;
            return level == 15 ? 31 : level;
        }

        // The phase generator: dP = F-NUM x 2^(BLOCK-1) x MULTI, added up in 19 bits (manual
        // p.17-18).
        //  - Bits are lost in two places: block 0 drops the F-number's lowest bit before the
        //    multiplication, and MULTI 0 (one half) drops the lowest bit after it (seen on a
        //    YMF262: opl3, "Phase Generator", forums.submarine.org.uk, 2011). The table holds
        //    twice the multiple, which is the last shift.
        //  - Vibrato (20-35 D6) adds to the F-number or takes away from it. The change is the
        //    F-number's own top bits: the top three at the far ends of the swing and the top two
        //    half way with the 14 cent depth, one bit fewer with the 7 cent depth (BD D6, p.20).
        //    Eight positions of 1024 sample periods: none, half, far, half, and the same below.
        //    Measured on a YMF262 (carbon14, "Phase Generator", 2011-10-03) and on a YM2413
        //    (Vermaelen, 2015-12-01).
        private void StepPhase(ref Operator op, byte r20, int fnum, int block)
        {
            if ((r20 & 0x40) != 0)
            {
                int position = (int)(_clock >> 10) & 7;
                if ((position & 3) != 0)
                {
                    int shift = (position & 1) != 0 ? 8 : 7;
                    if ((_registers[RegisterRhythm] & 0x40) == 0)
                    {
                        shift++;
                    }
                    int change = fnum >> shift;
                    fnum += (position & 4) != 0 ? -change : change;
                }
            }
            uint increment = (uint)(((fnum << block) >> 1) * YM3812Tables.MultipleTimesTwo[r20 & 0x0F]) >> 1;
            op.Phase = (op.Phase + increment) & 0x7FFFF;
        }

        // The end of a sample period: the counter that the envelopes, the vibrato and the tremolo
        // share moves on, and the tremolo level for the next period is worked out. That the
        // tremolo runs in step with the envelopes was measured on a YMF262 (carbon14,
        // "Envelopes", 2012-06-13).
        //  - Tremolo position: up from 0 to 105 and down again, one step every 64 sample periods,
        //    so 210 steps or 13440 sample periods a cycle: 3.7 Hz at 3.6 MHz (manual p.13).
        //  - Level: the position without its two low bits, 0 to 26 envelope steps = 4.9 dB (4.8 dB,
        //    p.20), or a quarter of that, 0 to 6 = 1.1 dB (1 dB), while BD D7 is 0. That gives 0 for
        //    7 steps, 26 for 3 and the others for 4, as measured (opl3, "AM LFO - Tremolo",
        //    2011-09-14, on a YMF262; Vermaelen, 2015-11-28, on a YM2413).
        private void AdvanceCounters()
        {
            _clock++;
            if ((_clock & 63) == 0)
            {
                _tremoloPosition += _tremoloFalling ? -1 : 1;
                if (_tremoloPosition == 105)
                {
                    _tremoloFalling = true;
                }
                else if (_tremoloPosition == 0)
                {
                    _tremoloFalling = false;
                }
            }
            _tremolo = _tremoloPosition >> ((_registers[RegisterRhythm] & 0x80) != 0 ? 2 : 4);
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

            // Which sources hold the key on (bit 0: KEY-ON of the channel).
            public byte Key;

            // The operator's output for the last sample period and the one before. A first slot
            // feeds on the sum of the two.
            public int Output;
            public int PreviousOutput;
        }
    }
}
