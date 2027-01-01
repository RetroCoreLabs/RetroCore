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
using RetroCore.Testing;
using Psg = RetroCore.Chips.GeneralInstruments.YM2149.YM2149;

namespace RetroCore.Chips.GeneralInstruments.Tests.YM2149
{
    /// <summary>
    /// The PSG sleeps between its output samples and plays the same as one that gets every clock.
    /// </summary>
    [TestFixture]
    public sealed class YM2149SleepTests
    {
        // The clocks of an Atari ST.
        private const double CpuHz = 8_000_000;
        private const double PsgHz = 2_000_000;
        private const uint Base = 0xFF8800;

        /// <summary>
        /// Gives the tick of the test now.
        /// </summary>
        /// <returns>
        /// The tick.
        /// </returns>
        private delegate int TickNow();

        /// <summary>
        /// Random writes to the sound registers at random moments, also between two samples, with a reset and a
        /// change of the sample rate: the mixer gets the same samples on the same ticks.
        /// </summary>
        [Test]
        public void Sleeping_PlaysTheSameSamplesAsEveryClock()
        {
            int tick = 0;
            List<(int Tick, float Sample)> sleeperSamples = new List<(int, float)>();
            List<(int Tick, float Sample)> awakeSamples = new List<(int, float)>();
            Psg sleeper = New(sleeperSamples, () => tick);
            Psg awake = New(awakeSamples, () => tick);
            SleepCheck check = new SleepCheck(CpuHz, PsgHz, sleeper, awake);
            Random random = new Random(1);
            int nextWrite = 100;

            for (tick = 0; tick < 2_000_000; tick++)
            {
                check.Tick();
                if (tick == nextWrite)
                {
                    nextWrite += random.Next(1, 3000);
                    byte register = (byte)random.Next(14);
                    byte value = (byte)random.Next(256);
                    Write(sleeper, register, value);
                    Write(awake, register, value);
                }
                if (tick == 700_001) { sleeper.Reset(); awake.Reset(); }
                if (tick == 1_200_001) { sleeper.SetSampleRate(48000); awake.SetSampleRate(48000); }
            }

            Assert.That(sleeperSamples, Is.EqualTo(awakeSamples));
            Assert.That(awakeSamples.Exists(sample => sample.Sample > 0.1f), Is.True, "something was played");
            Assert.That(check.SleeperCalls, Is.LessThan(check.Clocks / 20), $"calls for {check.Clocks} clocks");
        }

        private static Psg New(List<(int Tick, float Sample)> samples, TickNow now)
        {
            Psg psg = new Psg(Base, 4, "PSG");
            psg.Reset();
            psg.SetSampleRate(44100);
            psg.RegisterWithSoundMixer(new Recorder(samples, now));
            return psg;
        }

        private static void Write(Psg psg, byte register, byte value)
        {
            psg.WriteByte(Base, register);
            psg.WriteByte(Base + 2, value);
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

            public int SampleRate => 44100;

            public void PushSample(ISoundChip chip, float sample) => _samples.Add((_now(), sample));

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }
    }
}
