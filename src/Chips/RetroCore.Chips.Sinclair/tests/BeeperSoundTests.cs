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
using RetroCore.Abstractions.Scheduling;
using RetroCore.Testing;

namespace RetroCore.Chips.Sinclair.Tests
{
    /// <summary>
    /// The sound pin of the ZX Spectrum's ULA. The voltages are those of World of Spectrum's "48K ZX Spectrum Reference"
    /// for an issue 3 board, and the circuits those of Sinclair's service manuals for the 48K and the 128.
    /// </summary>
    [TestFixture]
    public sealed class BeeperSoundTests
    {
        /// <summary>
        /// Gives the number of the tick that is running.
        /// </summary>
        /// <returns>
        /// The tick.
        /// </returns>
        private delegate int TickNow();

        private const int Clock = 3_500_000;

        // 100 clocks for a sample.
        private const int RoundRate = 35_000;

        /// <summary>
        /// A tone has the frequency and the duty the program gives it.
        /// </summary>
        [TestCase(3500, 3500, 500, 0.5)]
        [TestCase(1700, 5300, 500, 1700.0 / 7000)]
        [TestCase(1000, 9000, 350, 0.1)]
        [TestCase(7000, 1000, 437, 0.875)]
        public void Tone_HasItsFrequencyAndDuty(int on, int off, int hertz, double duty)
        {
            Listener listener = new Listener();
            Beeper beeper = New(listener, RoundRate);
            int clocks = 0;
            while (clocks + on + off <= Clock)
            {
                Play(beeper, true, on);
                Play(beeper, false, off);
                clocks += on + off;
            }

            int rises = 0;
            int high = 0;
            for (int i = 1; i < listener.Samples.Count; i++)
            {
                // The steady part is taken away, so the wave is looked at by its steps.
                float step = listener.Samples[i] - listener.Samples[i - 1];
                if (step > 0.5f) rises++;
            }

            bool up = false;
            for (int i = 1; i < listener.Samples.Count; i++)
            {
                float step = listener.Samples[i] - listener.Samples[i - 1];
                if (step > 0.5f) up = true;
                if (step < -0.5f) up = false;
                if (up) high++;
            }

            Assert.That(rises, Is.EqualTo(hertz).Within(1));
            Assert.That((double)high / listener.Samples.Count, Is.EqualTo(duty).Within(0.005));
        }

        /// <summary>
        /// Pulses shorter than a sample count for as long as they last. Programs make several tones at once that way.
        /// </summary>
        [TestCase(10)]
        [TestCase(30)]
        [TestCase(75)]
        public void Sample_IsTheMeanOverItsTime(int clocksOn)
        {
            Listener listener = new Listener();
            Beeper beeper = New(listener, RoundRate);
            Play(beeper, true, clocksOn);
            Play(beeper, false, 100 - clocksOn);

            Assert.That(listener.Samples, Has.Count.EqualTo(1));
            Assert.That(listener.Samples[0], Is.EqualTo(clocksOn / 100f).Within(0.001));
        }

        /// <summary>
        /// The loudness is the step of the loudspeaker bit, for both circuits.
        /// </summary>
        [Test]
        public void Ear_IsTheStepGiven([Values] BeeperCircuit circuit)
        {
            Assert.That(StepOf(circuit, false, false, true, false), Is.EqualTo(0.25f).Within(0.0005));
        }

        /// <summary>
        /// On the 48K the cassette bit alone gives 0.66 V, less than the two junctions before the loudspeaker take: nothing
        /// is heard. The service manual says that saving is "barely sufficient to drive the loudspeaker" (page 1.10).
        /// </summary>
        [Test]
        public void Mic_AloneIsSilentOnTheLoudspeaker()
        {
            Assert.That(StepOf(BeeperCircuit.Loudspeaker, false, false, false, true), Is.EqualTo(0f));
        }

        /// <summary>
        /// Together with the loudspeaker bit it raises the pin from 3.56 to 3.70 V, and the loudspeaker follows.
        /// </summary>
        [Test]
        public void Mic_IsASmallStepOnTopOfTheLoudspeakerBit()
        {
            double expected = 0.25 * (3.70 - 3.56) / (3.56 - 1.30);
            Assert.That(StepOf(BeeperCircuit.Loudspeaker, true, false, true, true), Is.EqualTo(expected).Within(0.0005));
        }

        /// <summary>
        /// On the 128 the pin goes straight to the sound modulator, and the cassette bit is heard: 0.34 to 0.66 V beside
        /// 0.34 to 3.56 V.
        /// </summary>
        [Test]
        public void Mic_IsHeardOnTheTelevision()
        {
            double expected = 0.25 * (0.66 - 0.34) / (3.56 - 0.34);
            Assert.That(StepOf(BeeperCircuit.Television, false, false, false, true), Is.EqualTo(expected).Within(0.0005));
        }

        /// <summary>
        /// The pin at rest is exact silence, and one that stays high fades out.
        /// </summary>
        [Test]
        public void SteadyPin_IsSilent()
        {
            Listener listener = new Listener();
            Beeper beeper = New(listener, RoundRate);
            Play(beeper, false, 100_000);
            for (int i = 0; i < listener.Samples.Count; i++) Assert.That(listener.Samples[i], Is.EqualTo(0f));

            Play(beeper, true, 2 * Clock);
            Assert.That(beeper.CurrentSample, Is.EqualTo(0f).Within(1e-6));
        }

