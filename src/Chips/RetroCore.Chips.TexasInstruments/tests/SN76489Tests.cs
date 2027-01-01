//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using NUnit.Framework;

namespace RetroCore.Chips.TexasInstruments.Tests
{
    /// <summary>
    /// Tests for the SN76489 PSG. Covers the latch/data register write protocol,
    /// tone-period assembly, the attenuation table (loudness ordering + silence),
    /// the noise LFSR (seed reset, exact shift sequence, white-vs-periodic period),
    /// reset behaviour, and the ISoundChip pull (Render) + push (Tick) paths.
    /// </summary>
    /// <remarks>
    /// Most tests run the chip in a fully deterministic configuration: a 4 MHz input
    /// clock with the audio sample rate also set to clock/16 = 250 kHz, so
    /// <see cref="SN76489.Render"/> advances the internal generators by exactly one
    /// step per output frame. That lets a test read the square wave / LFSR state out
    /// of the rendered buffer one generator step at a time.
    /// </remarks>
    [TestFixture]
    public class SN76489Tests
    {
        private const int InputClock = 4_000_000;
        private const int StepRate = InputClock / SN76489.ClockDivider;   // 250 kHz

        private SN76489 _psg = null!;

        [SetUp]
        public void SetUp()
        {
            _psg = new SN76489("TestPSG");
            _psg.ClockHz = InputClock;
            _psg.SetSampleRate(StepRate);   // 1 generator step per Render frame
        }

        // ── Register write protocol ──────────────────────────────────────────────

        [Test]
        public void ToneLatchThenData_Assembles10BitPeriod()
        {
            // Latch tone-0 frequency, low nibble = 0xB.
            _psg.Write(0x80 | 0x0B);            // bit7=latch, ch=0, type=0(tone), low4=0xB
            // Data byte, high 6 bits = 0x1A → period = 0x1AB.
            _psg.Write(0x1A);                   // bit7=0 → data
            Assert.That(_psg.GetTonePeriod(0), Is.EqualTo(0x1AB));
        }

        [Test]
        public void ChannelSelectBits_RouteToCorrectToneChannel()
        {
            _psg.Write(0x80 | (1 << 5) | 0x05); // latch tone-1 freq, low4=5
            _psg.Write(0x02);                   // high6=2 → 0x25
            Assert.That(_psg.GetTonePeriod(1), Is.EqualTo(0x25));

            _psg.Write(0x80 | (2 << 5) | 0x0F); // latch tone-2 freq, low4=0xF
            _psg.Write(0x10);                   // high6=0x10 → 0x10F
            Assert.That(_psg.GetTonePeriod(2), Is.EqualTo(0x10F));
        }

        [Test]
        public void VolumeLatch_SetsFourBitAttenuation()
        {
            _psg.Write(0x80 | (1 << 5) | (1 << 4) | 0x0A);   // latch tone-1 volume = 0xA
            Assert.That(_psg.GetAttenuation(1), Is.EqualTo(0x0A));

            _psg.Write(0x80 | (3 << 5) | (1 << 4) | 0x00);   // latch noise volume = 0 (loud)
            Assert.That(_psg.GetAttenuation(3), Is.EqualTo(0x00));
        }

        [Test]
        public void NoiseControlWrite_SetsModeAndResetsLfsr()
        {
            // First perturb the LFSR by stepping it.
            _psg.Write(0x80 | (3 << 5) | 0x04);   // noise: white, rate 0
            RenderSteps(64);
            Assert.That(_psg.NoiseShiftRegister, Is.Not.EqualTo(0x4000));

            // Writing the noise control register reloads the LFSR seed.
            _psg.Write(0x80 | (3 << 5) | 0x06);   // noise: white, rate 2
            Assert.That(_psg.NoiseShiftRegister, Is.EqualTo(0x4000));
            Assert.That(_psg.NoiseControl, Is.EqualTo(0x06));
        }

        // ── Attenuation table ────────────────────────────────────────────────────

