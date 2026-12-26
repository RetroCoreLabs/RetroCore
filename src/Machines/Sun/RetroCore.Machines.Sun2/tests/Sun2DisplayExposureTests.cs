//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;
using RetroCore.Machines.Sun2.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// Locks the Sun-2's display being REACHABLE by a host.
    ///
    /// <para>The <see cref="Chips.Sun.SunBwTwo"/> framebuffer was always constructed and wired
    /// (VSYNC on IPL 6, exposed as the <c>BwTwo</c> property), but <see cref="Sun2Machine"/> did
    /// not implement <see cref="IGraphicsMachine"/>. No host could ask for a display it did not
    /// advertise, so the catalogue reported none and the UI had nothing to blit — indistinguishable
    /// from a machine that never boots, which is how it was reported.</para>
    ///
    /// <para>The Sun-3 carries the identical chip and always exposed it this way; these tests keep
    /// the two in step.</para>
    /// </summary>
    [TestFixture]
    public class Sun2DisplayExposureTests
    {
        [TestCase("50")]
        [TestCase("120")]
        public void Machine_AdvertisesItselfAsAGraphicsMachine(string configId)
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create(configId);

            Assert.That(machine, Is.InstanceOf<IGraphicsMachine>(),
                "A host discovers a display only through IGraphicsMachine; without it the bwtwo is unreachable.");
        }

        [TestCase("50")]
        [TestCase("120")]
        public void Display_IsTheSameBwTwoFramebuffer(string configId)
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create(configId);

            IDisplayChip display = ((IGraphicsMachine)machine).Display;

            Assert.That(display, Is.Not.Null, "Display must not be null.");
            Assert.That(display, Is.SameAs(machine.BwTwo),
                "IGraphicsMachine.Display must hand back the machine's own bwtwo, not a second instance.");
        }

        [TestCase("50")]
        [TestCase("120")]
        public void Display_ReportsTheBwTwoResolution(string configId)
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create(configId);

            IDisplayChip display = ((IGraphicsMachine)machine).Display;
            DisplayCapabilities caps = display.Capabilities;

            // The Sun-2 bwtwo is a 1152x900 monochrome frame buffer.
            Assert.That(caps.Width, Is.EqualTo(1152), "bwtwo is 1152 pixels wide.");
            Assert.That(caps.Height, Is.EqualTo(900), "bwtwo is 900 pixels tall.");

            uint[]? buffer = display.GetDisplayBuffer();
            Assert.That(buffer, Is.Not.Null, "The host blits GetDisplayBuffer(); it must return a frame.");
            Assert.That(buffer!.Length, Is.EqualTo(caps.Width * caps.Height),
                "Frame length must match the reported resolution or the host blit will tear.");
        }
    }
}
