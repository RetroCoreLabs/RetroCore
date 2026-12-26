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
    /// Mapping a host position onto a guest pixel, at the edges where it matters.
    /// </summary>
    /// <remarks>
    /// <para><b>Why the edges</b></para>
    /// Reported 2026-09-09: with the window maximised the pointer seemed to reach the right-hand
    /// side of the Macintosh screen when the mouse was only halfway across. This mapping decides
    /// that, and until now nothing exercised it — it could only be reached by realising a window
    /// and moving a real mouse.
    ///
    /// <para>So the cases here are the far edges at several scales, which is exactly where a wrong
    /// divisor shows up and where the middle of the image would not.</para>
    /// </remarks>
    [TestFixture]
    public class GuestPixelMappingTests
    {
        /// <summary>
        /// The left edge of the drawn image is guest pixel zero, at any scale.
        /// </summary>
        /// <param name="scale">Control pixels per guest pixel.</param>
        [TestCase(1.0)]
        [TestCase(2.0)]
        [TestCase(3.0)]
        public void TheLeftEdgeOfTheImage_IsPixelZero(double scale)
        {
            Assert.That(GuestPixelMapping.ToGuestPixel(controlPosition: 0.0, drawOffset: 0.0, renderScale: scale),
                Is.Zero);
        }

        /// <summary>
        /// The last control pixel of the image maps to the last guest pixel, not past it.
        /// </summary>
        /// <param name="scale">Control pixels per guest pixel.</param>
        /// <remarks>
        /// This is the reported symptom stated as arithmetic. A 640-wide guest drawn at scale
        /// covers 640*scale control pixels; the final one must be guest pixel 639. Were the
        /// divisor half what it should be, it would read 1279 — the pointer would appear to leave
        /// the screen halfway across.
        /// </remarks>
        [TestCase(1.0)]
        [TestCase(2.0)]
        [TestCase(3.0)]
        [TestCase(4.0)]
        public void TheLastPixelOfTheImage_IsTheLastGuestPixel(double scale)
        {
            const int GuestWidth = 640;
            double lastControlPixel = (GuestWidth * scale) - 1.0;

            int guest = GuestPixelMapping.ToGuestPixel(lastControlPixel, drawOffset: 0.0, renderScale: scale);

            Assert.That(guest, Is.EqualTo(GuestWidth - 1),
                "at scale " + scale + " the right-hand edge of the image mapped to " + guest
                + " instead of " + (GuestWidth - 1) + ". A guest pixel reached too early is the "
                + "pointer appearing to leave the screen before the mouse does.");
        }

        /// <summary>
        /// A centred image has its offset removed before scaling.
        /// </summary>
        /// <remarks>
        /// The framebuffer is centred when the control is wider than the scaled image, so the
        /// empty space on the left is not part of the guest at all. Forgetting the offset shifts
        /// everything right by half the leftover.
        /// </remarks>
        [Test]
        public void ACentredImage_StartsAtItsOwnLeftEdge()
        {
            // 1920 wide control, 640 guest at scale 2 = 1280 drawn, so 320 either side.
            const double Offset = 320.0;

            Assert.That(GuestPixelMapping.ToGuestPixel(Offset, Offset, 2.0), Is.Zero,
                "the first pixel of the image must be guest pixel 0, whatever sits to its left.");
            Assert.That(GuestPixelMapping.ToGuestPixel(Offset + 1279.0, Offset, 2.0), Is.EqualTo(639),
                "the last pixel of the image must be the last guest pixel.");
        }

        /// <summary>
        /// A position in the empty space beside the image reads as off-screen.
        /// </summary>
        /// <remarks>
        /// The caller pins to the guest screen, and it can only do that if a position outside the
        /// image is reported as outside. Rounding toward zero would report the whole guest pixel
        /// immediately left of the image as pixel 0, which is inside.
        /// </remarks>
        [Test]
        public void JustOutsideTheImage_ReadsAsOutside()
        {
            const double Offset = 320.0;

            Assert.That(GuestPixelMapping.ToGuestPixel(Offset - 1.0, Offset, 2.0), Is.LessThan(0),
                "a position in the letterbox to the left must not read as being on the screen.");
            Assert.That(GuestPixelMapping.ToGuestPixel(Offset + 1280.0, Offset, 2.0), Is.EqualTo(640),
                "a position past the right edge must read past the last guest pixel.");
        }

        /// <summary>
        /// A pixel-aspect factor is part of the scale, not a separate step.
        /// </summary>
        /// <remarks>
        /// Machines with non-square pixels are drawn with the aspect factor folded into the render
        /// scale. A 320-wide guest at integer scale 2 and aspect 2 occupies 1280 control pixels,
        /// and its last pixel is 319 — not 639.
        /// </remarks>
        [Test]
        public void ThePixelAspectFactor_IsAlreadyInTheScale()
        {
            const double Scale = 4.0;   // integer scale 2 times aspect factor 2

            Assert.That(GuestPixelMapping.ToGuestPixel(1279.0, 0.0, Scale), Is.EqualTo(319),
                "a wide-pixel machine must not report twice its own width.");
        }

        /// <summary>
        /// A scale that is not established yet gives a harmless answer.
        /// </summary>
        /// <remarks>
        /// The control has no geometry before its first render. Dividing by that would be an
        /// infinity or a crash; pixel zero is wrong but safe, and the caller checks the scale
        /// before trusting the result.
        /// </remarks>
        [Test]
        public void AnUnsetScale_DoesNotDivideByZero()
        {
            Assert.That(GuestPixelMapping.ToGuestPixel(500.0, 0.0, 0.0), Is.Zero);
        }
    }
}
