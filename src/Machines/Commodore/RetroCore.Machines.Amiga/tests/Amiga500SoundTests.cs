//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Amiga.Board;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The A500's sound as the host gets it from the shared mixer: pitch, height, sides, the power-light
    /// filter, and the host's own volume and mute.
    /// </summary>
    [TestFixture]
    public class Amiga500SoundTests
    {
        private const uint Chips = 0xDFF000;
        private const int SampleRate = 44100;

        // PAL processor clock (A500/A2000 Technical Reference Manual, section 3.1).
        private const long ClocksPerSecond = 7_093_790;

        [Test]
        public void OneSecond_GivesOneSecondOfSamples_AtTheRightPitch()
        {
            // 3546895 / (32 samples x period 126) = 879.7 Hz (Hardware Reference Manual, chapter 5).
            (float[] left, float[] right) = Hear(StartTone(channel: 0, period: 126));
            Assert.That(Crossings(left), Is.EqualTo(3546895.0 / (32 * 126)).Within(1.0));
            Assert.That(Peak(right), Is.Zero);
        }

        [Test]
        public void Channel1_ComesOutRight()
        {
            (float[] left, float[] right) = Hear(StartTone(channel: 1, period: 126));
            Assert.That(Peak(left), Is.Zero);
            Assert.That(Peak(right), Is.GreaterThan(0.3));
        }

        // The heights of the A500's circuit at the tone's 3518.7 Hz. Always: 360 ohm across 0.1 uF, corner
        // 4421 Hz: 1 / sqrt(1 + 0.796^2) = 0.7824. With the light bright also the second order part, corner
        // 3090.5 Hz, quality 0.660: with f = 1.1386, 1 / sqrt((1 - f^2)^2 + (f / 0.66)^2) = 0.5711.
        [TestCase(false, 0.7824)]
        [TestCase(true, 0.7824 * 0.5711)]
        public void PowerLight_SwitchesTheFilter(bool bright, double height)
        {
            Amiga500Machine machine = StartTone(channel: 0, period: 126, samplesOfOneWave: 8);
            machine.Bus.WriteMemory(0xBFE201, 0x03);
            machine.Bus.WriteMemory(0xBFE001, (byte)(bright ? 0x00 : 0x02));
            (float[] left, _) = Hear(machine);
            // Half of full output: one of the two channels of the side, sample 127 of 128.
            double expected = 0.5 * 127 / 128 * height * AmigaSoundFilter.Level;
            Assert.That(ToneHeight(left, 3546895.0 / (8 * 126)), Is.EqualTo(expected).Within(expected * 0.06));
        }

        [Test]
        public void SteadyLevel_FadesAway()
        {
            // The coupling capacitor of the board: a stopped channel holds its last sample.
            Amiga500Machine machine = Start();
            Set(machine, 0x0A6, 1000);
            Set(machine, 0x0A8, 64);
            Set(machine, 0x0AA, 0x7F7F);
            (float[] left, _) = Hear(machine);
            Assert.That(Peak(left), Is.GreaterThan(0.4 * AmigaSoundFilter.Level));
            Assert.That(Math.Abs(left[SampleRate - 1]), Is.LessThan(0.001));
        }

        [Test]
        public void HostVolumeAndMute_WorkOnTheAmiga()
        {
            Amiga500Machine machine = StartTone(channel: 0, period: 126);
            float full = Peak(Hear(machine).Left);
            machine.Paula.SoundState.Volume = 0.5f;
            Assert.That(Peak(Hear(machine).Left), Is.EqualTo(full / 2).Within(0.02));
            machine.Paula.SoundState.Muted = true;
            Assert.That(Peak(Hear(machine, expectSamples: false).Left), Is.Zero);
        }

        // Two channels together, at full height: a square wave of 3546895 / (560 x 128) = 49.5 Hz.
        [Test]
        public void LoudestSlowWave_IsNotCutOff()
        {
            Amiga500Machine machine = Start();
            machine.Bus.WriteMemory(0xBFE201, 0x03);
            machine.Bus.WriteMemory(0xBFE001, 0x02);
            for (uint i = 0; i < 128; i++) machine.Bus.WriteMemory(0x20000 + i, (byte)(i < 64 ? 0x7F : 0x80));
            for (uint group = 0x0A0; group <= 0x0D0; group += 0x30)
            {
                Set(machine, group, 0x0002);
                Set(machine, group + 2, 0x0000);
                Set(machine, group + 4, 64);
                Set(machine, group + 6, 560);
                Set(machine, group + 8, 64);
            }
            Set(machine, 0x096, 0x8209);
            Assert.That(Peak(Hear(machine).Left), Is.InRange(0.85, 1.0));
        }

        // ── Helpers ────────────────────────────────────────────────────────

        private static Amiga500Machine Start() => new Amiga500Machine(0, TestRom.With(0x60FE));

        private static void Set(Amiga500Machine machine, uint register, int value) => machine.Bus.WriteMemory16(Chips + register, (ushort)value);

        // A sine of full height.
        private static Amiga500Machine StartTone(int channel, int period, int samplesOfOneWave = 32)
        {
            Amiga500Machine machine = Start();
            // The ROM lies over address 0 until the program takes it away.
            machine.Bus.WriteMemory(0xBFE201, 0x03);
            machine.Bus.WriteMemory(0xBFE001, 0x02);
            for (int i = 0; i < samplesOfOneWave; i++)
                machine.Bus.WriteMemory((uint)(0x20000 + i), (byte)(sbyte)Math.Round(127 * Math.Sin(2 * Math.PI * i / samplesOfOneWave)));
            uint group = 0x0A0 + ((uint)channel * 0x10);
            Set(machine, group, 0x0002);
            Set(machine, group + 2, 0x0000);
            Set(machine, group + 4, samplesOfOneWave / 2);
            Set(machine, group + 6, period);
            Set(machine, group + 8, 64);
            Set(machine, 0x096, 0x8200 | (1 << channel));
            return machine;
        }

        // One emulated second, taken from the mixer as a host takes it.
        private static (float[] Left, float[] Right) Hear(Amiga500Machine machine, bool expectSamples = true)
        {
            ISoundMixer mixer = ((IAudioMachine)machine).Mixer;
            float[] left = new float[SampleRate];
            float[] right = new float[SampleRate];
            float[] block = new float[441 * 2];
            for (int i = 0; i < 100; i++)
            {
                TestRom.RunClocks(machine, ClocksPerSecond / 100);
                mixer.Render(block, 0, 441);
                for (int frame = 0; frame < 441; frame++)
                {
                    left[(i * 441) + frame] = block[frame * 2];
                    right[(i * 441) + frame] = block[(frame * 2) + 1];
                }
            }
            RetroCore.Chips.Base.SoundMixer shared = (RetroCore.Chips.Base.SoundMixer)mixer;
            // At most one hand-over (12 samples) is missing at the first block.
            if (expectSamples) Assert.That(shared.UnderrunCount, Is.LessThanOrEqualTo(20), "a second of time must give a second of samples");
            return (left, right);
        }

        private static float Peak(float[] samples)
        {
            float peak = 0;
            for (int i = 0; i < samples.Length; i++) peak = Math.Max(peak, Math.Abs(samples[i]));
            return peak;
        }

        private static int Crossings(float[] samples)
        {
            int count = 0;
            for (int i = 1; i < samples.Length; i++)
                if (samples[i - 1] < 0 && samples[i] >= 0) count++;
            return count;
        }

        // The height of one tone in the last half second: the sum against a sine and a cosine of it.
        private static double ToneHeight(float[] samples, double hz)
        {
            double sine = 0;
            double cosine = 0;
            int from = samples.Length / 2;
            for (int i = from; i < samples.Length; i++)
            {
                sine += samples[i] * Math.Sin(2 * Math.PI * hz * i / SampleRate);
                cosine += samples[i] * Math.Cos(2 * Math.PI * hz * i / SampleRate);
            }
            return 2 * Math.Sqrt((sine * sine) + (cosine * cosine)) / (samples.Length - from);
        }
    }
}
