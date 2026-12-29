//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// Verifies the audio pump emits silence with no mixer and forwards to the mixer otherwise.
    /// </summary>
    [TestFixture]
    public sealed class AudioPumpTests
    {
        /// <summary>
        /// With no mixer set, Fill zero-fills the requested frames.
        /// </summary>
        [Test]
        public void Fill_WithNoMixer_ProducesSilence()
        {
            AudioPump pump = new AudioPump();
            float[] buffer = new float[8];
            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] = 0.5f;
            }

            pump.Fill(buffer, 4);

            for (int i = 0; i < 8; i++)
            {
                Assert.That(buffer[i], Is.EqualTo(0.0f));
            }
        }

        /// <summary>
        /// Silence is always ready; what waits in the device goes to the mixer's figures.
        /// </summary>
        [Test]
        public void SetDeviceBacklog_ReachesTheMixer()
        {
            AudioPump pump = new AudioPump();
            pump.SetDeviceBacklog(100);
            Assert.That(pump.FramesReady, Is.EqualTo(int.MaxValue), "no mixer");

            using RetroCore.Chips.Base.SoundMixer mixer = new RetroCore.Chips.Base.SoundMixer(44100, bufferSize: 512);
            pump.SetMixer(mixer);
            pump.SetDeviceBacklog(100);
            Assert.That(mixer.DeviceBacklog, Is.EqualTo(100));
            Assert.That(pump.FramesReady, Is.EqualTo(mixer.FramesReady));
        }

        /// <summary>
        /// With a mixer set, Fill forwards the render request to that mixer.
        /// </summary>
        [Test]
        public void Fill_WithMixer_ForwardsToMixer()
        {
            AudioPump pump = new AudioPump();
            CountingMixer mixer = new CountingMixer();
            pump.SetMixer(mixer);

            float[] buffer = new float[8];
            pump.Fill(buffer, 4);

            Assert.That(mixer.RenderCalls, Is.EqualTo(1));
            Assert.That(mixer.LastFrameCount, Is.EqualTo(4));
            // The counting mixer writes 1.0 into every sample it renders.
            Assert.That(buffer[0], Is.EqualTo(1.0f));
            Assert.That(buffer[7], Is.EqualTo(1.0f));
        }

        /// <summary>
        /// Clearing the mixer returns the pump to silence.
        /// </summary>
        [Test]
        public void Fill_AfterClearingMixer_ProducesSilence()
        {
            AudioPump pump = new AudioPump();
            pump.SetMixer(new CountingMixer());
            pump.SetMixer(null);

            float[] buffer = new float[4];
            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] = 0.9f;
            }

            pump.Fill(buffer, 2);

            for (int i = 0; i < 4; i++)
            {
                Assert.That(buffer[i], Is.EqualTo(0.0f));
            }
        }

        /// <summary>
        /// Minimal test double that records Render calls and fills the buffer with a marker value.
        /// </summary>
        private sealed class CountingMixer : ISoundMixer
        {
            /// <summary>Number of times <see cref="Render"/> was invoked.</summary>
            public int RenderCalls;

            /// <summary>Frame count from the most recent <see cref="Render"/> call.</summary>
            public int LastFrameCount;

            /// <summary>
            /// Gets the mixer sample rate.
            /// </summary>
            /// <value>
            /// A fixed 44100 Hz for the test double.
            /// </value>
            public int SampleRate
            {
                get { return 44100; }
            }

            /// <summary>
            /// Ignores pushed samples; the test double only verifies <see cref="Render"/> forwarding.
            /// </summary>
            /// <param name="chip">
            /// Originating sound chip (unused).
            /// </param>
            /// <param name="sample">
            /// Pushed mono sample (unused).
            /// </param>
            public void PushSample(ISoundChip chip, float sample)
            {
            }

            /// <summary>
            /// Records the call and writes a marker value (1.0) into every rendered sample.
            /// </summary>
            /// <param name="outputBuffer">
            /// Destination buffer.
            /// </param>
            /// <param name="offset">
            /// Start offset in <paramref name="outputBuffer"/>.
            /// </param>
            /// <param name="frameCount">
            /// Number of stereo frames to render.
            /// </param>
            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
                RenderCalls++;
                LastFrameCount = frameCount;
                int samples = frameCount * 2;
                for (int i = 0; i < samples; i++)
                {
                    outputBuffer[offset + i] = 1.0f;
                }
            }
        }
    }
}
