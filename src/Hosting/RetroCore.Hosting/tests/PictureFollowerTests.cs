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
    /// <see cref="PictureFollower"/>: how far a frame runs to end just after a picture.
    /// </summary>
    [TestFixture]
    public class PictureFollowerTests
    {
        /// <summary>The ticks of a picture: a PAL C64's.</summary>
        private const long Picture = 19_656;

        /// <summary>The ticks of a frame of a sixtieth of a second at the C64's clock.</summary>
        private const long Frame = 16_421;

        /// <summary>How far after the picture's end a frame ends.</summary>
        private const long Margin = Picture / 256;

        /// <summary>
        /// With no picture, or only one, there is nothing to go by.
        /// </summary>
        [Test]
        public void BeforeTwoPictures_SaysNothing()
        {
            PictureFollower follower = Started();
            Assert.That(follower.TicksToRun(1000, Frame), Is.EqualTo(0));

            follower.PictureDone(500_000);
            Assert.That(follower.TicksToRun(500_100, Frame), Is.EqualTo(0));
        }

        /// <summary>
        /// From anywhere in a picture the frame runs to just after its end.
        /// </summary>
        [Test]
        public void InsideAPicture_RunsToJustAfterItsEnd()
        {
            PictureFollower follower = Following();

            Assert.That(follower.TicksToRun(Margin, Frame), Is.EqualTo(Picture));
            Assert.That(follower.TicksToRun(10_000, Frame), Is.EqualTo(Picture + Margin - 10_000));
        }

        /// <summary>
        /// A frame as long as several pictures (a high speed setting) ends after the last that fits.
        /// </summary>
        [Test]
        public void LongFrame_HoldsSeveralPictures()
        {
            Assert.That(Following().TicksToRun(Margin, 10 * Frame), Is.EqualTo(8 * Picture));
        }

        /// <summary>
        /// A picture's end far away (a low speed setting) is not waited for in one frame.
        /// </summary>
        [Test]
        public void ShortFrame_ReachesThePictureInSteps()
        {
            PictureFollower follower = Following();
            long frame = Picture / 4;

            Assert.That(follower.TicksToRun(Margin, frame), Is.EqualTo(frame));
            Assert.That(follower.TicksToRun(Picture - 100, frame), Is.EqualTo(100 + Margin));
        }

        /// <summary>
        /// When the pictures stop, the frame goes back to its usual length.
        /// </summary>
        [Test]
        public void PicturesStopped_SaysNothing()
        {
            Assert.That(Following().TicksToRun((2 * Picture) + 1, Frame), Is.EqualTo(0));
        }

        /// <summary>
        /// Two signals too close or too far apart are not taken for the time of a picture.
        /// </summary>
        /// <param name="ticksApart">The ticks between them.</param>
        [TestCase(100)]
        [TestCase(900_000)]
        public void OddSignals_AreNotBelieved(long ticksApart)
        {
            PictureFollower follower = Following();
            follower.PictureDone(ticksApart);

            Assert.That(follower.TicksToRun(ticksApart + 10, Frame), Is.EqualTo(0));
        }

        /// <summary>Makes a follower for the C64's clock that has seen nothing.</summary>
        /// <returns>The follower.</returns>
        private static PictureFollower Started()
        {
            PictureFollower follower = new PictureFollower();
            follower.Restart(985_248 / 200, 985_248 / 20);
            return follower;
        }

        /// <summary>Makes a follower that has seen two pictures, the last at tick 0.</summary>
        /// <returns>The follower.</returns>
        private static PictureFollower Following()
        {
            PictureFollower follower = Started();
            follower.PictureDone(-Picture);
            follower.PictureDone(0);
            return follower;
        }
    }
}
