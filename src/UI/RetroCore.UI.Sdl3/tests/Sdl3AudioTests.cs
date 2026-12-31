//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Hosting;
using RetroCore.Hosting.Abstractions;
using SDL3;

namespace RetroCore.UI.Sdl3.Tests
{
    /// <summary>
    /// The sound output and the recording devices, on SDL's own silent device: no sound card is used.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class Sdl3AudioTests
    {
        private const int DeadlineMs = 10000;

        /// <summary>Chooses SDL's silent sound device before SDL's sound part starts.</summary>
        [OneTimeSetUp]
        public void ChooseTheSilentDevice()
        {
            SDL.SetHint(SDL.Hints.AudioDriver, "dummy");
        }

        /// <summary>What the machine has goes to SDL; silence only when the device would run dry.</summary>
        [TestCase(2048, 5000, 0, TestName = "FramesToHandOver_SdlIsFull_None")]
        [TestCase(1792, 5000, 256, TestName = "FramesToHandOver_Room_OneBlock")]
        [TestCase(1792, 255, 0, TestName = "FramesToHandOver_RoomButNoWholeBlock_Waits")]
        [TestCase(500, 100, 100, TestName = "FramesToHandOver_NearlyDry_OnlyWhatTheMachineHas")]
        [TestCase(500, 0, 12, TestName = "FramesToHandOver_NearlyDryAndNothingReady_SilenceForTheDevicesNextTake")]
        [TestCase(0, 0, 256, TestName = "FramesToHandOver_Dry_NeverMoreThanABlock")]
        [TestCase(512, 0, 0, TestName = "FramesToHandOver_EnoughForTheDevicesNextTake_NoSilence")]
        public void FramesToHandOver(int waiting, int ready, int expected)
        {
            Assert.That(Sdl3AudioOutput.FramesToHandOver(waiting, ready), Is.EqualTo(expected));
        }

        /// <summary>
        /// Enough sound waits in SDL to play on while .NET stands still, and the mixer counts it.
        /// </summary>
        [Test]
        public void Start_KeepsSoundWaitingInSdl_AndTellsTheMixer()
        {
            using SoundMixer mixer = new SoundMixer(Sdl3AudioOutput.OutputSampleRate, bufferSize: 512);
            SilentChip chip = new SilentChip();
            mixer.AddChip(chip);
            for (int i = 0; i < Sdl3AudioOutput.FramesAhead * 2; i++) mixer.PushSample(chip, 0.0f);
            AudioPump pump = new AudioPump();
            pump.SetMixer(mixer);
            using Sdl3AudioOutput output = new Sdl3AudioOutput();
            output.Start(pump);
            Assert.That(output.IsRunning, Is.True, output.LastError);

            Assert.That(SpinWait.SpinUntil(() => mixer.DeviceBacklog >= Sdl3AudioOutput.FramesAhead - Sdl3AudioOutput.FramesAtLeast, DeadlineMs), Is.True);

            output.Stop();
            Assert.That(mixer.DeviceBacklog, Is.Zero, "nothing waits in a stopped device");
            Assert.That(output.IsRunning, Is.False);
        }

        /// <summary>The device takes the samples, so the engine follows its clock.</summary>
        [Test]
        public void Start_PullsFromTheMixer()
        {
            CountingMixer mixer = new CountingMixer();
            AudioPump pump = new AudioPump();
            pump.SetMixer(mixer);
            using Sdl3AudioOutput output = new Sdl3AudioOutput();
            output.Start(pump);

            // More than SDL holds: it has played some of it.
            Assert.That(SpinWait.SpinUntil(() => Volatile.Read(ref mixer.Frames) > Sdl3AudioOutput.FramesAhead * 2, DeadlineMs), Is.True, output.LastError);
            Assert.That(pump.IsPulling(DeadlineMs), Is.True);
        }

        /// <summary>A computer without sound: no exception, and the reason can be shown.</summary>
        /// <remarks>First: SDL chooses the device once, and the recording test leaves its sound part on.</remarks>
        [Test]
        [Order(1)]
        public void Start_WithNoSoundSystem_SaysWhy()
        {
            SDL.SetHint(SDL.Hints.AudioDriver, "no-such-driver");
            try
            {
                using Sdl3AudioOutput output = new Sdl3AudioOutput();
                output.Start(new AudioPump());
                Assert.That(output.IsRunning, Is.False);
                Assert.That(output.LastError, Is.Not.Null.And.Not.Empty);

                Sdl3AudioInputs inputs = new Sdl3AudioInputs();
                Assert.That(inputs.Unavailable, Is.Not.Null);
                Assert.That(inputs.DeviceNames(), Is.Empty);
            }
            finally
            {
                SDL.SetHint(SDL.Hints.AudioDriver, "dummy");
            }
        }

        /// <summary>The recording devices are found with no sound output running, and one records.</summary>
        [Test]
        public void Inputs_StartSdlThemselves_AndRecord()
        {
            Sdl3AudioInputs inputs = new Sdl3AudioInputs();
            Assert.That(inputs.Unavailable, Is.Null);
            Assert.That(inputs.DeviceNames(), Is.Not.Empty);
            Assert.That(inputs.TryOpen("no such device", out IAudioInputDevice? none, out string? problem), Is.False);
            Assert.That(none, Is.Null);
            Assert.That(problem, Does.Contain("no such device"));

            Assert.That(inputs.TryOpen(inputs.DeviceNames()[0], out IAudioInputDevice? device, out problem), Is.True, problem);
            int samples = 0;
            using (device)
            {
                device!.Start((block, count) => Interlocked.Add(ref samples, count));
                Assert.That(SpinWait.SpinUntil(() => Volatile.Read(ref samples) > 0, DeadlineMs), Is.True, device.LastError);
            }
        }

        // A sound chip for a mixer that is fed by hand.
        private sealed class SilentChip : ISoundChip
        {
            public SoundChipState SoundState { get; } = new SoundChipState();

            public void SetSampleRate(int hz)
            {
            }

            public void Reset()
            {
            }

            public int Render(float[] buffer, int offset, int length) => length;

            public void RegisterWithSoundMixer(ISoundMixer mixer) => SoundState.RegisterWithSoundMixer(mixer);
        }

        // Counts the frames it is asked for.
        private sealed class CountingMixer : ISoundMixer
        {
            public long Frames;

            public int SampleRate => Sdl3AudioOutput.OutputSampleRate;

            public void SetRunSpeed(double speed)
            {
            }

            public void PushSample(ISoundChip chip, float sample)
            {
            }

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
                Interlocked.Add(ref Frames, frameCount);
            }
        }
    }
}
