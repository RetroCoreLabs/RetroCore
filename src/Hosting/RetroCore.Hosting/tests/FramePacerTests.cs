//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// <see cref="FramePacer"/>: frames keep their time added up, stalls are not chased for ever, and
    /// the sound buffer pulls a frame longer or shorter by a little only. All times are made up.
    /// </summary>
    [TestFixture]
    public class FramePacerTests
    {
        /// <summary>One frame at 60 frames a second, in milliseconds.</summary>
        private const double FrameMs = 1000.0 / 60.0;

        /// <summary>
        /// Every wait ends 0.7 ms late; after 6000 frames the machine is still at its 100 seconds, not
        /// 4.2 seconds behind.
        /// </summary>
        [Test]
        public void LateWaits_DoNotAddUp()
        {
            FramePacer pacer = new FramePacer();
            double now = 0.0;
            for (int i = 0; i < 6000; i++)
            {
                double start = now;
                now += 5.0;
                now += pacer.NextWait(start, now, FrameMs) + 0.7;
            }

            Assert.That(now, Is.EqualTo(100_000.0 + 0.7).Within(0.01));
        }

        /// <summary>
        /// A frame that took 40 ms is followed by frames without a wait until the time is made up.
        /// </summary>
        [Test]
        public void ShortStall_IsMadeUp()
        {
            FramePacer pacer = new FramePacer();

            Assert.That(pacer.NextWait(0.0, 40.0, 10.0), Is.EqualTo(0.0));
            Assert.That(pacer.NextWait(40.0, 41.0, 10.0), Is.EqualTo(0.0));
            Assert.That(pacer.NextWait(41.0, 42.0, 10.0), Is.EqualTo(0.0));
            Assert.That(pacer.NextWait(42.0, 43.0, 10.0), Is.EqualTo(0.0));
            Assert.That(pacer.NextWait(43.0, 44.0, 10.0), Is.EqualTo(6.0).Within(1e-9));
        }

        /// <summary>
        /// After a stall longer than the limit the machine goes on from now instead of racing.
        /// </summary>
        [Test]
        public void LongStall_IsAccepted()
        {
            FramePacer pacer = new FramePacer();

            Assert.That(pacer.NextWait(0.0, 10.0 + FramePacer.MaxBehindMs + 1.0, 10.0), Is.EqualTo(0.0));
            Assert.That(pacer.NextWait(111.0, 112.0, 10.0), Is.EqualTo(9.0).Within(1e-9));
        }

        /// <summary>
        /// After a restart the next frame is counted from its own start.
        /// </summary>
        [Test]
        public void Restart_CountsFromTheNextFrame()
        {
            FramePacer pacer = new FramePacer();
            pacer.NextWait(0.0, 1.0, 10.0);
            pacer.Restart();

            Assert.That(pacer.NextWait(500.0, 503.0, 10.0), Is.EqualTo(7.0).Within(1e-9));
        }

        /// <summary>
        /// The buffer at its target leaves the frame alone; full or empty changes it by half a percent
        /// at most, in the direction that brings the buffer back.
        /// </summary>
        /// <param name="buffered">Samples waiting.</param>
        /// <param name="expected">The frame's length for a frame of 1000.</param>
        [TestCase(3072, 1000.0)]
        [TestCase(3379, 1001.0)]
        [TestCase(8192, 1005.0)]
        [TestCase(0, 995.0)]
        public void FollowSound_ChangesTheFrameByALittle(int buffered, double expected)
        {
            Assert.That(FramePacer.FollowSound(1000.0, buffered, 3072), Is.EqualTo(expected).Within(0.01));
        }
    }
}
