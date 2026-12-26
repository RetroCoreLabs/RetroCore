//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using NUnit.Framework;

namespace RetroCore.Chips.Sinclair.Tests
{
    [TestFixture]
    public class BeeperTests
    {
        [Test]
        public void Tick_PushesSamplesAtAudioRate()
        {
            // 3.5 MHz CPU, 44100 Hz audio -> ~79.4 CPU ticks per sample.
            Beeper beeper = new Beeper();
            beeper.Initialize(3_500_000, 44100, 0.25f);

            SoundMixer mixer = new SoundMixer(sampleRate: 44100, bufferSize: 128);
            mixer.AddChip(beeper);

            beeper.SetSound(true);

            // One frame's worth of T-states (~69888) should yield ~880 samples.
            for (int t = 0; t < 69888; t++) beeper.Tick();

            Assert.That(mixer.SamplesGenerated, Is.GreaterThan(800));
            Assert.That(mixer.SamplesGenerated, Is.LessThan(1000));
            mixer.Dispose();
        }

        [Test]
        public void TogglingSpeaker_ProducesNonDcOutput()
        {
            Beeper beeper = new Beeper();
            beeper.Initialize(3_500_000, 44100, 0.25f);
            SoundMixer mixer = new SoundMixer(sampleRate: 44100, bufferSize: 128);
            mixer.AddChip(beeper);

            float minSample = float.MaxValue;
            float maxSample = float.MinValue;

            // Square wave: flip the speaker every 100 T-states for a while.
            bool state = false;
            for (int i = 0; i < 200; i++)
            {
                state = !state;
                beeper.SetSound(state);
                for (int t = 0; t < 100; t++)
                {
                    beeper.Tick();
                    float s = beeper.CurrentSample;
                    if (s < minSample) minSample = s;
                    if (s > maxSample) maxSample = s;
                }
            }

            // DC-adjusted output must swing both sides of zero.
            Assert.That(maxSample, Is.GreaterThan(0.0f), "output rises above zero");
            Assert.That(minSample, Is.LessThan(0.0f), "DC-removal pushes output below zero");
            mixer.Dispose();
        }

        [Test]
        public void Reset_SilencesAndClearsState()
        {
            Beeper beeper = new Beeper();
            beeper.Initialize(3_500_000, 44100, 0.25f);
            beeper.SetSound(true);
            for (int t = 0; t < 1000; t++) beeper.Tick();

            beeper.Reset();
            // After reset the speaker is off; the next generated sample is ~0 (centred).
            for (int t = 0; t < 200; t++) beeper.Tick();
            Assert.That(System.Math.Abs(beeper.CurrentSample), Is.LessThan(0.01f));
        }

        [Test]
        public void ImplementsNewSoundChipContract()
        {
            Beeper beeper = new Beeper();
            Assert.That(beeper, Is.InstanceOf<ISoundChip>());
            Assert.That(beeper, Is.InstanceOf<ChipBase>());
            Assert.That(beeper.SoundState, Is.Not.Null);
        }
    }
}