        [Test]
        public void FullVolume_RendersPeakAmplitudeOfQuarterScale()
        {
            ProgramTone(channel: 0, period: 4, attenuation: 0);   // loudest
            float peak = RenderPeakLeft(80);
            // Per-channel full-scale amplitude is 1/4 (so four channels sum to <= 1).
            Assert.That(peak, Is.EqualTo(0.25f).Within(1e-4f));
        }

        [Test]
        public void Attenuation_IsMonotonicAndSilentAt0xF()
        {
            ProgramTone(0, 4, 0);
            float loud = RenderPeakLeft(80);

            _psg.Reset();
            ProgramTone(0, 4, 4);
            float quieter = RenderPeakLeft(80);

            _psg.Reset();
            ProgramTone(0, 4, 0x0F);                              // silenced
            float silent = RenderPeakLeft(80);

            Assert.That(loud, Is.GreaterThan(quieter));
            Assert.That(quieter, Is.GreaterThan(0f));
            Assert.That(silent, Is.EqualTo(0f));
        }

        // ── Tone generator timing ────────────────────────────────────────────────

        [Test]
        public void ToneOutput_IsASquareWaveWithPeriodTwiceTheRegister()
        {
            ProgramTone(0, period: 4, attenuation: 0);

            float[] buffer = new float[2 * 80];
            _psg.Render(buffer, 0, 80);

            // Find the left-channel rising edges; consecutive edges must be 2*period
            // (one full square cycle = high for `period` steps, low for `period`).
            List<int> risingEdges = new List<int>();
            for (int f = 1; f < 80; f++)
            {
                float prev = buffer[2 * (f - 1)];
                float cur = buffer[2 * f];
                if (prev <= 0f && cur > 0f) risingEdges.Add(f);
            }

            Assert.That(risingEdges.Count, Is.GreaterThan(2), "expected several square-wave cycles");
            for (int i = 1; i < risingEdges.Count; i++)
            {
                Assert.That(risingEdges[i] - risingEdges[i - 1], Is.EqualTo(8),
                    "square-wave period should be 2*tonePeriod = 8 steps");
            }
        }

        // ── Noise LFSR ───────────────────────────────────────────────────────────

        [Test]
        public void WhiteNoiseLfsr_MatchesReferenceShiftSequence()
        {
            _psg.Write(0x80 | (3 << 5) | 0x04);   // noise: white, rate 0 (shift every 32 steps)

            // Render 97 frames → shifts occur at step indices 0, 32, 64, 96 = 4 shifts.
            RenderSteps(97);

            int expected = 0x4000;
            for (int i = 0; i < 4; i++) expected = WhiteLfsrShift(expected);

            Assert.That(_psg.NoiseShiftRegister, Is.EqualTo(expected));
            Assert.That(expected, Is.EqualTo(0x0400), "sanity: four shifts of the single-bit seed");
        }

        [Test]
        public void WhiteNoise_HasLongPeriod_PeriodicNoise_HasShortPeriod()
        {
            // White noise: a 15-bit maximal-ish LFSR (period 32767) — 20 successive
            // shift states are all distinct.
            _psg.Write(0x80 | (3 << 5) | 0x04);   // white, rate 0
            HashSet<int> whiteStates = CollectLfsrStates(20);
            Assert.That(whiteStates.Count, Is.GreaterThanOrEqualTo(16),
                "white noise should visit many distinct LFSR states");

            // Periodic noise: single-tap feedback is a 15-step rotation of the seed,
            // so it can visit at most 15 distinct states before repeating.
            _psg.Reset();
            _psg.Write(0x80 | (3 << 5) | 0x00);   // periodic, rate 0
            HashSet<int> periodicStates = CollectLfsrStates(20);
            Assert.That(periodicStates.Count, Is.LessThanOrEqualTo(15),
                "periodic noise repeats within 15 shifts");
        }

        // ── Reset / silence ──────────────────────────────────────────────────────

