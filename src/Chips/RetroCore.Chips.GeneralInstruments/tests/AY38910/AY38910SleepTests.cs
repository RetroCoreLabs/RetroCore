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

namespace RetroCore.Chips.GeneralInstruments.Tests
{
    /// <summary>
    /// The AY-3-8910 sleeps between its output samples and plays the same as one that gets every clock.
    /// </summary>
    [TestFixture]
    public sealed class AY38910SleepTests
    {
        /// <summary>
        /// Gives the number of the tick that is running.
        /// </summary>
        /// <returns>
        /// The tick.
        /// </returns>
        private delegate int TickNow();

        private const int Rate = 44_100;

        // The clocks of a Spectrum 128.
        private const double CpuHz = 3_546_900;

        /// <summary>
        /// Random writes at random moments, with a reset, a change of the sample rate and of the wiring: the mixer gets
        /// the same samples on the same ticks.
        /// </summary>
        [Test]
        public void Sleeping_PlaysTheSameSamplesAsEveryClock()
        {
            int tick = 0;
            List<(int Tick, float Sample)> sleeperSamples = new List<(int, float)>();
            List<(int Tick, float Sample)> awakeSamples = new List<(int, float)>();
            AY38910 sleeper = New(sleeperSamples, () => tick);
            AY38910 awake = New(awakeSamples, () => tick);
            SleepCheck check = new SleepCheck(CpuHz, CpuHz / 2, sleeper, awake);
            Random random = new Random(1);
            int nextWrite = 100;

            for (tick = 0; tick < 2_000_000; tick++)
            {
                check.Tick();
                if (tick == nextWrite)
                {
                    nextWrite += random.Next(1, 3000);
                    byte register = (byte)random.Next(16);
                    byte value = (byte)random.Next(256);
                    Write(sleeper, register, value);
                    Write(awake, register, value);
                }

                if (tick == 500_001)
                {
                    sleeper.OutputWiring = AY38910OutputWiring.OwnResistors;
                    awake.OutputWiring = AY38910OutputWiring.OwnResistors;
                }

                if (tick == 700_001)
                {
                    sleeper.Reset();
                    awake.Reset();
                }

                if (tick == 1_200_001)
                {
                    sleeper.SetSampleRate(48_000);
                    awake.SetSampleRate(48_000);
                }
            }

            Assert.That(sleeperSamples, Is.EqualTo(awakeSamples));
            Assert.That(awakeSamples.Exists(sample => sample.Sample > 0.1f), Is.True, "something was played");
            Assert.That(check.SleeperCalls, Is.LessThan(check.Clocks / 20), $"calls for {check.Clocks} clocks");
        }

        /// <summary>
        /// Many clocks in one call are the same as that many single clocks, for any number of them.
        /// </summary>
        [Test]
        public void ManyClocksAtOnce_AreTheSameAsSingleOnes()
        {
            List<(int Tick, float Sample)> single = new List<(int, float)>();
            List<(int Tick, float Sample)> many = new List<(int, float)>();
            AY38910 one = New(single, () => 0);
            AY38910 other = New(many, () => 0);
            Random random = new Random(2);

            for (int i = 0; i < 2000; i++)
            {
                byte register = (byte)random.Next(14);
                byte value = (byte)random.Next(256);
                Write(one, register, value);
                Write(other, register, value);
                int clocks = random.Next(1, 2000);
                for (int clock = 0; clock < clocks; clock++) one.Tick();
                other.Clock(new SchedulerTick(0, 0, clocks));
            }

            Assert.That(many, Is.EqualTo(single));
        }

        /// <summary>
        /// The chip makes no garbage while it plays.
        /// </summary>
        [Test]
        public void Running_TakesNoMemory()
        {
            Counter counter = new Counter();
            AY38910 chip = new AY38910(0, "PSG", 4_000_000, Rate);
            chip.RegisterWithSoundMixer(counter);
            Play(chip, 50_000);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Play(chip, 500_000);
            long taken = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(taken, Is.Zero);
            Assert.That(counter.Samples, Is.GreaterThan(10_000));

            static void Play(AY38910 chip, int clocks)
            {
                for (int i = 0; i < clocks; i++)
                {
                    if (i % 100 == 0) Write(chip, (byte)(i / 100 % 14), (byte)i);
                    chip.Tick();
                }
            }
        }

        private static AY38910 New(List<(int Tick, float Sample)> samples, TickNow now)
        {
            AY38910 chip = new AY38910(0, "PSG", (float)CpuHz, Rate);
            chip.RegisterWithSoundMixer(new Recorder(samples, now));
            return chip;
        }

        private static void Write(AY38910 chip, byte register, byte value)
        {
            chip.Write(0, register);
            chip.Write(1, value);
        }

        /// <summary>
        /// A mixer that counts the samples.
        /// </summary>
        private sealed class Counter : ISoundMixer
        {
            public int Samples { get; private set; }

            public int SampleRate => Rate;

            public void PushSample(ISoundChip chip, float sample) => Samples++;

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }

        /// <summary>
        /// A mixer that notes each sample and its tick.
        /// </summary>
        private sealed class Recorder : ISoundMixer
        {
            private readonly List<(int Tick, float Sample)> _samples;
            private readonly TickNow _now;

            public Recorder(List<(int Tick, float Sample)> samples, TickNow now)
            {
                _samples = samples;
                _now = now;
            }

            public int SampleRate => Rate;

            public void PushSample(ISoundChip chip, float sample) => _samples.Add((_now(), sample));

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }
    }
}
