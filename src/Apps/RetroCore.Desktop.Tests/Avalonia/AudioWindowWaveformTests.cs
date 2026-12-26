//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Headless.NUnit;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Desktop.Controls;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Covers the oscilloscope on the Sound Mixer window: every chip card carries a trace, a refresh
    /// draws the chip's live samples, and a silent chip is shown as such.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class AudioWindowWaveformTests
    {
        private sealed class FakeSoundChip : ISoundChip
        {
            public SoundChipState SoundState { get; } = new SoundChipState();
            public void SetSampleRate(int hz) { }
            public void Reset() { }
            public int Render(float[] buffer, int offset, int length) => length;
            public void RegisterWithSoundMixer(ISoundMixer mixer) => SoundState.RegisterWithSoundMixer(mixer);
        }

        private static void Nothing(double volume, bool muted)
        {
        }

        [AvaloniaTest]
        public void EveryChipCardHasATrace_AndARefreshDrawsTheChipsSamples()
        {
            using SoundMixer mixer = new SoundMixer(44100, 128, 8192);
            FakeSoundChip loud = new FakeSoundChip();
            FakeSoundChip quiet = new FakeSoundChip();
            mixer.AddChip(loud);
            mixer.AddChip(quiet);
            for (int i = 0; i < 1024; i++)
            {
                mixer.PushSample(loud, (i % 32) < 16 ? -0.6f : 0.6f);
                mixer.PushSample(quiet, 0f);
            }

            AudioWindow window = new AudioWindow(1.0, false, Nothing, mixer);
            try
            {
                window.Show();
                window.Measure(new global::Avalonia.Size(460, 520));
                window.Arrange(new global::Avalonia.Rect(0, 0, 460, 520));

                Assert.That(window.ScopeCount, Is.EqualTo(2), "one oscilloscope per chip card");

                window.RefreshNow();

                WaveformControl loudTrace = window.ScopeView(0);
                Assert.That(loudTrace.PointCount, Is.EqualTo(WaveformScope.DefaultDisplayPoints));
                Assert.That(loudTrace.IsSilent, Is.False, "the square wave must show as signal");

                WaveformControl quietTrace = window.ScopeView(1);
                Assert.That(quietTrace.PointCount, Is.EqualTo(WaveformScope.DefaultDisplayPoints));
                Assert.That(quietTrace.IsSilent, Is.True, "a chip pushing zeros is drawn as silence");
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void AMachineWithoutAMixerHasNoTraces()
        {
            AudioWindow window = new AudioWindow(1.0, false, Nothing, null);
            try
            {
                window.Show();
                Assert.That(window.ScopeCount, Is.EqualTo(0));
                window.RefreshNow();
            }
            finally
            {
                window.Close();
            }
        }
    }
}