        /// <summary>
        /// A tone has no constant part.
        /// </summary>
        [Test]
        public void Tone_HasNoConstantOffset()
        {
            Listener listener = new Listener();
            Beeper beeper = New(listener, RoundRate);
            for (int i = 0; i < 2000; i++)
            {
                Play(beeper, true, 1000);
                Play(beeper, false, 2500);
            }

            double sum = 0;
            for (int i = listener.Samples.Count / 2; i < listener.Samples.Count; i++) sum += listener.Samples[i];
            Assert.That(sum / (listener.Samples.Count / 2.0), Is.EqualTo(0.0).Within(0.001));
        }

        /// <summary>
        /// One second of clocks gives one second of samples, also after a change of the rate.
        /// </summary>
        [Test]
        public void SampleRate_IsExactAndCanChange()
        {
            Listener listener = new Listener();
            Beeper beeper = New(listener, 44_100);
            Play(beeper, true, Clock);
            Assert.That(listener.Samples, Has.Count.EqualTo(44_100));

            listener.Samples.Clear();
            beeper.SetSampleRate(48_000);
            Play(beeper, true, Clock);
            Assert.That(listener.Samples, Has.Count.EqualTo(48_000));
        }

        /// <summary>
        /// Render runs the loudspeaker and gives left and right.
        /// </summary>
        [Test]
        public void Render_GivesTheSamples()
        {
            Listener listener = new Listener();
            Beeper beeper = New(listener, RoundRate);
            beeper.SoundState.Pan = 1f;
            beeper.SetSound(true);
            float[] buffer = new float[22];

            Assert.That(beeper.Render(buffer, 2, 10), Is.EqualTo(10));
            Assert.That(buffer[2], Is.EqualTo(0f), "left");
            Assert.That(buffer[3], Is.EqualTo(1f).Within(0.001), "right");
            Assert.That(buffer[21], Is.EqualTo(1f).Within(0.01), "the last one");
        }

        /// <summary>
        /// The loudspeaker sleeps between its samples and plays the same as one that gets every clock.
        /// </summary>
        [Test]
        public void Sleeping_PlaysTheSameSamplesAsEveryClock()
        {
            int tick = 0;
            Listener sleeperSamples = new Listener(() => tick);
            Listener awakeSamples = new Listener(() => tick);
            Beeper sleeper = New(sleeperSamples, 44_100);
            Beeper awake = New(awakeSamples, 44_100);
            SleepCheck check = new SleepCheck(Clock, Clock, sleeper, awake);
            Random random = new Random(1);
            int nextWrite = 100;

            for (tick = 0; tick < 2_000_000; tick++)
            {
                check.Tick();
                if (tick == nextWrite)
                {
                    nextWrite += random.Next(1, 600);
                    bool ear = random.Next(2) == 0;
                    bool mic = random.Next(2) == 0;
                    sleeper.SetOutput(ear, mic);
                    awake.SetOutput(ear, mic);
                }

                if (tick == 700_001)
                {
                    sleeper.Reset();
                    awake.Reset();
                }

                if (tick == 900_001)
                {
                    sleeper.Circuit = BeeperCircuit.Television;
                    awake.Circuit = BeeperCircuit.Television;
                }

                if (tick == 1_200_001)
                {
                    sleeper.SetSampleRate(48_000);
                    awake.SetSampleRate(48_000);
                }
            }

            Assert.That(sleeperSamples.Samples, Is.EqualTo(awakeSamples.Samples));
            Assert.That(sleeperSamples.Times, Is.EqualTo(awakeSamples.Times));
            Assert.That(check.SleeperCalls, Is.LessThan(check.Clocks / 20), $"calls for {check.Clocks} clocks");
        }

        /// <summary>
        /// The loudspeaker makes no garbage while it plays.
        /// </summary>
        [Test]
        public void Running_TakesNoMemory()
        {
            Listener listener = new Listener();
            listener.Samples.Capacity = 100_000;
            Beeper beeper = New(listener, 44_100);
            Play(beeper, true, 50_000);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) Play(beeper, (i & 1) == 0, 500);
            long taken = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(taken, Is.Zero);
            Assert.That(listener.Samples, Has.Count.GreaterThan(5000));
        }

        private static Beeper New(Listener listener, int rate)
        {
            Beeper beeper = new Beeper();
            beeper.Initialize(Clock, rate, 1f);
            beeper.RegisterWithSoundMixer(listener);
            return beeper;
        }

        private static void Play(Beeper beeper, bool on, int clocks)
        {
            beeper.SetSound(on);
            for (int i = 0; i < clocks; i++) beeper.Tick();
        }

        private static float StepOf(BeeperCircuit circuit, bool earBefore, bool micBefore, bool ear, bool mic)
        {
            Listener listener = new Listener();
            Beeper beeper = new Beeper { Circuit = circuit };
            beeper.Initialize(Clock, RoundRate, 0.25f);
            beeper.RegisterWithSoundMixer(listener);
            beeper.SetOutput(earBefore, micBefore);
            for (int i = 0; i < 2 * Clock; i++) beeper.Tick();
            beeper.SetOutput(ear, mic);
            for (int i = 0; i < 100; i++) beeper.Tick();
            return listener.Samples[^1] - listener.Samples[^2];
        }

        /// <summary>
        /// A mixer that notes each sample and its time.
        /// </summary>
        private sealed class Listener : ISoundMixer
        {
            private readonly TickNow? _now;

            public Listener(TickNow? now = null)
            {
                _now = now;
            }

            public List<float> Samples { get; } = new List<float>();

            public List<int> Times { get; } = new List<int>();

            public int SampleRate => 44_100;

            public void PushSample(ISoundChip chip, float sample)
            {
                Samples.Add(sample);
                if (_now != null) Times.Add(_now());
            }

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }
    }
}
