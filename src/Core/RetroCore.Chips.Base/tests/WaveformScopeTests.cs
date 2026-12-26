//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.Base.Tests
{
    /// <summary>
    /// Pins the shared oscilloscope every host draws from: it reads the chip's newest samples live
    /// (not the statistics thread's stale copy), triggers on a rising zero crossing so a tone
    /// stands still, reduces to a fixed point count, and measures peak, RMS and silence.
    /// </summary>
    [TestFixture]
    public class WaveformScopeTests
    {
        private sealed class FakeSoundChip : ISoundChip
        {
            public SoundChipState SoundState { get; } = new SoundChipState();
            public void SetSampleRate(int hz) { }
            public void Reset() { }
            public int Render(float[] buffer, int offset, int length) => length;
            public void RegisterWithSoundMixer(ISoundMixer mixer) => SoundState.RegisterWithSoundMixer(mixer);
        }

        /// <summary>Push a square wave of the given period: -0.5 for half a period, +0.5 for the other half.</summary>
        private static void PushSquare(SoundMixer mixer, ISoundChip chip, int samples, int period)
        {
            for (int i = 0; i < samples; i++)
            {
                mixer.PushSample(chip, (i % period) < period / 2 ? -0.5f : 0.5f);
            }
        }

        [Test]
        public void PeekRecentSamples_ReadsTheNewestSamplesOldestFirst_WithoutConsuming()
        {
            using SoundMixer mixer = new SoundMixer(44100, 128, 64);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);
            for (int i = 0; i < 10; i++) mixer.PushSample(chip, i);

            float[] dest = new float[4];
            int got = mixer.PeekRecentSamples(chip, dest);
            Assert.That(got, Is.EqualTo(4));
            Assert.That(dest, Is.EqualTo(new float[] { 6, 7, 8, 9 }), "the four newest, oldest first");

            float[] big = new float[16];
            Assert.That(mixer.PeekRecentSamples(chip, big), Is.EqualTo(10), "only ten were ever pushed");
            Assert.That(big[10], Is.EqualTo(0f), "the rest is cleared");

            float[] rendered = new float[2 * 10];
            mixer.Render(rendered, 0, 10);
            Assert.That(rendered[0], Is.EqualTo(0f), "the peek did not consume: render still starts at the first pushed sample, 0");
            Assert.That(rendered[2], Is.EqualTo(1f));
        }

        [Test]
        public void PeekRecentSamples_UnknownChipGivesNothing()
        {
            using SoundMixer mixer = new SoundMixer(44100, 128, 64);
            float[] dest = { 1f, 1f };
            Assert.That(mixer.PeekRecentSamples(new FakeSoundChip(), dest), Is.EqualTo(0));
            Assert.That(dest, Is.EqualTo(new float[] { 0f, 0f }));
        }

        [Test]
        public void Capture_TriggersOnTheRisingEdge_SoTheTraceStartsAtTheSamePlaceEveryTime()
        {
            using SoundMixer mixer = new SoundMixer(44100, 128, 8192);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);
            PushSquare(mixer, chip, 2048, period: 64);

            WaveformScope scope = new WaveformScope(mixer, chip, displayPoints: 64, captureSamples: 512);
            Assert.That(scope.Capture(), Is.True);
            Assert.That(scope.CapturedSamples, Is.EqualTo(512));
            Assert.That(scope.Points.Length, Is.EqualTo(64));
            Assert.That(scope.Points[0], Is.EqualTo(0.5f), "the trace starts where the wave has just gone positive");
            Assert.That(scope.TriggerIndex, Is.GreaterThan(0));
            Assert.That(scope.IsSilent, Is.False);
            Assert.That(scope.Peak, Is.EqualTo(0.5f));
            Assert.That(scope.Rms, Is.EqualTo(0.5f).Within(0.001f), "a +-0.5 square wave has RMS 0.5");

            // Push a bit more so the window shifts by a non-multiple of the period; the trigger must
            // still land on a rising edge, so the first point is still +0.5.
            PushSquare(mixer, chip, 37, period: 64);
            scope.Capture();
            Assert.That(scope.Points[0], Is.EqualTo(0.5f));
        }

        [Test]
        public void Capture_SilenceIsReportedAndTheTraceIsFlat()
        {
            using SoundMixer mixer = new SoundMixer(44100, 128, 8192);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);
            for (int i = 0; i < 300; i++) mixer.PushSample(chip, 0f);

            WaveformScope scope = new WaveformScope(mixer, chip, displayPoints: 16, captureSamples: 256);
            Assert.That(scope.Capture(), Is.True, "there were samples, just quiet ones");
            Assert.That(scope.IsSilent, Is.True);
            Assert.That(scope.Peak, Is.EqualTo(0f));
            for (int i = 0; i < scope.Points.Length; i++) Assert.That(scope.Points[i], Is.EqualTo(0f));
        }

        [Test]
        public void Capture_WithNoSamplesYetReturnsFalse()
        {
            using SoundMixer mixer = new SoundMixer(44100, 128, 8192);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);

            WaveformScope scope = new WaveformScope(mixer, chip);
            Assert.That(scope.Capture(), Is.False);
            Assert.That(scope.IsSilent, Is.True);
            Assert.That(scope.CapturedSamples, Is.EqualTo(0));
        }

        [Test]
        public void Capture_FewerSamplesThanPointsStillFillsEveryPoint()
        {
            using SoundMixer mixer = new SoundMixer(44100, 128, 8192);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);
            mixer.PushSample(chip, -1f);
            mixer.PushSample(chip, 1f);

            WaveformScope scope = new WaveformScope(mixer, chip, displayPoints: 8, captureSamples: 64);
            Assert.That(scope.Capture(), Is.True);
            Assert.That(scope.Points[0], Is.EqualTo(-1f));
            Assert.That(scope.Points[7], Is.EqualTo(1f), "two samples stretched across eight points");
        }
    }
}
