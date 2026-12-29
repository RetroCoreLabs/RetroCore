//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The CS4215 in data mode (DS76F2, pages 9 to 11 and 18 to 24): what it sends, what its settings do and
    /// the sound the host gets.
    /// </summary>
    [TestFixture]
    public sealed class Cs4215SoundTests
    {
        private const int MixerHz = 44100;

        // Page 19: XEN clear enables the serial data output; set it is at high impedance.
        [Test]
        public void Xen_ClearSendsTheTimeSlots_AndSetKeepsThemSilent()
        {
            byte[] sdout = new byte[128];
            Array.Fill(sdout, ISunChiDevice.Undriven);
            InDataMode(0x24, 0x01, 0x17).ExchangeFrame(128, Frame(0, 0, 0, 0), sdout);
            Assert.That(sdout, Has.All.EqualTo(ISunChiDevice.Undriven));

            InDataMode(0x24, 0x01, 0x16).ExchangeFrame(128, Frame(0, 0, 0, 0), sdout);
            Assert.That(Slot(sdout, 0), Is.EqualTo(0xFF), "silence in u-law");
            Assert.That(sdout[64], Is.EqualTo(ISunChiDevice.Undriven), "after time slot 8 the line is free");
        }

        // The settings come back in time slots 5 to 8, one frame after they were sent. The SunOS driver waits
        // for HE, LE and SE to come back clear before it goes to control mode.
        [Test]
        public void TheSettings_ComeBackInTheNextFrame()
        {
            Cs4215Codec codec = InDataMode(0x24, 0x01, 0x16);
            byte[] sdout = new byte[128];
            codec.ExchangeFrame(128, Frame(0xCF, 0x4F, 0x18, 0xF8), sdout);
            codec.ExchangeFrame(128, Frame(0x3F, 0x3F, 0x18, 0xF8), sdout);
            Assert.That(new[] { Slot(sdout, 4), Slot(sdout, 5), Slot(sdout, 6), Slot(sdout, 7) },
                Is.EqualTo(new byte[] { 0xCF, 0x4F, 0x18, 0xF8 }));
            codec.ExchangeFrame(128, Frame(0x3F, 0x3F, 0x18, 0xF8), sdout);
            Assert.That(Slot(sdout, 4), Is.EqualTo(0x3F));
            Assert.That(Slot(sdout, 5), Is.EqualTo(0x3F));
        }

        // Page 11: for 194 frames after D/C goes high ADI is set, the data sent is zero, and only IS is taken.
        [Test]
        public void TheCalibration_Takes194Frames()
        {
            Cs4215Codec codec = InControlMode(0x24, 0x01, 0x16);
            codec.SetPins(dataMode: true, resetLow: false, powerDown: false);
            byte[] sdout = new byte[128];
            for (int i = 0; i < 194; i++)
            {
                codec.ExchangeFrame(128, Frame(0xCF, 0x4F, 0x18, 0xF8), sdout);
                Assert.That(Slot(sdout, 5) & 0x80, Is.EqualTo(0x80), $"ADI in frame {i}");
                Assert.That(Slot(sdout, 0), Is.Zero);
            }
            Assert.That(codec.GetSettingsRegister(5), Is.EqualTo(0x3F), "the output setting is not taken yet");
            Assert.That(codec.GetSettingsRegister(7) & 0x1F, Is.EqualTo(0x10), "IS is, and nothing else of its slot");
            codec.ExchangeFrame(128, Frame(0xCF, 0x4F, 0x18, 0xF8), sdout);
            Assert.That(Slot(sdout, 5) & 0x80, Is.Zero);
            Assert.That(codec.GetSettingsRegister(5), Is.EqualTo(0xCF));
        }

        // Page 18: the four data formats. The recording is half of full scale; u-law and A-law have no code
        // for that, and take the next larger one.
        [TestCase(0x04, 16384)]
        [TestCase(0x05, 16764)]
        [TestCase(0x06, 16896)]
        [TestCase(0x07, 16384)]
        public void TheFormats_InBothDirections(int format, int wanted)
        {
            Cs4215Codec codec = InDataMode(0x24, (byte)format, 0x16);
            codec.LineInput.AudioInput = new Steady(0.5f);
            byte[] sdout = new byte[128];
            for (int i = 0; i < 100; i++) codec.ExchangeFrame(128, Frame(0x3F, 0x3F, 0xC0, 0xF0), sdout);

            // What came in is sent back out: the converters must take the same sample.
            byte[] sdin = Frame(0x3F, 0x3F, 0xC0, 0xF0);
            sdout.AsSpan(0, 32).CopyTo(sdin);
            codec.ExchangeFrame(128, sdin, sdout);
            Assert.That(codec.LeftSample, Is.EqualTo(wanted));
            Assert.That(codec.RightSample, Is.EqualTo(codec.LeftSample));
        }

        // Page 23: 1.5 dB for a step of the input gain; a sample past full scale stops there and sets OVR when
        // it is watched for, until a 0 is written.
        [Test]
        public void TheInputGain_AndTheOverrangeBit()
        {
            Cs4215Codec codec = InDataMode(0x24, 0x04, 0x16);
            codec.LineInput.AudioInput = new Steady(0.25f);
            byte[] sdout = new byte[128];
            for (int i = 0; i < 100; i++) codec.ExchangeFrame(128, Frame(0x3F, 0x3F, 0xE4, 0xF0), sdout);
            Assert.That(Sample(sdout, 0), Is.EqualTo(8192 * Math.Pow(10, 6 / 20.0)).Within(2), "left: 4 steps are 6 dB");
            Assert.That(Sample(sdout, 2), Is.EqualTo(8192).Within(1), "right: no gain");
            Assert.That(Slot(sdout, 6) & 0x20, Is.Zero, "OVR reads 0 until something is out of range");

            for (int i = 0; i < 3; i++) codec.ExchangeFrame(128, Frame(0x3F, 0x3F, 0xEF, 0xF0), sdout);
            Assert.That(Sample(sdout, 0), Is.EqualTo(short.MaxValue));
            Assert.That(Slot(sdout, 6) & 0x20, Is.EqualTo(0x20));
            for (int i = 0; i < 2; i++) codec.ExchangeFrame(128, Frame(0x3F, 0x3F, 0xC0, 0xF0), sdout);
            Assert.That(Slot(sdout, 6) & 0x20, Is.Zero);
        }

        // Pages 9, 18, 23: IS chooses the input; MLB takes 20 dB off the microphone.
        [TestCase(0x24, 16384)]
        [TestCase(0x34, 1638)]
        public void TheMicrophone_IsTheOtherInput(int status, int wanted)
        {
            Cs4215Codec codec = InDataMode((byte)status, 0x04, 0x16);
            codec.MicrophoneInput.AudioInput = new Steady(0.5f);
            byte[] sdout = new byte[128];
            for (int i = 0; i < 100; i++) codec.ExchangeFrame(128, Frame(0x3F, 0x3F, 0xC0, 0xF0), sdout);
            Assert.That(Sample(sdout, 0), Is.Zero, "the line input has nothing plugged in");
            for (int i = 0; i < 3; i++) codec.ExchangeFrame(128, Frame(0x3F, 0x3F, 0xD0, 0xF0), sdout);
            Assert.That(Sample(sdout, 0), Is.EqualTo(wanted).Within(1));
        }

        // Pages 9, 10, 22, 23: the attenuators, the mutes, the summed loudspeaker, and OLB.
        [TestCase(0x24, 0x80, 0x00, 0.5, 0.25, TestName = "Output_Headphone")]
        [TestCase(0x24, 0x40, 0x00, 0.5, 0.25, TestName = "Output_Line")]
        [TestCase(0x24, 0x00, 0x40, 0.375, 0.375, TestName = "Output_LoudspeakerGivesBothSidesTogether")]
        [TestCase(0x24, 0x00, 0x00, 0.0, 0.0, TestName = "Output_AllMuted")]
        [TestCase(0x24, 0x44, 0x08, 0.250594, 0.0627972, TestName = "Output_FourStepsLeft_EightRight")]
        [TestCase(0x2C, 0x40, 0x00, 0.357143, 0.178571, TestName = "Output_LowerLevelWithOlb")]
        public void TheOutputs(int status, int left, int right, double wantedLeft, double wantedRight)
        {
            Cs4215Codec codec = InDataMode((byte)status, 0x04, 0x16);
            Mixer mixer = new Mixer();
            codec.RegisterWithSoundMixer(mixer);
            byte[] sdin = Frame((byte)left, (byte)right, 0xC0, 0xF0);
            Put(sdin, 0, 0x40);
            Put(sdin, 2, 0x20);
            for (int i = 0; i < 200; i++) codec.ExchangeFrame(128, sdin, new byte[128]);
            Assert.That(mixer.Left[^1], Is.EqualTo(wantedLeft).Within(0.0005));
            Assert.That(mixer.Right[^1], Is.EqualTo(wantedRight).Within(0.0005));
        }

        // Page 10, 23: the monitor path adds the input to the output, 6 dB down for a step; 15 is off.
        [Test]
        public void TheMonitorPath_AddsTheInputToTheOutput()
        {
            Cs4215Codec codec = InDataMode(0x24, 0x04, 0x16);
            Mixer mixer = new Mixer();
            codec.RegisterWithSoundMixer(mixer);
            codec.LineInput.AudioInput = new Steady(0.5f);
            for (int i = 0; i < 200; i++) codec.ExchangeFrame(128, Frame(0x40, 0x00, 0xC0, 0xF0), new byte[128]);
            Assert.That(mixer.Left[^1], Is.Zero.Within(0.0005));
            for (int i = 0; i < 200; i++) codec.ExchangeFrame(128, Frame(0x40, 0x00, 0xC0, 0x10), new byte[128]);
            Assert.That(mixer.Left[^1], Is.EqualTo(0.5 * Math.Pow(10, -6 / 20.0)).Within(0.0005));
        }

        // A tone keeps its pitch and its height on the way to the host at every rate (page 18), and the
        // steps of the low rates bring no tones of their own.
        [TestCase(0x04, 0x16, 8000.0)]
        [TestCase(0x0C, 0x26, 11025.0)]
        [TestCase(0x1C, 0x26, 22050.0)]
        [TestCase(0x2C, 0x26, 44100.0)]
        [TestCase(0x34, 0x16, 48000.0)]
        [TestCase(0x3C, 0x16, 9600.0)]
        public void ATone_KeepsItsPitchAndHeight(int format, int serial, double rate)
        {
            Cs4215Codec codec = InDataMode(0x24, (byte)format, (byte)serial);
            Assert.That(codec.TryGetClock(out _, out double hz), Is.True);
            Assert.That(hz, Is.EqualTo(rate).Within(1e-6));
            Mixer mixer = new Mixer();
            codec.RegisterWithSoundMixer(mixer);
            int frames = (int)(rate * 1.1);
            for (int i = 0; i < frames; i++)
            {
                byte[] sdin = Frame(0x40, 0x00, 0xC0, 0xF0);
                short value = (short)Math.Round(16384 * Math.Sin(2 * Math.PI * 1000 * i / rate));
                Put(sdin, 0, (byte)(value >> 8));
                Put(sdin, 1, (byte)value);
                codec.ExchangeFrame(128, sdin, new byte[128]);
            }
            Assert.That(mixer.Left.Count, Is.EqualTo(MixerHz * 1.1).Within(10), "samples for the host");
            Assert.That(Height(mixer.Left, 1000), Is.EqualTo(0.5).Within(0.002));
            if (rate - 1000 < MixerHz / 2)
            {
                Assert.That(Height(mixer.Left, rate - 1000), Is.LessThan(0.0002), "the image of the tone");
            }
        }

        // The host paces the machine on the samples, so they go on with the same number when no frames come,
        // and no sample is added while they do.
        [Test]
        public void WithoutFrames_TheHostGetsSilence_AtTheSameRate()
        {
            Cs4215Codec codec = InDataMode(0x24, 0x04, 0x16);
            Mixer mixer = new Mixer();
            codec.RegisterWithSoundMixer(mixer);
            for (int i = 0; i < 8000; i++) codec.Tick();
            Assert.That(mixer.Left.Count, Is.EqualTo(MixerHz).Within(40));
            Assert.That(mixer.Left, Has.All.Zero);

            byte[] sdin = Frame(0x40, 0x00, 0xC0, 0xF0);
            Put(sdin, 0, 0x40);
            mixer.Left.Clear();
            for (int i = 0; i < 8000; i++)
            {
                codec.ExchangeFrame(128, sdin, new byte[128]);
                codec.Tick();
            }
            Assert.That(mixer.Left.Count, Is.EqualTo(MixerHz).Within(40));
            Assert.That(mixer.Left.FindLastIndex(v => v < 0.4f), Is.LessThan(200), "no gap in the sound");
        }

        private static double Height(List<float> samples, double tone)
        {
            const int Skip = 2000;
            int count = samples.Count - Skip;
            double real = 0;
            double imaginary = 0;
            double windows = 0;
            for (int i = 0; i < count; i++)
            {
                double window = 0.5 - (0.5 * Math.Cos(2 * Math.PI * i / count));
                real += samples[Skip + i] * window * Math.Cos(2 * Math.PI * tone * i / MixerHz);
                imaginary += samples[Skip + i] * window * Math.Sin(2 * Math.PI * tone * i / MixerHz);
                windows += window;
            }
            return 2 * Math.Sqrt((real * real) + (imaginary * imaginary)) / windows;
        }

        private static Cs4215Codec InControlMode(byte status, byte format, byte serial)
        {
            Cs4215Codec codec = new Cs4215Codec();
            byte[] sdin = new byte[128];
            Put(sdin, 0, status);
            Put(sdin, 1, format);
            Put(sdin, 2, serial);
            codec.ExchangeFrame(128, sdin, new byte[128]);
            return codec;
        }

        // In data mode, with the calibration over.
        private static Cs4215Codec InDataMode(byte status, byte format, byte serial)
        {
            Cs4215Codec codec = InControlMode(status, format, serial);
            codec.SetPins(dataMode: true, resetLow: false, powerDown: false);
            for (int i = 0; i < Cs4215Codec.CalibrationFrames; i++) codec.ExchangeFrame(128, Frame(0x3F, 0x3F, 0xC0, 0xF0), new byte[128]);
            return codec;
        }

        // The settings in time slots 5 to 8; the audio is zero.
        private static byte[] Frame(byte slot5, byte slot6, byte slot7, byte slot8)
        {
            byte[] sdin = new byte[128];
            Put(sdin, 4, slot5);
            Put(sdin, 5, slot6);
            Put(sdin, 6, slot7);
            Put(sdin, 7, slot8);
            return sdin;
        }

        private static void Put(byte[] line, int slot, byte value)
        {
            for (int bit = 0; bit < 8; bit++) line[(slot * 8) + bit] = (byte)((value >> (7 - bit)) & 1);
        }

        private static byte Slot(byte[] line, int slot)
        {
            int value = 0;
            for (int bit = 0; bit < 8; bit++) value = (value << 1) | (line[(slot * 8) + bit] & 1);
            return (byte)value;
        }

        private static short Sample(byte[] line, int slot) => (short)((Slot(line, slot) << 8) | Slot(line, slot + 1));

        private sealed class Steady : IAudioInputSource
        {
            private readonly float _level;

            public Steady(float level)
            {
                _level = level;
            }

            public int SampleRate => 44100;

            public bool TryRead(out float sample)
            {
                sample = _level;
                return true;
            }
        }

        private sealed class Mixer : ISoundMixer
        {
            public List<float> Left { get; } = new List<float>();

            public List<float> Right { get; } = new List<float>();

            public int SampleRate => MixerHz;

            public void PushSample(ISoundChip chip, float sample) => PushSample(chip, sample, sample);

            public void PushSample(ISoundChip chip, float left, float right)
            {
                Left.Add(left);
                Right.Add(right);
            }

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }
    }
}
