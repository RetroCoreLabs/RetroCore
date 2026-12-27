//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Base.Tests
{
    /// <summary>
    /// Where a chip's samples run out the sound fades; it does not click.
    /// </summary>
    [TestFixture]
    public class SoundMixerGapTests
    {
        /// <summary>The level the chip holds.</summary>
        private const float Level = 0.8f;

        /// <summary>
        /// Samples, then none, then samples again: no step between two device samples is larger than a
        /// fiftieth of the level, the gap reaches silence, and the level comes back.
        /// </summary>
        /// <param name="stereo">Whether the chip has two sides.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void Gap_HasNoStep(bool stereo)
        {
            using SoundMixer mixer = new SoundMixer(44100, 128);
            LevelChip chip = new LevelChip(stereo);
            mixer.AddChip(chip);
            float[] output = new float[3 * 512 * 2];

            Push(mixer, chip);
            mixer.Render(output, 0, 512);
            mixer.Render(output, 512 * 2, 512);
            Push(mixer, chip);
            mixer.Render(output, 1024 * 2, 512);

            for (int i = 2; i < output.Length; i++)
            {
                Assert.That(Math.Abs(output[i] - output[i - 2]), Is.LessThan(Level / 50.0f), "step at device sample " + (i / 2));
            }

            Assert.That(output[0], Is.EqualTo(Level), "the first samples are untouched");
            Assert.That(output[(1024 * 2) - 1], Is.EqualTo(0.0f), "the gap ends in silence");
            Assert.That(output[output.Length - 1], Is.EqualTo(Level).Within(0.0001f), "the level is back");
        }

        /// <summary>Hands the mixer 512 samples at the level.</summary>
        /// <param name="mixer">The mixer.</param>
        /// <param name="chip">The chip.</param>
        private static void Push(SoundMixer mixer, LevelChip chip)
        {
            for (int i = 0; i < 512; i++) mixer.PushSample(chip, Level);
        }

        /// <summary>A chip that only exists; the test pushes its samples.</summary>
        private sealed class LevelChip : ISoundChip
        {
            /// <summary>Creates the chip.</summary>
            /// <param name="stereo">Whether it has two sides.</param>
            public LevelChip(bool stereo)
            {
                SoundState = new SoundChipState { Stereo = stereo };
            }

            /// <inheritdoc/>
            public SoundChipState SoundState { get; }

            /// <inheritdoc/>
            public void SetSampleRate(int hz)
            {
            }

            /// <inheritdoc/>
            public void Reset()
            {
            }

            /// <inheritdoc/>
            public int Render(float[] buffer, int offset, int length) => 0;

            /// <inheritdoc/>
            public void RegisterWithSoundMixer(ISoundMixer mixer) => SoundState.RegisterWithSoundMixer(mixer);
        }
    }
}
