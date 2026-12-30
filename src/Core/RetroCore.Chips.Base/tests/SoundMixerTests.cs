//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.Base.Tests
{
    /// <summary>
    /// Tests the push-per-chip mixer — chip registration, sample routing,
    /// volume/pan/mute, master controls, and basic statistics counters.
    /// Throughput perf lives in the concrete chip packages' tests.
    /// </summary>
    [TestFixture]
    public class SoundMixerTests
    {
        /// <summary>
        /// A mixer that is dropped without Dispose is collected, with its chips: its statistics
        /// thread must not keep it (and through a chip the whole machine).
        /// </summary>
        [Test]
        public void A_dropped_mixer_is_released()
        {
            System.WeakReference[] dropped = new System.WeakReference[4];
            for (int i = 0; i < dropped.Length; i++) dropped[i] = MakeAndDrop();

            // The statistics thread holds a mixer only for the moment of one pass, so poll.
            System.DateTime end = System.DateTime.UtcNow.AddSeconds(10);
            int held;
            do
            {
                System.GC.Collect();
                System.GC.WaitForPendingFinalizers();
                held = 0;
                for (int i = 0; i < dropped.Length; i++)
                {
                    if (dropped[i].IsAlive) held++;
                }
            }
            while (held > 0 && System.DateTime.UtcNow < end);

            Assert.That(held, Is.EqualTo(0), "mixers still held");
        }

        /// <summary>Make a mixer with a chip and drop it.</summary>
        /// <returns>A weak reference to it.</returns>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static System.WeakReference MakeAndDrop()
        {
            SoundMixer mixer = new SoundMixer(44100, 128);
            mixer.AddChip(new FakeSoundChip());
            return new System.WeakReference(mixer);
        }

        [Test]
        public void AddChip_RegistersChip_SetsSampleRate()
        {
            using SoundMixer mixer = new SoundMixer(44100, 128);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);
            Assert.That(mixer.ChipCount, Is.EqualTo(1));
            Assert.That(chip.ConfiguredSampleRate, Is.EqualTo(44100));
            Assert.That(chip.SoundState.Mixer, Is.SameAs(mixer));
        }

        [Test]
        public void PushSample_RouteToRingBuffer_RenderProducesStereo()
        {
            using SoundMixer mixer = new SoundMixer(44100, 4);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);

            for (int i = 0; i < 4; i++) mixer.PushSample(chip, 0.5f);

            float[] output = new float[8];   // 4 stereo frames
            mixer.Render(output, 0, 4);

            for (int i = 0; i < 8; i++)
            {
                Assert.That(output[i], Is.EqualTo(0.5f).Within(0.001f), $"Sample {i} mismatch.");
            }
        }

        [Test]
        public void Render_FillsEntireRequestedBuffer_EvenWhenLargerThanMixerBufferSize()
        {
            // Regression: the host audio device (SDL) asks for MORE frames than the mixer's
            // configured bufferSize. Render must fill EVERY requested frame; leaving the tail
            // untouched played stale/garbage memory as white noise. Here bufferSize=128 but
            // the caller requests 512 frames with only 10 samples queued.
            using SoundMixer mixer = new SoundMixer(44100, 128);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);
            for (int i = 0; i < 10; i++) mixer.PushSample(chip, 0.4f);

            float[] output = new float[512 * 2];
            for (int i = 0; i < output.Length; i++) output[i] = 999f;   // pre-fill with "garbage"

            mixer.Render(output, 0, 512);

            // Every one of the 512 frames must be written (queued samples then silence);
            // NONE may still hold the 999 garbage marker.
            for (int i = 0; i < output.Length; i++)
                Assert.That(output[i], Is.Not.EqualTo(999f), $"frame sample {i} left stale (would be white noise)");
            // The first 10 mono samples mixed to both channels; the rest are silence, not garbage.
            Assert.That(output[0], Is.EqualTo(0.4f).Within(0.001f));
            Assert.That(output[1022], Is.EqualTo(0.0f), "tail must be silence, not stale garbage");
        }

        [Test]
        public void MasterMuted_ProducesSilence()
        {
            using SoundMixer mixer = new SoundMixer(44100, 4);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);
            for (int i = 0; i < 4; i++) mixer.PushSample(chip, 1.0f);

            mixer.MasterMuted = true;
            float[] output = new float[8];
            mixer.Render(output, 0, 4);

            for (int i = 0; i < 8; i++) Assert.That(output[i], Is.EqualTo(0.0f));
        }

        [Test]
        public void ChipPan_FullLeft_ZeroesRightChannel()
        {
            using SoundMixer mixer = new SoundMixer(44100, 4);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);
            chip.SoundState.Pan = -1.0f;   // full left
            for (int i = 0; i < 4; i++) mixer.PushSample(chip, 0.5f);

            float[] output = new float[8];
            mixer.Render(output, 0, 4);

            for (int i = 0; i < 8; i += 2)
            {
                Assert.That(output[i], Is.EqualTo(0.5f).Within(0.001f), "Left channel should hear the chip.");
                Assert.That(output[i + 1], Is.EqualTo(0.0f).Within(0.001f), "Right channel should be silent.");
            }
        }

        [Test]
        public void Statistics_SamplesGenerated_Increments()
        {
            using SoundMixer mixer = new SoundMixer(44100, 4);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);
            for (int i = 0; i < 10; i++) mixer.PushSample(chip, 0.25f);
            Assert.That(mixer.SamplesGenerated, Is.EqualTo(10));
        }

        [Test]
        public void Statistics_ClippedSample_CountsAbsGreaterThanOne()
        {
            using SoundMixer mixer = new SoundMixer(44100, 4);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);
            mixer.PushSample(chip, 1.5f);
            mixer.PushSample(chip, -2.0f);
            mixer.PushSample(chip, 0.5f);
            Assert.That(mixer.ClippedSamples, Is.EqualTo(2));
        }

        // REGRESSION: BufferedSamples is the host's audio back-pressure metric (it
        // sleeps the emulation while BufferedSamples > a fixed high-water). It must
        // measure the PER-CHIP backlog (audio latency in frames), NOT scale with the
        // number of chips — otherwise a 2-chip machine (e.g. ZX Spectrum 128: Beeper +
        // AY) reports ~2x the backlog of a 1-chip machine for the SAME audio latency,
        // trips the back-pressure twice as eagerly, and runs at ~half real-time.
        [Test]
        public void BufferedSamples_IsPerChip_NotScaledByChipCount()
        {
            using SoundMixer oneChip = new SoundMixer(44100, 128);
            FakeSoundChip a = new FakeSoundChip();
            oneChip.AddChip(a);
            for (int i = 0; i < 1000; i++) oneChip.PushSample(a, 0.1f);

            using SoundMixer twoChips = new SoundMixer(44100, 128);
            FakeSoundChip b1 = new FakeSoundChip();
            FakeSoundChip b2 = new FakeSoundChip();
            twoChips.AddChip(b1);
            twoChips.AddChip(b2);
            // Same per-chip backlog (1000 frames each) as the single-chip mixer.
            for (int i = 0; i < 1000; i++) { twoChips.PushSample(b1, 0.1f); twoChips.PushSample(b2, 0.1f); }

            // Both mixers have 1000 frames of audio queued per chip → identical latency.
            Assert.That(oneChip.BufferedSamples, Is.EqualTo(1000), "single chip = 1000 frames buffered");
            Assert.That(twoChips.BufferedSamples, Is.EqualTo(1000),
                "two chips with the same per-chip backlog must report the SAME buffered frames, "
                + "not the summed (2000) — else the host back-pressure throttles 2-chip machines twice as hard");

            // BufferCapacity is likewise the per-chip ring depth (the latency ceiling),
            // not the sum across chips.
            Assert.That(twoChips.BufferCapacity, Is.EqualTo(oneChip.BufferCapacity),
                "per-chip buffer capacity is independent of chip count");
        }

        // REGRESSION: the backlog must shrink as the device consumes (Render), and it must
        // do so per-chip — so a 1-chip and a 2-chip mixer at the same per-chip net backlog
        // report the same BufferedSamples after mixed produce/consume, not the chip-scaled sum.
        [Test]
        public void BufferedSamples_TracksConsumption_PerChip()
        {
            // One chip: push 500, consume 200 → 300 buffered.
            using SoundMixer oneChip = new SoundMixer(44100, bufferSize: 256);
            FakeSoundChip a = new FakeSoundChip();
            oneChip.AddChip(a);
            for (int i = 0; i < 500; i++) oneChip.PushSample(a, 0.1f);
            DrainFrames(oneChip, 200);
            Assert.That(oneChip.BufferedSamples, Is.EqualTo(300), "1 chip: 500 pushed − 200 rendered");

            // Two chips: push 500 each, consume 200 frames (drains 200 from BOTH chips) →
            // 300 buffered per chip. Must read 300, not the summed 600.
            using SoundMixer twoChips = new SoundMixer(44100, bufferSize: 256);
            FakeSoundChip b1 = new FakeSoundChip();
            FakeSoundChip b2 = new FakeSoundChip();
            twoChips.AddChip(b1);
            twoChips.AddChip(b2);
            for (int i = 0; i < 500; i++) { twoChips.PushSample(b1, 0.1f); twoChips.PushSample(b2, 0.1f); }
            DrainFrames(twoChips, 200);
            Assert.That(twoChips.BufferedSamples, Is.EqualTo(300),
                "2 chips at the same per-chip backlog must report the same buffered frames as 1 chip");
        }

        // REGRESSION: the back-pressure decision is "BufferedSamples > fixed high-water". The
        // host treats every machine with one fixed threshold, so the LATENCY the metric implies
        // must be identical for the same per-chip backlog regardless of chip count — otherwise
        // multi-chip machines are paced to a shorter buffer and throttled harder.
        [Test]
        public void AverageLatencyMs_IsPerChip_NotScaledByChipCount()
        {
            using SoundMixer oneChip = new SoundMixer(44100, 128);
            FakeSoundChip a = new FakeSoundChip();
            oneChip.AddChip(a);
            for (int i = 0; i < 4410; i++) oneChip.PushSample(a, 0.1f);   // 4410 frames @44100 = 100 ms

            using SoundMixer twoChips = new SoundMixer(44100, 128);
            FakeSoundChip b1 = new FakeSoundChip();
            FakeSoundChip b2 = new FakeSoundChip();
            twoChips.AddChip(b1);
            twoChips.AddChip(b2);
            for (int i = 0; i < 4410; i++) { twoChips.PushSample(b1, 0.1f); twoChips.PushSample(b2, 0.1f); }

            Assert.That(oneChip.AverageLatencyMs, Is.EqualTo(100.0).Within(0.1), "1 chip: 100 ms buffered");
            Assert.That(twoChips.AverageLatencyMs, Is.EqualTo(oneChip.AverageLatencyMs).Within(0.1),
                "the implied audio latency must not depend on chip count (the back-pressure high-water is fixed)");
        }

        // What waits in the sound device's own queue has left the ring but is not heard yet: the
        // engine keeps the sum at its target, so the delay does not grow with the queue.
        [Test]
        public void BufferedSamples_CountsTheDevicesQueue()
        {
            using SoundMixer mixer = new SoundMixer(44100, bufferSize: 256);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);
            for (int i = 0; i < 500; i++) mixer.PushSample(chip, 0.1f);
            DrainFrames(mixer, 200);
            mixer.DeviceBacklog = 200;

            Assert.That(mixer.BufferedSamples, Is.EqualTo(500));
        }

        // Two chips do not push at the same moment: only what both have can be played whole.
        [Test]
        public void FramesReady_IsWhatTheChipWithTheFewestSamplesHas()
        {
            using SoundMixer mixer = new SoundMixer(44100, bufferSize: 256);
            Assert.That(mixer.FramesReady, Is.EqualTo(int.MaxValue), "no chip: silence is always ready");
            FakeSoundChip full = new FakeSoundChip();
            FakeSoundChip late = new FakeSoundChip();
            mixer.AddChip(full);
            mixer.AddChip(late);
            for (int i = 0; i < 500; i++) mixer.PushSample(full, 0.1f);
            for (int i = 0; i < 200; i++) mixer.PushSample(late, 0.1f);
            mixer.DeviceBacklog = 2048;
            Assert.That(mixer.FramesReady, Is.EqualTo(200));

            // The late one stops: after a gap of its own it no longer holds the other back.
            DrainFrames(mixer, 201);
            Assert.That(mixer.FramesReady, Is.EqualTo(299));

            full.SoundState.Muted = true;
            Assert.That(mixer.FramesReady, Is.Zero, "the only chip that is heard has nothing");
            late.SoundState.Muted = true;
            Assert.That(mixer.FramesReady, Is.EqualTo(int.MaxValue), "nobody is heard");
        }

        // The sound thread finds the ring empty while the machine puts a sample in. A sample it then
        // takes without counting it stays in BufferedSamples for ever, and the sound output believes
        // there is more to play than there is.
        [Test]
        public void BufferedSamples_StaysRight_WhileTheRingRunsEmptyAllTheTime()
        {
            const int Pushed = 3_000_000;
            using SoundMixer mixer = new SoundMixer(44100, bufferSize: 256);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);
            float[] block = new float[128];
            bool done = false;
            System.Threading.Thread machine = new System.Threading.Thread(() =>
            {
                for (int i = 0; i < Pushed; i++) mixer.PushSample(chip, 0.1f);
                System.Threading.Volatile.Write(ref done, true);
            });
            machine.Start();
            while (!System.Threading.Volatile.Read(ref done)) mixer.Render(block, 0, 64);
            machine.Join();
            for (int i = 0; i < 200; i++) mixer.Render(block, 0, 64);

            Assert.That(mixer.BufferedSamples, Is.Zero, "everything that was made has been played");
        }

        // Guard the clamp: consumed can momentarily exceed generated (an underrun read), and
        // BufferedSamples must never report a negative backlog to the host pacing logic.
        [Test]
        public void BufferedSamples_NeverNegative_OnUnderrun()
        {
            using SoundMixer mixer = new SoundMixer(44100, bufferSize: 256);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);
            mixer.PushSample(chip, 0.1f);     // 1 generated
            DrainFrames(mixer, 16);           // render past the single sample (underrun reads)
            Assert.That(mixer.BufferedSamples, Is.GreaterThanOrEqualTo(0), "backlog never goes negative");
        }

        // A queued 0.0 is a sample like any other: reading it is consumption, not an underrun.
        [Test]
        public void QueuedZeroSample_CountsAsConsumed_NotUnderrun()
        {
            using SoundMixer mixer = new SoundMixer(44100, bufferSize: 256);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);
            mixer.PushSample(chip, 0.0f);
            DrainFrames(mixer, 1);
            Assert.That(mixer.UnderrunCount, Is.EqualTo(0));
            Assert.That(mixer.SamplesConsumed, Is.EqualTo(1));
            Assert.That(mixer.BufferedSamples, Is.EqualTo(0));
        }

        // Render frameCount stereo frames from the mixer, advancing its consumed counter.
        private static void DrainFrames(SoundMixer mixer, int frameCount)
        {
            float[] buffer = new float[frameCount * 2];
            mixer.Render(buffer, 0, frameCount);
        }

        [Test]
        public void RemoveChip_DropsFromRegistry()
        {
            using SoundMixer mixer = new SoundMixer(44100, 128);
            FakeSoundChip chip = new FakeSoundChip();
            mixer.AddChip(chip);
            bool removed = mixer.RemoveChip(chip);
            Assert.That(removed, Is.True);
            Assert.That(mixer.ChipCount, Is.EqualTo(0));
        }

        // ── Minimal fake chip to drive the mixer ───────────────────────────
        private sealed class FakeSoundChip : ISoundChip
        {
            public SoundChipState SoundState { get; } = new SoundChipState();
            public int ConfiguredSampleRate { get; private set; }
            public void SetSampleRate(int hz) { ConfiguredSampleRate = hz; }
            public void Reset() { }
            public int Render(float[] buffer, int offset, int length) => length;
            public void RegisterWithSoundMixer(ISoundMixer mixer) => SoundState.RegisterWithSoundMixer(mixer);
        }
    }
}
