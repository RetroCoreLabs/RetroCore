//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Ibm.Sound;
using NUnit.Framework;

namespace RetroCore.Chips.Ibm.Tests
{
    [TestFixture]
    public class PCSpeakerTests
    {
        /// <summary>Minimal mixer test double that records every pushed sample.</summary>
        private sealed class CapturingMixer : ISoundMixer
        {
            public readonly List<float> Samples = new List<float>();
            public int SampleRate => 44100;
            public void PushSample(ISoundChip chip, float sample) => Samples.Add(sample);
            public void Render(float[] outputBuffer, int offset, int frameCount) { }
        }

        private static readonly SchedulerTick Tick = default;

        [Test]
        public void SpeakerOutput_is_pit_output_ANDed_with_speaker_data_enable()
        {
            // Real hardware: SPKR_out = counter-2 OUT AND Port-61h bit1 (SPKR data enable).
            // Bit 0 (counter gate) belongs to the PIT and is NOT a speaker gate here.
            PCSpeaker spk = new PCSpeaker();

            // Speaker-data enable OFF (bit1=0): the counter is disconnected from the cone,
            // so the speaker is OFF regardless of the PIT level.
            spk.SetControlBits(0x00);
            spk.SetSquareWaveInput(true);
            Assert.That(spk.SpeakerOutput, Is.False, "bit1 clear disconnects counter-2 from the speaker");

            // Enable the speaker data line (bit1=1); PIT high => ON (the tone passes through).
            spk.SetControlBits(0x02);
            spk.SetSquareWaveInput(true);
            Assert.That(spk.SpeakerOutput, Is.True, "bit1 set + counter-2 OUT high drives the cone");

            // Same enable, PIT low => OFF: the cone follows the square wave.
            spk.SetSquareWaveInput(false);
            Assert.That(spk.SpeakerOutput, Is.False, "bit1 set + counter-2 OUT low is off — the tone swings");

            // Direct PWM: counter-2 idles OUT high, so toggling only bit1 drives the cone.
            spk.SetSquareWaveInput(true);
            spk.SetControlBits(0x02);
            Assert.That(spk.SpeakerOutput, Is.True, "direct speaker-data bit drives the cone against idle-high OUT");
            spk.SetControlBits(0x00);
            Assert.That(spk.SpeakerOutput, Is.False, "clearing bit1 silences the cone");
        }

        [Test]
        public void Initialize_records_sample_rate()
        {
            PCSpeaker spk = new PCSpeaker();
            spk.Initialize(cpuFrequencyHz: 4_772_727, audioSampleRate: 44100, magnitude: 0.25f);
            Assert.That(spk.SampleRate, Is.EqualTo(44100));
        }

        [Test]
        public void Clock_pushes_one_sample_per_tick_when_rates_match()
        {
            PCSpeaker spk = new PCSpeaker();
            CapturingMixer mixer = new CapturingMixer();
            spk.RegisterWithSoundMixer(mixer);
            // cpuFreq == sampleRate => 16 fixed-point ticks per sample => one sample per Clock.
            spk.Initialize(cpuFrequencyHz: 100, audioSampleRate: 100, magnitude: 0.25f);
            spk.SetControlBits(0x01);
            spk.SetSquareWaveInput(true);

            for (int i = 0; i < 10; i++)
                spk.Clock(Tick);

            Assert.That(mixer.Samples.Count, Is.EqualTo(10));
        }

        [Test]
        public void Driven_speaker_produces_nonzero_sample()
        {
            PCSpeaker spk = new PCSpeaker();
            CapturingMixer mixer = new CapturingMixer();
            spk.RegisterWithSoundMixer(mixer);
            spk.Initialize(cpuFrequencyHz: 100, audioSampleRate: 100, magnitude: 0.25f);
            spk.SetControlBits(0x02); // direct speaker data on

            spk.Clock(Tick);

            Assert.That(mixer.Samples.Count, Is.EqualTo(1));
            Assert.That(mixer.Samples[0], Is.GreaterThan(0.0f), "a driven speaker should produce a positive sample");
        }

        [Test]
        public void Muted_or_disabled_pushes_nothing()
        {
            PCSpeaker spk = new PCSpeaker();
            CapturingMixer mixer = new CapturingMixer();
            spk.RegisterWithSoundMixer(mixer);
            spk.Initialize(cpuFrequencyHz: 100, audioSampleRate: 100, magnitude: 0.25f);
            spk.SetControlBits(0x02);

            spk.SoundState.Muted = true;
            spk.Clock(Tick);
            Assert.That(mixer.Samples.Count, Is.EqualTo(0), "muted speaker pushes nothing");

            spk.SoundState.Muted = false;
            spk.SoundState.Enabled = false;
            spk.Clock(Tick);
            Assert.That(mixer.Samples.Count, Is.EqualTo(0), "disabled speaker pushes nothing");
        }

        [Test]
        public void DcFilter_centres_a_constant_signal_toward_zero()
        {
            PCSpeaker spk = new PCSpeaker();
            CapturingMixer mixer = new CapturingMixer();
            spk.RegisterWithSoundMixer(mixer);
            spk.Initialize(cpuFrequencyHz: 100, audioSampleRate: 100, magnitude: 0.25f);
            spk.SetControlBits(0x02); // constant ON

            // Run more than the DC-filter window (512) so the moving average catches up.
            for (int i = 0; i < 2000; i++)
                spk.Clock(Tick);

            float last = mixer.Samples[mixer.Samples.Count - 1];
            // Once the average equals the constant input, the centred output approaches 0.
            Assert.That(System.Math.Abs(last), Is.LessThan(0.01f), "a constant input should be DC-removed toward zero");
        }

        [Test]
        public void Reset_silences_the_speaker()
        {
            PCSpeaker spk = new PCSpeaker();
            spk.SetControlBits(0x02);
            Assert.That(spk.SpeakerOutput, Is.True);

            spk.Reset();
            Assert.That(spk.SpeakerOutput, Is.False);
        }
    }
}