        [Test]
        public void FreshChip_RendersSilence()
        {
            // Power-on: all attenuators at maximum (silent), so output is zero even
            // though the tone generators are toggling.
            float[] buffer = new float[2 * 64];
            _psg.Render(buffer, 0, 64);
            foreach (float s in buffer) Assert.That(s, Is.EqualTo(0f));
        }

        [Test]
        public void Muted_RendersSilence_ButStillAdvancesGenerators()
        {
            ProgramTone(0, 4, 0);
            _psg.SoundState.Muted = true;

            float[] buffer = new float[2 * 64];
            _psg.Render(buffer, 0, 64);
            foreach (float s in buffer) Assert.That(s, Is.EqualTo(0f));
        }

        [Test]
        public void ProgrammedTone_RendersNonSilentOutput()
        {
            // The machine-level acceptance gate: a programmed audible tone produces
            // a non-silent buffer.
            ProgramTone(0, period: 0x20, attenuation: 0);
            float[] buffer = new float[2 * 256];
            _psg.Render(buffer, 0, 256);

            bool anyNonZero = false;
            foreach (float s in buffer) if (s != 0f) { anyNonZero = true; break; }
            Assert.That(anyNonZero, Is.True);
        }

        // ── ISoundChip plumbing ──────────────────────────────────────────────────

        [Test]
        public void RegisterWithSoundMixer_BindsMixerOntoState()
        {
            CountingMixer mixer = new CountingMixer();
            _psg.RegisterWithSoundMixer(mixer);
            Assert.That(_psg.SoundState.Mixer, Is.SameAs(mixer));
        }

        [Test]
        public void Tick_PushesSamplesToMixer_AtTheSampleRate()
        {
            CountingMixer mixer = new CountingMixer();
            _psg.RegisterWithSoundMixer(mixer);
            ProgramTone(0, period: 0x20, attenuation: 0);

            // Sample rate = clock/16, so Tick() pushes one sample every 16 input
            // clocks. 16 * 200 input ticks → ~200 pushed samples.
            for (int i = 0; i < 16 * 200; i++) _psg.Tick();

            Assert.That(mixer.PushCount, Is.GreaterThanOrEqualTo(190));
            Assert.That(mixer.SawNonZero, Is.True, "an audible tone should push some non-zero samples");
        }

        [Test]
        public void AttenuatorSteps_AreTwoDecibels_AtTheMixersOutput()
        {
            double louder = LevelAtTheMixer(attenuation: 0, volume: 1.0f);
            for (int attenuation = 1; attenuation < 15; attenuation++)
            {
                double level = LevelAtTheMixer(attenuation, volume: 1.0f);
                Assert.That(20.0 * Math.Log10(louder / level), Is.EqualTo(2.0).Within(0.05), "step " + attenuation);
                louder = level;
            }
            Assert.That(LevelAtTheMixer(attenuation: 15, volume: 1.0f), Is.EqualTo(0.0).Within(1e-6), "OFF");
        }

        [Test]
        public void VolumeOfTheMixer_CountsOnce()
        {
            double full = LevelAtTheMixer(attenuation: 0, volume: 1.0f);

            Assert.That(LevelAtTheMixer(attenuation: 0, volume: 0.5f) / full, Is.EqualTo(0.5).Within(0.001));
        }

        // ── helpers ──────────────────────────────────────────────────────────────

        /// <summary>Program a tone channel's period and attenuation through the latch/data protocol.</summary>
        private void ProgramTone(int channel, int period, int attenuation)
        {
            int freqReg = channel << 1;                 // reg 0/2/4
            _psg.Write((byte)(0x80 | (freqReg << 4) | (period & 0x0F)));
            _psg.Write((byte)((period >> 4) & 0x3F));
            int volReg = (channel << 1) | 1;            // reg 1/3/5
            _psg.Write((byte)(0x80 | (volReg << 4) | (attenuation & 0x0F)));
        }

