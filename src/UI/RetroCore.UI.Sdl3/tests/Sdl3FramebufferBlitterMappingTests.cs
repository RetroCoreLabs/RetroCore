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
    /// The absolute window-pixel to guest-pixel mapping that the SDL3 host uses to deliver an
    /// absolute-pointer tap (e.g. the Commodore LCD touch-style app picker). The framebuffer
    /// is drawn as a centred, integer-scaled rectangle; a click maps back to a guest pixel, and a click
    /// in the letterbox border maps to nothing.
    /// </summary>
    [TestFixture]
    public class Sdl3FramebufferBlitterMappingTests
    {
        // A 480x128 guest (the Commodore LCD), drawn 2x natural then 3x integer-scaled = 2880x768,
        // centred in a 3000x800 window → dst origin (60, 16), size 2880x768.
        private const int GuestW = 480, GuestH = 128;
        private const int DstX = 60, DstY = 16, DstW = 2880, DstH = 768;

        [Test]
        public void TopLeftCornerOfRectangle_MapsToGuestOrigin()
        {
            bool ok = Sdl3FramebufferBlitter.MapWindowPixelToGuest(
                DstX, DstY, DstX, DstY, DstW, DstH, GuestW, GuestH, out int gx, out int gy);
            Assert.That(ok, Is.True);
            Assert.That(gx, Is.EqualTo(0));
            Assert.That(gy, Is.EqualTo(0));
        }

        [Test]
        public void CentreOfRectangle_MapsToGuestCentre()
        {
            int winX = DstX + DstW / 2;
            int winY = DstY + DstH / 2;
            bool ok = Sdl3FramebufferBlitter.MapWindowPixelToGuest(
                winX, winY, DstX, DstY, DstW, DstH, GuestW, GuestH, out int gx, out int gy);
            Assert.That(ok, Is.True);
            Assert.That(gx, Is.EqualTo(GuestW / 2));
            Assert.That(gy, Is.EqualTo(GuestH / 2));
        }

        [Test]
        public void ClickInLeftLetterbox_IsRejected()
        {
            // One pixel left of the drawn rectangle is the centred border — no guest pixel there.
            bool ok = Sdl3FramebufferBlitter.MapWindowPixelToGuest(
                DstX - 1, DstY + 10, DstX, DstY, DstW, DstH, GuestW, GuestH, out _, out _);
            Assert.That(ok, Is.False);
        }

        [Test]
        public void ClickPastRightEdge_IsRejected()
        {
            bool ok = Sdl3FramebufferBlitter.MapWindowPixelToGuest(
                DstX + DstW, DstY + 10, DstX, DstY, DstW, DstH, GuestW, GuestH, out _, out _);
            Assert.That(ok, Is.False);
        }

        [Test]
        public void DegenerateGeometry_BeforeFirstFrame_IsRejected()
        {
            // All-zero geometry (no Draw has happened yet) must not divide by zero or claim a hit.
            bool ok = Sdl3FramebufferBlitter.MapWindowPixelToGuest(
                100, 100, 0, 0, 0, 0, 0, 0, out _, out _);
            Assert.That(ok, Is.False);
        }
    }
}
