//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Ibm.Sound;
using RetroCore.Machines.Base.Scheduler;
using NUnit.Framework;

namespace RetroCore.Chips.Ibm.Tests
{
    /// <summary>
    /// The speaker sleeps between audio samples (<see cref="PCSpeaker.ClocksUntilWork"/>). These
    /// tests run it on the real scheduler and check it pushes exactly the samples of a speaker
    /// clocked on every one of its clocks.
    /// </summary>
    [TestFixture]
    public class PCSpeakerSleepTests
    {
        // The PC/AT's rates: a 25 MHz scheduler, the speaker and the timer at the timer's clock.
        private const double SchedulerHz = 25_000_000;
        private const double TimerHz = 1_193_182;
        private const int SampleRate = 44_100;

        /// <summary>
        /// Records every sample pushed.
        /// </summary>
        private sealed class CapturingMixer : ISoundMixer
        {
            public readonly List<float> Samples = new List<float>();
            public int SampleRate => PCSpeakerSleepTests.SampleRate;
            public void PushSample(ISoundChip chip, float sample) => Samples.Add(sample);
            public void Render(float[] outputBuffer, int offset, int frameCount) { }
        }

        /// <summary>
        /// Hides the speaker's sleep from the scheduler, so it is clocked on every clock: the
        /// speaker as it was before it could sleep.
        /// </summary>
        private sealed class EveryClock : ISchedulableDevice
        {
            private readonly PCSpeaker _speaker;

            public EveryClock(PCSpeaker speaker) => _speaker = speaker;

            public void Clock(in SchedulerTick tick) => _speaker.Clock(in tick);
        }

        /// <summary>
        /// Stands in for the timer's counter 2: registered before the speaker, at the same rate,
        /// it changes the speaker's input from its own clock, in the same pass as the speaker's
        /// clock. The half-periods follow a fixed number sequence, so two runs get the same edges.
        /// </summary>
        private sealed class ToneSource : ISchedulableDevice
        {
            private readonly PCSpeaker _speaker;
            private uint _seed = 12345;
            private int _left = 1;
            private bool _level = true;

            public ToneSource(PCSpeaker speaker) => _speaker = speaker;

            public void Clock(in SchedulerTick tick)
            {
                if (--_left > 0) return;
                _seed = _seed * 1103515245 + 12345;
                // From one clock (an edge on every clock) to about 600 (a 1 kHz tone).
                _left = 1 + (int)((_seed >> 16) % 600);
                _level = !_level;
                _speaker.SetSquareWaveInput(_level);
            }
        }

        [Test]
        public void Sleeping_speaker_pushes_the_samples_of_one_clocked_every_clock()
        {
            List<float> every = Run(sleeping: false);
            List<float> sleeping = Run(sleeping: true);

            Assert.That(every.Count, Is.GreaterThan(1000), "the run makes audio");
            Assert.That(sleeping.Count, Is.EqualTo(every.Count), "the same number of samples");
            for (int i = 0; i < every.Count; i++)
            {
                if (BitConverter.SingleToInt32Bits(sleeping[i]) != BitConverter.SingleToInt32Bits(every[i]))
                    Assert.Fail($"sample {i}: sleeping {sleeping[i]:R}, clocked every clock {every[i]:R}");
            }
        }

        [Test]
        public void Speaker_sleeps_up_to_the_clock_that_ends_a_sample()
        {
            // 100 clocks per sample: the countdown starts at 1600 and every clock takes 16 off.
            PCSpeaker spk = new PCSpeaker();
            CapturingMixer mixer = new CapturingMixer();
            spk.RegisterWithSoundMixer(mixer);
            spk.Initialize(cpuFrequencyHz: 100 * 100, audioSampleRate: 100, magnitude: 0.25f);

            Assert.That(spk.ClocksUntilWork(), Is.EqualTo(99), "clocks 1 to 99 only count; clock 100 pushes");
            spk.Clock(new SchedulerTick(0, 0, 99));
            Assert.That(mixer.Samples.Count, Is.EqualTo(0), "no sample after 99 clocks");
            Assert.That(spk.ClocksUntilWork(), Is.EqualTo(0), "the next clock pushes the sample");
            spk.Clock(new SchedulerTick(0, 0, 1));
            Assert.That(mixer.Samples.Count, Is.EqualTo(1), "the 100th clock pushes it");
            Assert.That(spk.ClocksUntilWork(), Is.EqualTo(99), "and the next sample starts");
        }

        // Runs the same input on a speaker on the scheduler, sleeping or clocked every clock, and
        // returns what it pushed. The tone source changes the level inside the scheduler's pass;
        // the port-61h writes between the batches change it from outside, as the CPU does.
        private static List<float> Run(bool sleeping)
        {
            PCSpeaker spk = new PCSpeaker();
            CapturingMixer mixer = new CapturingMixer();
            spk.RegisterWithSoundMixer(mixer);
            spk.Initialize(cpuFrequencyHz: (int)TimerHz, audioSampleRate: SampleRate, magnitude: 0.25f);
            spk.SetControlBits(0x03);

            DeviceScheduler scheduler = new DeviceScheduler(SchedulerHz);
            scheduler.RegisterDeviceByFrequency(new ToneSource(spk), TimerHz, "tone");
            if (sleeping)
                scheduler.RegisterDeviceByFrequency(spk, TimerHz, "speaker");
            else
                scheduler.RegisterDeviceByFrequency(new EveryClock(spk), TimerHz, "speaker");

            uint seed = 777;
            for (int batch = 0; batch < 400; batch++)
            {
                seed = seed * 1103515245 + 12345;
                scheduler.ProcessTicks(1 + (int)((seed >> 16) % 20_000));
                // Every fourth batch flips the speaker-data bit, cutting the cone off or on.
                if ((batch & 3) == 3)
                    spk.SetControlBits((batch & 4) != 0 ? (byte)0x03 : (byte)0x01);
            }
            return mixer.Samples;
        }
    }
}
