//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.UI.Sdl2.Tests
{
    /// <summary>
    /// The surface made before its window exists (retrocore-cli decides on a window only after the
    /// machine is built). None of these start SDL.
    /// </summary>
    [TestFixture]
    public class Sdl2DisplaySurfaceTests
    {
        /// <summary>
        /// With no window the surface is not available and opening it does nothing.
        /// </summary>
        [Test]
        public void NoWindowYet_IsNotAvailable_AndOpenDoesNothing()
        {
            Sdl2DisplaySurface surface = new Sdl2DisplaySurface();
            bool opened = false;
            surface.OnOpened += (s, m) => opened = true;

            surface.Open(new object());

            Assert.That(surface.IsAvailable, Is.False);
            Assert.That(surface.IsOpen, Is.False);
            Assert.That(opened, Is.False);
            Assert.That(surface.WindowWidth, Is.EqualTo(0));
        }

        /// <summary>
        /// Handing over no window is refused.
        /// </summary>
        [Test]
        public void AttachWindow_RefusesNoWindow()
        {
            Sdl2DisplaySurface surface = new Sdl2DisplaySurface();

            Assert.Throws<ArgumentException>(() => surface.AttachWindow(IntPtr.Zero, open: true));
        }

        /// <summary>
        /// A window handed over makes the surface available and open; a second one is refused.
        /// </summary>
        [Test]
        public void AttachWindow_MakesItAvailable_Once()
        {
            Sdl2DisplaySurface surface = new Sdl2DisplaySurface();
            IntPtr fakeWindow = new IntPtr(1);   // never passed to SDL by these checks

            surface.AttachWindow(fakeWindow, open: true);

            Assert.That(surface.IsAvailable, Is.True);
            Assert.That(surface.IsOpen, Is.True);
            Assert.That(surface.WindowHandle, Is.EqualTo(fakeWindow));
            Assert.Throws<InvalidOperationException>(() => surface.AttachWindow(new IntPtr(2), open: true));
        }
    }
}
