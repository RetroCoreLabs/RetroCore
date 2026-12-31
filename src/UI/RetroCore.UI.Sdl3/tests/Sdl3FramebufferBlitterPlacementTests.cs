//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.UI.Sdl3.Tests
{
    /// <summary>
    /// Where the SDL3 host draws a framebuffer in its window: centred, whole, integer-scaled when
    /// it fits and scaled down to fit when it does not.
    /// </summary>
    [TestFixture]
    public class Sdl3FramebufferBlitterPlacementTests
    {
        [Test]
        public void SmallFrame_GetsTheLargestWholeScale_Centred()
        {
            // A 320x200 screen in the 960x600 start window: 3x exactly, no border.
            Sdl3FramebufferBlitter.ComputeDestination(960, 600, 320, 200, out int x, out int y, out int w, out int h);
            Assert.That((x, y, w, h), Is.EqualTo((0, 0, 960, 600)));

            // A 512x384 screen: 1x, centred with a border on every side.
            Sdl3FramebufferBlitter.ComputeDestination(960, 600, 512, 384, out x, out y, out w, out h);
            Assert.That((x, y, w, h), Is.EqualTo((224, 108, 512, 384)));
        }

        [Test]
        public void FrameLargerThanTheWindow_IsShrunkToFit_NotCropped()
        {
            // The RISC-V desktop, 1280x800, in the 960x600 start window. It used to be drawn at
            // 1x from (-160, -100), so only its middle 960x600 showed.
            Sdl3FramebufferBlitter.ComputeDestination(960, 600, 1280, 800, out int x, out int y, out int w, out int h);
            Assert.That((x, y, w, h), Is.EqualTo((0, 0, 960, 600)));
        }

        [Test]
        public void FrameLargerThanTheWindow_KeepsItsAspect()
        {
            // 1280x800 (16:10) in a square 600x600 window: the width is the tighter fit.
            Sdl3FramebufferBlitter.ComputeDestination(600, 600, 1280, 800, out int x, out int y, out int w, out int h);
            Assert.That((x, y, w, h), Is.EqualTo((0, 112, 600, 375)));

            // A tall 800x1280 frame in a 960x600 window: the height is the tighter fit.
            Sdl3FramebufferBlitter.ComputeDestination(960, 600, 800, 1280, out x, out y, out w, out h);
            Assert.That((x, y, w, h), Is.EqualTo((292, 0, 375, 600)));
        }

        [Test]
        public void FrameWiderButNotTallerThanTheWindow_IsShrunk()
        {
            // Only one side too large is still too large: the whole frame must show.
            Sdl3FramebufferBlitter.ComputeDestination(960, 600, 1152, 450, out int x, out int y, out int w, out int h);
            Assert.That(w, Is.LessThanOrEqualTo(960));
            Assert.That(h, Is.LessThanOrEqualTo(600));
            Assert.That(x, Is.GreaterThanOrEqualTo(0));
            Assert.That(y, Is.GreaterThanOrEqualTo(0));
            Assert.That((x, y, w, h), Is.EqualTo((0, 112, 960, 375)));
        }

        /// <summary>
        /// The TDV 2200 picture (720x350, doubled both ways) on a 1920x1032 screen space opens at
        /// 1440x700: scale 1 of the doubled picture, the same scale across and down.
        /// </summary>
        [Test]
        public void WindowSize_TdvPicture_OpensAtWholeScale()
        {
            Sdl3FramebufferBlitter.ComputeWindowSize(1440, 700, 1904, 984, out int w, out int h);
            Assert.That((w, h), Is.EqualTo((1440, 700)));
        }

        /// <summary>
        /// A small picture gets the largest whole-number scale that fits.
        /// </summary>
        [Test]
        public void WindowSize_SmallPicture_TakesLargestWholeScaleThatFits()
        {
            Sdl3FramebufferBlitter.ComputeWindowSize(320, 200, 1904, 984, out int w, out int h);
            Assert.That((w, h), Is.EqualTo((1280, 800)));
        }

        /// <summary>
        /// A picture larger than the space keeps its own size rather than a fraction of it.
        /// </summary>
        [Test]
        public void WindowSize_PictureLargerThanSpace_KeepsScaleOne()
        {
            Sdl3FramebufferBlitter.ComputeWindowSize(2304, 1800, 1904, 984, out int w, out int h);
            Assert.That((w, h), Is.EqualTo((2304, 1800)));
        }
}
}
