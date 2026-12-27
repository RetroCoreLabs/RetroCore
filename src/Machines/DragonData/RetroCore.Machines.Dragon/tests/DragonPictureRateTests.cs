//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The European Dragons make 50 pictures a second.
    /// </summary>
    /// <remarks>
    /// "Inside the Dragon", section on interrupts: the field sync interrupt comes every 20 milliseconds.
    /// With the 14.31818 MHz crystal of the first boards, 312 lines give 50.43 a second.
    /// </remarks>
    [TestFixture]
    public sealed class DragonPictureRateTests
    {
        /// <summary>The Dragon 32.</summary>
        [Test]
        public void Dragon32_Makes50PicturesASecond()
        {
            TestRoms.Require(typeof(Dragon32Machine));
            Dragon32Machine machine = new Dragon32Machine();
            Assert.That(PictureRateCheck.PicturesPerSecond(machine, machine.Vdg), Is.EqualTo(50.43).Within(0.3));
        }

        /// <summary>The Dragon 64.</summary>
        [Test]
        public void Dragon64_Makes50PicturesASecond()
        {
            TestRoms.Require(typeof(Dragon64Machine));
            Dragon64Machine machine = new Dragon64Machine();
            Assert.That(PictureRateCheck.PicturesPerSecond(machine, machine.Vdg), Is.EqualTo(50.43).Within(0.3));
        }
    }
}
