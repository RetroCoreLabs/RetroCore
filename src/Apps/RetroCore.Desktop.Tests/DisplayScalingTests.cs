//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Desktop.Controls;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// How much of the window a machine's picture actually covers.
    /// </summary>
    /// <remarks>
    /// <para><b>The report these come from</b></para>
    /// 2026-09-09: full screen left the Macintosh drawn small with the rest of the screen empty,
    /// while other machines filled it. Two separate causes, both checked here — whole-number
    /// scaling leaving up to a full step unused, and the compact Macintosh declaring a
    /// pixel-aspect factor it does not need, which ate the headroom that scaling needed.
    /// </remarks>
    [TestFixture]
    public class DisplayScalingTests
    {
        /// <summary>A 1920x1080 screen, where the fault was reported.</summary>
        private const double ScreenWidth = 1920.0;

        /// <summary>Height of that screen.</summary>
        private const double ScreenHeight = 1080.0;

        /// <summary>How much of the screen area the drawn image covers.</summary>
        /// <param name="sourceWidth">Framebuffer width.</param>
        /// <param name="sourceHeight">Framebuffer height.</param>
        /// <param name="xFactor">Horizontal aspect factor.</param>
        /// <param name="yFactor">Vertical aspect factor.</param>
        /// <param name="mode">Scaling mode.</param>
        /// <returns>Covered fraction of the screen, 0 to 1.</returns>
        private static double Coverage(int sourceWidth, int sourceHeight, int xFactor, int yFactor,
                                       DisplayScalingMode mode)
        {
            DisplayScaling.Compute(sourceWidth, sourceHeight, xFactor, yFactor,
                                   ScreenWidth, ScreenHeight, mode,
                                   out double scaleX, out double scaleY, out _, out _);
            return (sourceWidth * scaleX * sourceHeight * scaleY) / (ScreenWidth * ScreenHeight);
        }

        /// <summary>
        /// The compact Macintosh's old 2x2 factor is what stranded it at one step.
        /// </summary>
        /// <remarks>
        /// 512x342 doubled is 1024x684. Doubling THAT needs 2048x1368, wider than the screen, so
        /// whole-number scaling could not go past one step and the machine was drawn at 1024x684
        /// inside a 1920x1080 window. With the factor at 1x1 — which is the truth, the Macintosh
        /// has square pixels — the same machine reaches three.
        /// </remarks>
        [Test]
        public void TheCompactMacsOldAspectFactor_StrandedItAtOneStep()
        {
            DisplayScaling.Compute(512, 342, 2, 2, ScreenWidth, ScreenHeight,
                                   DisplayScalingMode.Integer,
                                   out double oldScaleX, out _, out _, out _);
            DisplayScaling.Compute(512, 342, 1, 1, ScreenWidth, ScreenHeight,
                                   DisplayScalingMode.Integer,
                                   out double newScaleX, out _, out _, out _);

            Assert.That(oldScaleX, Is.EqualTo(2.0),
                "with the 2x2 factor the picture was only twice its native width — one scaling "
                + "step, all of it coming from the factor itself.");
            Assert.That(newScaleX, Is.EqualTo(3.0),
                "with square pixels declared honestly the same machine reaches three times "
                + "native, which is what fills the screen.");
        }

        /// <summary>
        /// Fixing the factor makes the compact Macintosh cover much more of the screen.
        /// </summary>
        [Test]
        public void FixingTheFactor_CoversMuchMoreOfTheScreen()
        {
            double before = Coverage(512, 342, 2, 2, DisplayScalingMode.Integer);
            double after = Coverage(512, 342, 1, 1, DisplayScalingMode.Integer);

            Assert.That(before, Is.LessThan(0.36),
                "the reported state: barely a third of the screen used.");
            Assert.That(after, Is.GreaterThan(0.75),
                "after the fix it should cover most of the screen; it covers "
                + after.ToString("P0") + ".");
        }

        /// <summary>
        /// Whole-number scaling still leaves space unused, which is what fill is for.
        /// </summary>
        /// <remarks>
        /// The IIci is 640x480 with square pixels and nothing wrong with its declaration. Three
        /// steps would need 1440 vertical pixels and the screen has 1080, so it stops at two and
        /// leaves a border. That is the honest cost of sharp pixels, and the reason the mode is
        /// offered rather than chosen for the user.
        /// </remarks>
        [Test]
        public void EvenWithAnHonestFactor_IntegerScalingLeavesABorder()
        {
            DisplayScaling.Compute(640, 480, 1, 1, ScreenWidth, ScreenHeight,
                                   DisplayScalingMode.Integer,
                                   out double scaleX, out _, out double offsetX, out double offsetY);

            Assert.That(scaleX, Is.EqualTo(2.0), "three steps would need more height than the screen has.");
            Assert.That(offsetX, Is.GreaterThan(0.0), "there is space left over horizontally.");
            Assert.That(offsetY, Is.GreaterThan(0.0), "and vertically.");
        }

        /// <summary>
        /// Fill reaches the edge on the tighter axis.
        /// </summary>
        [Test]
        public void FillTouchesTheEdgeOnTheTighterAxis()
        {
            DisplayScaling.Compute(640, 480, 1, 1, ScreenWidth, ScreenHeight,
                                   DisplayScalingMode.Fill,
                                   out double scaleX, out double scaleY,
                                   out double offsetX, out double offsetY);

            Assert.That(480.0 * scaleY, Is.EqualTo(ScreenHeight).Within(0.001),
                "a 4:3 machine on a 16:9 screen is limited by height, so it should reach top and "
                + "bottom exactly.");
            Assert.That(offsetY, Is.EqualTo(0.0).Within(0.001), "and sit flush vertically.");
            Assert.That(offsetX, Is.GreaterThan(0.0),
                "with space left and right, which is correct — filling must not distort.");
            Assert.That(scaleX, Is.EqualTo(scaleY).Within(0.001),
                "both axes must scale together or the picture is stretched out of shape.");
        }

        /// <summary>
        /// Fill keeps the shape of a machine with non-square pixels.
        /// </summary>
        /// <remarks>
        /// The aspect factor is a property of the machine, not of the window, so it must survive
        /// filling. A 1024x256 source at 1x2 is a 1024x512 picture and must stay 2:1.
        /// </remarks>
        [Test]
        public void FillKeepsANonSquarePixelMachineInShape()
        {
            DisplayScaling.Compute(1024, 256, 1, 2, ScreenWidth, ScreenHeight,
                                   DisplayScalingMode.Fill,
                                   out double scaleX, out double scaleY, out _, out _);

            double drawnWidth = 1024 * scaleX;
            double drawnHeight = 256 * scaleY;

            Assert.That(drawnWidth / drawnHeight, Is.EqualTo(2.0).Within(0.001),
                "the drawn picture must keep the 2:1 shape the aspect factor gives it.");
        }

        /// <summary>
        /// A window smaller than the machine shows the whole picture, made smaller, in its right shape.
        /// </summary>
        /// <param name="mode">How the picture is fitted.</param>
        /// <param name="yFactor">Vertical factor.</param>
        /// <param name="boundsWidth">Available width.</param>
        /// <param name="boundsHeight">Available height.</param>
        /// <param name="wantedX">The scale wanted across.</param>
        [TestCase(DisplayScalingMode.Integer, 1, 320.0, 240.0, 0.5)]
        [TestCase(DisplayScalingMode.Fill, 1, 320.0, 240.0, 0.5)]
        [TestCase(DisplayScalingMode.Integer, 1, 639.0, 480.0, 639.0 / 640.0)]
        [TestCase(DisplayScalingMode.Integer, 1, 640.0, 480.0, 1.0)]
        [TestCase(DisplayScalingMode.Integer, 2, 640.0, 480.0, 0.5)]
        public void AWindowSmallerThanTheMachine_ShowsTheWholePicture(
            DisplayScalingMode mode, int yFactor, double boundsWidth, double boundsHeight, double wantedX)
        {
            Assert.That(DisplayScaling.Compute(640, 480, 1, yFactor, boundsWidth, boundsHeight, mode,
                            out double scaleX, out double scaleY, out double offsetX, out double offsetY),
                        Is.True);
            Assert.That(scaleX, Is.EqualTo(wantedX).Within(0.0001));
            Assert.That(scaleY, Is.EqualTo(wantedX * yFactor).Within(0.0001), "the shape stays");
            Assert.That(offsetX, Is.GreaterThanOrEqualTo(0.0), "nothing cut off at the left");
            Assert.That(offsetY, Is.GreaterThanOrEqualTo(0.0), "nothing cut off at the top");
        }

        /// <summary>
        /// A text machine declared 2x2 in a window too small for that is drawn at its native size, whole:
        /// the left part of its lines was cut off. The shape of the pixels stays.
        /// </summary>
        /// <param name="xFactor">Horizontal factor.</param>
        /// <param name="yFactor">Vertical factor.</param>
        /// <param name="wantedX">The scale wanted across.</param>
        /// <param name="wantedY">The scale wanted down.</param>
        [TestCase(2, 2, 1.0, 1.0)]
        [TestCase(2, 4, 1.0, 2.0)]
        [TestCase(3, 3, 1.0, 1.0)]
        public void AWindowTooSmallForTheFactors_ShowsTheWholePicture(int xFactor, int yFactor, double wantedX, double wantedY)
        {
            Assert.That(DisplayScaling.Compute(640, 300, xFactor, yFactor, 860.0, 620.0, DisplayScalingMode.Integer,
                            out double scaleX, out double scaleY, out double offsetX, out double offsetY),
                        Is.True);
            Assert.That(scaleX, Is.EqualTo(wantedX).Within(0.001));
            Assert.That(scaleY, Is.EqualTo(wantedY).Within(0.001));
            Assert.That(offsetX, Is.GreaterThanOrEqualTo(0.0), "nothing cut off at the left");
            Assert.That(offsetY, Is.GreaterThanOrEqualTo(0.0), "nothing cut off at the top");
        }

        /// <summary>
        /// Nothing to draw is reported rather than divided by.
        /// </summary>
        /// <param name="sourceWidth">Framebuffer width.</param>
        /// <param name="sourceHeight">Framebuffer height.</param>
        /// <param name="boundsWidth">Available width.</param>
        /// <param name="boundsHeight">Available height.</param>
        [TestCase(0, 480, 800.0, 600.0)]
        [TestCase(640, 0, 800.0, 600.0)]
        [TestCase(640, 480, 0.0, 600.0)]
        [TestCase(640, 480, 800.0, 0.0)]
        public void WithNothingToDraw_ItSaysSoInsteadOfDividing(
            int sourceWidth, int sourceHeight, double boundsWidth, double boundsHeight)
        {
            Assert.That(DisplayScaling.Compute(sourceWidth, sourceHeight, 1, 1,
                            boundsWidth, boundsHeight, DisplayScalingMode.Integer,
                            out _, out _, out _, out _),
                        Is.False);
        }
    }
}
