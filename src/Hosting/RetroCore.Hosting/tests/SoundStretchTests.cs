//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// <see cref="SoundStretch"/> with a sound device and a computer that are only numbers.
    /// </summary>
    [TestFixture]
    public class SoundStretchTests
    {
        /// <summary>The samples the buffer should hold.</summary>
        private const int Target = 3072;

        /// <summary>The device's samples for each millisecond.</summary>
        private const double SamplesPerMs = 44.1;

        /// <summary>The length of a frame of the machine, in milliseconds.</summary>
        private const double FrameMs = 20.0;

        /// <summary>
        /// On a computer that is too slow the buffer never runs empty, and the pitch settles at the speed
        /// reached.
        /// </summary>
        /// <param name="reached">The part of its speed the machine reaches.</param>
        [TestCase(0.95)]
        [TestCase(0.85)]
        [TestCase(0.60)]
        public void SlowComputer_KeepsTheBufferAndASteadyPitch(double reached)
        {
            SoundStretch stretch = new SoundStretch();
            double buffered = Target;
            double speed = 1.0;
            double lowest = Target;
            double least = 1.0;
            double most = 0.0;
            for (int frame = 0; frame < 1500; frame++)
            {
                double wall = FrameMs / reached;
                buffered += (FrameMs * SamplesPerMs / speed) - (wall * SamplesPerMs);
                lowest = Math.Min(lowest, buffered);
                speed = stretch.Next(FrameMs, wall, (int)Math.Max(0.0, buffered), Target);
                if (frame >= 500)
                {
                    least = Math.Min(least, speed);
                    most = Math.Max(most, speed);
                }
            }

            Assert.That(lowest, Is.GreaterThan(400.0), "samples left when the buffer was lowest");
            Assert.That(least, Is.EqualTo(reached).Within(0.01), "lowest pitch after 10 seconds");
            Assert.That(most, Is.EqualTo(reached).Within(0.01), "highest pitch after 10 seconds");
        }

        /// <summary>A computer that is fast enough plays the sound unchanged.</summary>
        [Test]
        public void FastEnough_ChangesNothing()
        {
            SoundStretch stretch = new SoundStretch();
            for (int frame = 0; frame < 500; frame++)
            {
                // The engine follows the device with frames up to half a percent off.
                double wall = FrameMs * (frame % 2 == 0 ? 1.005 : 0.995);
                Assert.That(stretch.Next(FrameMs, wall, (Target * 3 / 4) + (frame % 500), Target), Is.EqualTo(1.0), "frame " + frame);
            }
        }

        /// <summary>
        /// Frames of uneven length on a computer that is fast enough change nothing, also with a full
        /// buffer. The engine then waits a little longer; taken for slowness, that made more samples,
        /// a fuller buffer and longer waits until samples were dropped (C128 at 50 %, 2026-12-27).
        /// </summary>
        /// <param name="buffered">Samples in the buffer.</param>
        [TestCase(Target * 2)]
        [TestCase(Target)]
        [TestCase(Target * 6 / 10)]
        public void UnevenFrames_ChangeNothing(int buffered)
        {
            SoundStretch stretch = new SoundStretch();
            for (int frame = 0; frame < 500; frame++)
            {
                double wall = 40.2 + (frame % 2 == 0 ? 6.0 : -6.0);
                Assert.That(stretch.Next(40.0, wall, buffered, Target), Is.EqualTo(1.0), "frame " + frame);
            }
        }

        /// <summary>After one stop of the computer the pitch is normal as soon as the buffer is full.</summary>
        [Test]
        public void OneStop_IsForgottenWhenTheBufferIsFull()
        {
            SoundStretch stretch = new SoundStretch();
            stretch.Next(FrameMs, FrameMs, Target, Target);
            stretch.Next(FrameMs, 200.0, 0, Target);
            Assert.That(stretch.Next(FrameMs, 2.0, Target, Target), Is.EqualTo(1.0));
        }

        /// <summary>The sound is never played below half its speed.</summary>
        [Test]
        public void VerySlowComputer_StopsAtHalf()
        {
            SoundStretch stretch = new SoundStretch();
            double speed = 1.0;
            for (int frame = 0; frame < 100; frame++) speed = stretch.Next(FrameMs, FrameMs * 5.0, 0, Target);
            Assert.That(speed, Is.EqualTo(SoundStretch.Slowest));
        }
    }
}
