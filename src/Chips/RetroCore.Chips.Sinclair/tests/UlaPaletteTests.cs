//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sinclair.Tests
{
    [TestFixture]
    public class UlaPaletteTests
    {
        [Test]
        public void Black_IsSameAtBothBrightnessLevels()
        {
            Assert.That(UlaPalette.Argb(0, false), Is.EqualTo(0xFF000000));
            Assert.That(UlaPalette.Argb(0, true), Is.EqualTo(0xFF000000));
        }

        [Test]
        public void NormalPrimaries_UseCdIntensity()
        {
            Assert.That(UlaPalette.Argb(1, false), Is.EqualTo(0xFF0000CD), "blue");
            Assert.That(UlaPalette.Argb(2, false), Is.EqualTo(0xFFCD0000), "red");
            Assert.That(UlaPalette.Argb(4, false), Is.EqualTo(0xFF00CD00), "green");
            Assert.That(UlaPalette.Argb(7, false), Is.EqualTo(0xFFCDCDCD), "white");
        }

        [Test]
        public void BrightPrimaries_UseFullIntensity()
        {
            Assert.That(UlaPalette.Argb(1, true), Is.EqualTo(0xFF0000FF), "bright blue");
            Assert.That(UlaPalette.Argb(2, true), Is.EqualTo(0xFFFF0000), "bright red");
            Assert.That(UlaPalette.Argb(4, true), Is.EqualTo(0xFF00FF00), "bright green");
            Assert.That(UlaPalette.Argb(7, true), Is.EqualTo(0xFFFFFFFF), "bright white");
        }

        [Test]
        public void ColourBits_AreGrbOrder()
        {
            // bit0 = BLUE, bit1 = RED, bit2 = GREEN.
            Assert.That(UlaPalette.Argb(3, false), Is.EqualTo(0xFFCD00CD), "blue|red = magenta");
            Assert.That(UlaPalette.Argb(6, false), Is.EqualTo(0xFFCDCD00), "red|green = yellow");
            Assert.That(UlaPalette.Argb(5, false), Is.EqualTo(0xFF00CDCD), "blue|green = cyan");
        }
    }
}
