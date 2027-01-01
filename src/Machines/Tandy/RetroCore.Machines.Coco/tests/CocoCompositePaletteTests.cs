//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.Motorola.Video.MC6847;
using RetroCore.Machines.Coco.Chips;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// The 64 colours on the composite output of the CoCo 3, against the service manual: the bits on page 17, and the scope
    /// photograph of the eight colour bars on page 64 (waveform 1), where white is 107 dots above black.
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    [Category("GimeVideo")]
    public class CocoCompositePaletteTests
    {
        private uint[] _colors = null!;

        /// <summary>
        /// Reads the 64 colours off the screen: one pixel of palette register 1 for each.
        /// </summary>
        [OneTimeSetUp]
        public void ReadTheColors()
        {
            Gime gime = new Gime(512 * 1024);
            GimeVideo video = new GimeVideo(gime, new MC6847VDG()) { CompositeMonitor = true };
            gime.WriteRegister(0xFF99, 0x6C);   // 320 pixels, 2 colours
            gime.WriteRegister(0xFF98, 0x80);   // graphics
            gime.Ram[0] = 0x80;
            _colors = new uint[64];
            for (int color = 0; color < _colors.Length; color++)
            {
                gime.WriteRegister(0xFFB1, (byte)color);
                _colors[color] = video.GetDisplayBuffer()![0];
            }
        }

        private static double Luma(uint argb)
            => ((0.299 * ((argb >> 16) & 0xFF)) + (0.587 * ((argb >> 8) & 0xFF)) + (0.114 * (argb & 0xFF))) / 255.0;

        // Hue in degrees on the usual circle: red 0, yellow 60, green 120, cyan 180, blue 240, magenta 300.
        private static double Hue(uint argb)
        {
            double red = (argb >> 16) & 0xFF;
            double green = (argb >> 8) & 0xFF;
            double blue = argb & 0xFF;
            double angle = Math.Atan2(Math.Sqrt(3.0) * (green - blue), (2.0 * red) - green - blue) * 180.0 / Math.PI;
            return angle < 0.0 ? angle + 360.0 : angle;
        }

        /// <summary>
        /// $00 is black, $30 is white (page 17), and so is $3F, the white of the colour bar program (page 55), which has no
        /// carrier on the photograph.
        /// </summary>
        [Test]
        public void BlackAndWhite()
        {
            Assert.That(_colors[0x00], Is.EqualTo(0xFF000000u));
            Assert.That(_colors[0x30], Is.EqualTo(0xFFFFFFFFu));
            Assert.That(_colors[0x3F], Is.EqualTo(0xFFFFFFFFu));
        }

        /// <summary>
        /// Phase 0 has no carrier: the four intensities are greys, each brighter than the one before.
        /// </summary>
        [Test]
        public void PhaseZero_IsGrey()
        {
            for (int intensity = 0; intensity < 4; intensity++)
            {
                uint color = _colors[intensity << 4];
                Assert.That((color >> 16) & 0xFF, Is.EqualTo(color & 0xFF));
                Assert.That((color >> 8) & 0xFF, Is.EqualTo(color & 0xFF));
                if (intensity > 0) Assert.That(Luma(color), Is.GreaterThan(Luma(_colors[(intensity - 1) << 4])));
            }
        }

        /// <summary>
        /// The colours of the old VDG with the numbers the computer gives them on a composite screen have the hue of their
        /// name.
        /// </summary>
        /// <param name="color">
        /// Colour number.
        /// </param>
        /// <param name="hue">
        /// Hue of the name.
        /// </param>
        /// <param name="within">
        /// How far it may be off.
        /// </param>
        [TestCase(0x07, 0.0, 10.0, TestName = "Hue_Red")]
        [TestCase(0x26, 30.0, 10.0, TestName = "Hue_Orange")]
        [TestCase(0x24, 60.0, 10.0, TestName = "Hue_Yellow")]
        [TestCase(0x12, 120.0, 25.0, TestName = "Hue_Green")]
        [TestCase(0x1F, 180.0, 10.0, TestName = "Hue_Cyan")]
        [TestCase(0x0B, 240.0, 20.0, TestName = "Hue_Blue")]
        [TestCase(0x09, 300.0, 10.0, TestName = "Hue_Magenta")]
        public void VdgColors_HaveTheHueOfTheirName(int color, double hue, double within)
        {
            double difference = Math.Abs(Hue(_colors[color]) - hue);
            if (difference > 180.0) difference = 360.0 - difference;
            Assert.That(difference, Is.LessThanOrEqualTo(within), $"colour ${color:X2} is ${_colors[color] & 0xFFFFFF:X6}");
        }

        /// <summary>
        /// Brightness of intensity 2: the two levels of the carrier on the photograph are at 462 and 535 dots, so their
        /// middle is 498.5, between black at 562 and white at 455.
        /// </summary>
        [Test]
        public void Luma_OfIntensity2IsThatOfThePhotograph()
        {
            Assert.That(Luma(_colors[0x26]), Is.EqualTo((562.0 - 498.5) / 107.0).Within(0.01), "orange");
            Assert.That(Luma(_colors[0x2D]), Is.EqualTo((562.0 - 498.5) / 107.0).Within(0.03), "a blue of the same intensity");
        }

        /// <summary>
        /// A higher intensity is brighter at every phase, and the phase turns one way through all the hues: fifteen steps of
        /// 22.5 degrees leave one step of the circle unused.
        /// </summary>
        [Test]
        public void EveryPhase_IsBrighterWithMoreIntensity_AndNoTwoColorsAreTheSame()
        {
            for (int phase = 1; phase < 16; phase++)
            {
                Assert.That(Luma(_colors[phase + 0x10]), Is.GreaterThan(Luma(_colors[phase])));
                Assert.That(Luma(_colors[phase + 0x20]), Is.GreaterThan(Luma(_colors[phase + 0x10])));
                Assert.That(Luma(_colors[phase + 0x30]), Is.GreaterThan(Luma(_colors[phase + 0x20])));
                Assert.That(_colors[phase], Is.Not.EqualTo(_colors[phase == 15 ? 1 : phase + 1]));
            }
        }
    }
}
