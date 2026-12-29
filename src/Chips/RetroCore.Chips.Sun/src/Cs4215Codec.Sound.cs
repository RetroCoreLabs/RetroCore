//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Sun
{
    // The data mode: samples and settings on the bus, the converters, and the sound for the host.
    public sealed partial class Cs4215Codec
    {
        // The two input ports of the chip that the IS bit chooses between.
        private readonly Cs4215Input _lineInput;
        private readonly Cs4215Input _microphoneInput;

        // The offset calibration after a change to data mode: how many frames it still takes.
        private int _calibration;
        private bool _overrange;
        private bool _loopbackReported;

        // What the D/A converters hold, behind the attenuators and mutes, as the host gets it.
        private float _outputLeft;
        private float _outputRight;

        private BandLimitedConverter? _outputConverter;
        private double _outputConverterHz;

        // How many samples for the mixer the time that has passed is ahead of those pushed.
        private double _samplesOwed;

        /// <summary>
        /// How often <see cref="Tick"/> is called: it only keeps the sound of the host going while the
        /// codec gets no frames.
        /// </summary>
        public const double SoundTickHz = 8000.0;

        /// <summary>
        /// The frames an offset calibration takes (page 11).
        /// </summary>
        public const int CalibrationFrames = 194;

        // The most samples that may be owed while the codec gets frames: one frame at the lowest rate
        // (8 samples at 5.5 kHz and 44.1 kHz) and one tick (6), and some room.
        private const double MostSamplesOwed = 32.0;

        // Full scale with OLB set is 2.0 Vpp and 2.8 Vpp without (page 18). The host's full scale is the
        // larger one.
        private const float LowerOutputLevel = 2.0f / 2.8f;

        // The 20 dB in front of the microphone input, which MLB takes away (pages 9, 18).
        private const float MicrophoneWithoutGain = 0.1f;

        private const byte StatusMlb = 1 << 4;
        private const byte StatusOlb = 1 << 3;
        private const byte FormatStereo = 1 << 2;
        private const byte TestEnableLoopback = 1 << 1;
        private const byte OutputHeadphone = 1 << 7;
        private const byte OutputLine = 1 << 6;
        private const byte OutputAdi = 1 << 7;
        private const byte OutputSpeaker = 1 << 6;
        private const byte InputOverrange = 1 << 5;
        private const byte InputSelectMicrophone = 1 << 4;

        // 1.5 dB for a step of the output attenuation and the input gain, 6 dB for the monitor path.
        private static readonly float[] s_attenuation = MakeSteps(64, -1.5);
        private static readonly float[] s_inputGain = MakeSteps(16, 1.5);
        private static readonly float[] s_monitor = MakeSteps(16, -6.0);

        /// <inheritdoc/>
        public SoundChipState SoundState { get; } = new SoundChipState { Stereo = true };

        /// <summary>
        /// The line input.
        /// </summary>
        public Cs4215Input LineInput => _lineInput;

        /// <summary>
        /// The microphone input. Full scale of the recording is taken as the 0.288 Vpp of the
        /// microphone input with its 20 dB amplifier on.
        /// </summary>
        public Cs4215Input MicrophoneInput => _microphoneInput;

        /// <summary>
        /// True while the offset calibration runs (the ADI bit).
        /// </summary>
        public bool Calibrating => _calibration != 0;

        /// <summary>
        /// The last sample the left D/A converter took, before the attenuator.
        /// </summary>
        public short LeftSample { get; private set; }

        /// <summary>
        /// The last sample the right D/A converter took, before the attenuator.
        /// </summary>
        public short RightSample { get; private set; }

        /// <summary>
        /// Taken by the mixer; the codec makes samples at the rate of the mixer it is registered with.
        /// </summary>
        /// <param name="hz">
        /// The mixer's rate.
        /// </param>
        public void SetSampleRate(int hz)
        {
            _outputConverter = null;
        }

        /// <summary>
        /// Not used: the codec pushes its samples to the mixer as time passes.
        /// </summary>
        /// <param name="buffer">
        /// Not used.
        /// </param>
        /// <param name="offset">
        /// Not used.
        /// </param>
        /// <param name="length">
        /// Not used.
        /// </param>
        /// <returns>
        /// 0.
        /// </returns>
        public int Render(float[] buffer, int offset, int length) => 0;

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            SoundState.RegisterWithSoundMixer(mixer);
            _outputConverter = null;
        }

        /// <summary>
        /// Keeps the sound of the host going while the codec gets no frames: silence for the time that
        /// has passed. Called at <see cref="SoundTickHz"/>.
        /// </summary>
        /// <remarks>
        /// The host runs a machine with sound at the pace of its samples, so they may not stop when the
        /// guest closes its sound device. While frames come each of them pushes its own samples and
        /// there is nothing to add here.
        /// </remarks>
        public override void Tick()
        {
            ISoundMixer? mixer = SoundState.Mixer;
            if (mixer == null)
            {
                return;
            }
            _samplesOwed += mixer.SampleRate / SoundTickHz;
            if (_samplesOwed <= MostSamplesOwed)
            {
                return;
            }
            // No frames for a while: the converters are silent, and start from silence.
            _outputConverter = null;
            while (_samplesOwed >= 1.0)
            {
                Push(mixer, 0f, 0f);
            }
        }

        // One frame in data mode (pages 21 to 24).
        private void DataModeFrame(int bitsPerFrame, ReadOnlySpan<byte> chidx, Span<byte> chidr)
        {
            if (bitsPerFrame < 64)
            {
                throw new NotSupportedException(
                    $"{Name}: a CHI frame of {bitsPerFrame} bit times; the codec needs 64 for its 8 time slots (page 21).");
            }
            Frames++;
            if ((_control[3] & TestEnableLoopback) != 0 && !_loopbackReported)
            {
                _loopbackReported = true;
                Logger.Log($"{Name}: a loopback test was asked for (ENL, page 20); not modelled, the converters work as without it.", Logger.LogLevel.Warning);
            }
            double rate = SampleRateHz();
            TakeInput(rate, out short inputLeft, out short inputRight);

            // Every register goes out before the frame's own bits replace it, as in control mode.
            if ((_control[2] & SerialXen) == 0)
            {
                DriveAudio(chidr, inputLeft, inputRight);
                PutSlot(chidr, 4, _settings[0]);
                PutSlot(chidr, 5, (byte)((_settings[1] & ~OutputAdi) | (_calibration != 0 ? OutputAdi : 0)));
                PutSlot(chidr, 6, (byte)((_settings[2] & ~InputOverrange) | (_overrange ? InputOverrange : 0)));
                PutSlot(chidr, 7, _settings[3]);
            }
            TakeAudio(chidx, out short left, out short right);
            TakeSettings(chidx);
            if (_calibration != 0)
            {
                _calibration--;
                left = 0;
                right = 0;
            }
            Convert(left, right, inputLeft, inputRight);
            PushFrame(rate);
        }

        // The rate of the converters: in slave mode with the bus clock as the master clock it is the
        // rate of the frames, which is 8 kHz for a DBRI that makes them (T5900FC, Table 25, page 31).
        private double SampleRateHz()
        {
            double rate = CrystalRate();
            return rate == 0.0 ? 8000.0 : rate;
        }

        // The A/D converters: the input the IS bit chooses, behind its gain. The other input is read too,
        // so what was recorded there does not wait and come out late after a change.
        private void TakeInput(double rate, out short left, out short right)
        {
            float line = _lineInput.NextSample(rate);
            float microphone = _microphoneInput.NextSample(rate);
            byte inputs = _settings[2];
            float level = line;
            if ((inputs & InputSelectMicrophone) != 0)
            {
                level = (_control[0] & StatusMlb) != 0 ? microphone * MicrophoneWithoutGain : microphone;
            }
            if (_calibration != 0)
            {
                // Page 11: "SDOUT data bits will be zero during this period".
                left = 0;
                right = 0;
                return;
            }
            left = Sample(level * s_inputGain[inputs & 0x0F], (inputs & InputOverrange) != 0);
            right = Sample(level * s_inputGain[_settings[3] & 0x0F], (inputs & InputOverrange) != 0);
        }

        // A level as 16 bits. A level outside the range sets OVR when it is watched for (page 23).
        private short Sample(float level, bool watch)
        {
            float scaled = level * 32768f;
            if (scaled > 32767f)
            {
                _overrange |= watch;
                return short.MaxValue;
            }
            if (scaled < -32768f)
            {
                _overrange |= watch;
                return short.MinValue;
            }
            return (short)MathF.Round(scaled);
        }

        // Time slots 1 to 4 of SDOUT (Figure 15, page 24). In mono modes the right one is zero (page 22).
        // Slots 2 and 4 are not used in the 8-bit modes; what they hold then is not stated, zero here.
        private void DriveAudio(Span<byte> chidr, short left, short right)
        {
            bool stereo = (_control[1] & FormatStereo) != 0;
            int format = _control[1] & 3;
            if (format == 0)
            {
                PutSlot(chidr, 0, (byte)(left >> 8));
                PutSlot(chidr, 1, (byte)left);
                PutSlot(chidr, 2, stereo ? (byte)(right >> 8) : (byte)0);
                PutSlot(chidr, 3, stereo ? (byte)right : (byte)0);
                return;
            }
            PutSlot(chidr, 0, _calibration != 0 ? (byte)0 : Encode(format, left));
            PutSlot(chidr, 1, 0);
            PutSlot(chidr, 2, stereo && _calibration == 0 ? Encode(format, right) : (byte)0);
            PutSlot(chidr, 3, 0);
        }

        // Time slots 1 to 4 of SDIN. A slot nobody drives gives silence, an ASSUMPTION.
        private void TakeAudio(ReadOnlySpan<byte> chidx, out short left, out short right)
        {
            left = TakeSample(chidx, 0);
            right = (_control[1] & FormatStereo) != 0 ? TakeSample(chidx, 2) : left;
        }

        private short TakeSample(ReadOnlySpan<byte> chidx, int slot)
        {
            int format = _control[1] & 3;
            if (!TryTakeSlot(chidx, slot, out byte high))
            {
                return 0;
            }
            if (format != 0)
            {
                return Decode(format, high);
            }
            return TryTakeSlot(chidx, slot + 1, out byte low) ? (short)((high << 8) | low) : (short)0;
        }

        // Time slots 5 to 8 of SDIN. During the calibration only IS counts (page 11).
        private void TakeSettings(ReadOnlySpan<byte> chidx)
        {
            for (int slot = 4; slot < 8; slot++)
            {
                if (!TryTakeSlot(chidx, slot, out byte value))
                {
                    continue;
                }
                if (_calibration == 0)
                {
                    _settings[slot - 4] = value;
                }
                else if (slot == 6)
                {
                    _settings[2] = (byte)((_settings[2] & ~InputSelectMicrophone) | (value & InputSelectMicrophone));
                }
            }
            if ((_settings[2] & InputOverrange) == 0)
            {
                _overrange = false;
            }
        }

        // The D/A converters, the monitor path, the attenuators and the mutes (pages 9, 10, 22, 23).
        private void Convert(short left, short right, short inputLeft, short inputRight)
        {
            LeftSample = left;
            RightSample = right;
            float a = left;
            float b = right;
            int monitor = _settings[3] >> 4;
            if (monitor != 15)
            {
                bool stereo = (_control[1] & FormatStereo) != 0;
                a = Math.Clamp(a + (inputLeft * s_monitor[monitor]), -32768f, 32767f);
                b = Math.Clamp(b + ((stereo ? inputRight : inputLeft) * s_monitor[monitor]), -32768f, 32767f);
            }
            // The right attenuation is "not used in mono modes" (page 23).
            int leftSteps = _settings[0] & 0x3F;
            int rightSteps = (_control[1] & FormatStereo) != 0 ? _settings[1] & 0x3F : leftSteps;
            float full = ((_control[0] & StatusOlb) != 0 ? LowerOutputLevel : 1f) / 32768f;
            a *= s_attenuation[leftSteps] * full;
            b *= s_attenuation[rightSteps] * full;

            // The host has one pair of loudspeakers for all three outputs. The built-in loudspeaker gives
            // the two sides together (page 10), so it is heard as such only when no other output is on.
            if ((_settings[0] & (OutputHeadphone | OutputLine)) != 0)
            {
                _outputLeft = a;
                _outputRight = b;
            }
            else if ((_settings[1] & OutputSpeaker) != 0)
            {
                _outputLeft = (a + b) * 0.5f;
                _outputRight = _outputLeft;
            }
            else
            {
                _outputLeft = 0f;
                _outputRight = 0f;
            }
        }

        // The samples for the mixer that this frame completes.
        private void PushFrame(double rate)
        {
            ISoundMixer? mixer = SoundState.Mixer;
            if (mixer == null)
            {
                return;
            }
            if (_outputConverter == null || _outputConverterHz != rate)
            {
                _outputConverter = new BandLimitedConverter(rate, mixer.SampleRate, 2);
                _outputConverterHz = rate;
            }
            _outputConverter.Put(0, _outputLeft);
            _outputConverter.Put(1, _outputRight);
            bool due = _outputConverter.Advance();
            while (due)
            {
                Push(mixer, _outputConverter.Output(0), _outputConverter.Output(1));
                due = _outputConverter.AdvanceOutput();
            }
        }

        private void Push(ISoundMixer mixer, float left, float right)
        {
            _samplesOwed -= 1.0;
            mixer.PushSample(this, left, right);
        }

        private static short Decode(int format, byte code) => format switch
        {
            1 => G711.FromMuLaw(code),
            2 => G711.FromALaw(code),
            _ => (short)((code - 128) << 8),
        };

        private static byte Encode(int format, short sample) => format switch
        {
            1 => G711.ToMuLaw(sample),
            2 => G711.ToALaw(sample),
            _ => (byte)((sample >> 8) + 128),
        };

        // One time slot of SDOUT, most significant bit first.
        private static void PutSlot(Span<byte> chidr, int slot, byte value)
        {
            for (int bit = 0; bit < 8; bit++)
            {
                chidr[(slot * 8) + bit] = (byte)((value >> (7 - bit)) & 1);
            }
        }

        private static float[] MakeSteps(int count, double decibels)
        {
            float[] steps = new float[count];
            for (int i = 0; i < count; i++)
            {
                steps[i] = (float)Math.Pow(10.0, i * decibels / 20.0);
            }
            return steps;
        }
    }
}