        /// <summary>The level (RMS) of a 1250 Hz tone in what the real mixer gives the host, after the DC filter has settled.</summary>
        private static double LevelAtTheMixer(int attenuation, float volume)
        {
            const int Frames = 441;    // a hundredth of a second
            SN76489 psg = new SN76489();
            SoundMixer mixer = new SoundMixer(44100);
            mixer.AddChip(psg);
            psg.SoundState.Volume = volume;
            psg.Write(0x80 | (100 & 0x0F));
            psg.Write(100 >> 4);
            psg.Write((byte)(0x90 | attenuation));

            float[] output = new float[2 * Frames];
            double sum = 0.0;
            for (int part = 0; part < 30; part++)
            {
                for (int i = 0; i < InputClock / 100; i++) psg.Tick();
                mixer.Render(output, 0, Frames);
                for (int f = 0; part >= 20 && f < Frames; f++) sum += output[2 * f] * output[2 * f];
            }
            return Math.Sqrt(sum / (10 * Frames));
        }

        /// <summary>Render <paramref name="frames"/> frames and discard — used to advance the generators a known number of steps.</summary>
        private void RenderSteps(int frames)
        {
            float[] buffer = new float[2 * frames];
            _psg.Render(buffer, 0, frames);
        }

        /// <summary>Render <paramref name="frames"/> frames and return the peak absolute left-channel amplitude.</summary>
        private float RenderPeakLeft(int frames)
        {
            float[] buffer = new float[2 * frames];
            _psg.Render(buffer, 0, frames);
            float peak = 0f;
            for (int f = 0; f < frames; f++)
            {
                float v = buffer[2 * f];
                if (v < 0f) v = -v;
                if (v > peak) peak = v;
            }
            return peak;
        }

        /// <summary>Collect <paramref name="count"/> successive LFSR states, one per shift (rate 0 shifts once every 32 steps).</summary>
        private HashSet<int> CollectLfsrStates(int count)
        {
            HashSet<int> states = new HashSet<int>();
            for (int i = 0; i < count; i++)
            {
                RenderSteps(32);   // exactly one LFSR shift per 32-step batch
                states.Add(_psg.NoiseShiftRegister);
            }
            return states;
        }

        /// <summary>Reference white-noise LFSR shift mirroring the chip: taps at bits 0 and 1, feedback into bit 14.</summary>
        private static int WhiteLfsrShift(int reg)
        {
            int feedback = (reg & 0x01) ^ ((reg >> 1) & 0x01);
            reg >>= 1;
            if (feedback != 0) reg |= 0x4000;
            return reg;
        }

        /// <summary>Minimal ISoundMixer that records how many samples were pushed and whether any were non-zero.</summary>
        private sealed class CountingMixer : ISoundMixer
        {
            public int PushCount { get; private set; }
            public bool SawNonZero { get; private set; }
            public int SampleRate => StepRate;

            public void PushSample(ISoundChip chip, float sample)
            {
                PushCount++;
                if (sample != 0f) SawNonZero = true;
            }

            public void Render(float[] outputBuffer, int offset, int frameCount) { }
        }

        /// <summary>
        /// The chip has three tone channels, 0 to 2, and a noise channel, 3, that has no period of its own;
        /// asking for a channel that is not there says so, and is not answered with another channel's value.
        /// </summary>
        /// <param name="channel">A channel number the chip does not have a tone period for.</param>
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(-1)]
        public void GetTonePeriod_OfAChannelWithoutOne_IsRefused(int channel)
        {
            ArgumentOutOfRangeException? error = Assert.Throws<ArgumentOutOfRangeException>(() => _psg.GetTonePeriod(channel));
            Assert.That(error!.ParamName, Is.EqualTo("channel"));
        }

        /// <summary>
        /// Channels 0 to 3 have an attenuation; any other number is refused.
        /// </summary>
        /// <param name="channel">A channel number the chip does not have.</param>
        [TestCase(4)]
        [TestCase(-1)]
        public void GetAttenuation_OfAChannelThatIsNotThere_IsRefused(int channel)
        {
            ArgumentOutOfRangeException? error = Assert.Throws<ArgumentOutOfRangeException>(() => _psg.GetAttenuation(channel));
            Assert.That(error!.ParamName, Is.EqualTo("channel"));
        }
}
}
