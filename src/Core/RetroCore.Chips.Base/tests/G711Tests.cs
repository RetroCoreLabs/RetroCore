//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Base.Tests
{
    /// <summary>
    /// G.711 against the ends of its tables: the largest and smallest code of each segment.
    /// </summary>
    public class G711Tests
    {
        // Table 2 of the recommendation (u-law), 14-bit values times four.
        [TestCase(0x80, 8031 * 4)]
        [TestCase(0x00, -8031 * 4)]
        [TestCase(0x8F, 4191 * 4)]
        [TestCase(0x9F, 2079 * 4)]
        [TestCase(0xAF, 1023 * 4)]
        [TestCase(0xBF, 495 * 4)]
        [TestCase(0xCF, 231 * 4)]
        [TestCase(0xDF, 99 * 4)]
        [TestCase(0xEF, 33 * 4)]
        [TestCase(0xFE, 2 * 4)]
        [TestCase(0xFF, 0)]
        [TestCase(0x7F, 0)]
        public void MuLaw_Table(int code, int sample)
        {
            Assert.That(G711.FromMuLaw((byte)code), Is.EqualTo(sample));
        }

        // Table 1 (A-law), 13-bit values times eight: the largest is 4032, the smallest 1.
        [TestCase(0xAA, 4032 * 8)]
        [TestCase(0x2A, -4032 * 8)]
        [TestCase(0xA5, 2112 * 8)]
        [TestCase(0xB5, 1056 * 8)]
        [TestCase(0x85, 528 * 8)]
        [TestCase(0x95, 264 * 8)]
        [TestCase(0xE5, 132 * 8)]
        [TestCase(0xF5, 66 * 8)]
        [TestCase(0xC5, 33 * 8)]
        [TestCase(0xD5, 1 * 8)]
        [TestCase(0x55, -1 * 8)]
        public void ALaw_Table(int code, int sample)
        {
            Assert.That(G711.FromALaw((byte)code), Is.EqualTo(sample));
        }

        /// <summary>A code taken apart and made again is the same, and the ends of the range hold.</summary>
        [Test]
        public void EveryCode_ComesBack()
        {
            for (int code = 0; code < 256; code++)
            {
                Assert.That(G711.ToMuLaw(G711.FromMuLaw((byte)code)), Is.EqualTo(code == 0x7F ? 0xFF : code));
                Assert.That(G711.ToALaw(G711.FromALaw((byte)code)), Is.EqualTo(code));
            }
            Assert.That(G711.ToMuLaw(short.MaxValue), Is.EqualTo(0x80));
            Assert.That(G711.ToMuLaw(short.MinValue), Is.EqualTo(0x00));
            Assert.That(G711.ToALaw(short.MaxValue), Is.EqualTo(0xAA));
            Assert.That(G711.ToALaw(short.MinValue), Is.EqualTo(0x2A));
        }

        /// <summary>
        /// A sample gets one of the two codes around it, and a larger sample never a smaller one. Not always the
        /// nearer one: where two segments meet, the tables decide a sixth of a step beside the middle.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void EverySample_GetsACodeBesideIt(bool muLaw)
        {
            int[] steps = new int[256];
            for (int code = 0; code < 256; code++) steps[code] = muLaw ? G711.FromMuLaw((byte)code) : G711.FromALaw((byte)code);
            System.Array.Sort(steps);
            int last = steps[0];
            for (int sample = short.MinValue; sample <= short.MaxValue; sample++)
            {
                int got = muLaw ? G711.FromMuLaw(G711.ToMuLaw((short)sample)) : G711.FromALaw(G711.ToALaw((short)sample));
                Assert.That(got, Is.GreaterThanOrEqualTo(last), $"{sample}");
                last = got;
                int above = System.Array.FindIndex(steps, step => step >= sample);
                if (above <= 0) continue;
                int gap = steps[above] - steps[above - 1];
                Assert.That(System.Math.Abs(got - sample) * 3, Is.LessThanOrEqualTo(gap * 2), $"{sample} became {got}");
            }
        }
    }
}
