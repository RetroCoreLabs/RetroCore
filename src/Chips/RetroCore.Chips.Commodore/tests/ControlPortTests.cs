//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// The counters of Denise and the button pins of Paula. Amiga Hardware Reference Manual, chapter 8.
    /// </summary>
    [TestFixture]
    public sealed class ControlPortTests
    {
        // Figure 8-2: V, VQ, and bits 1 and 0 of the counter.
        [TestCase(0, 0, 2)]
        [TestCase(0, 1, 1)]
        [TestCase(1, 0, 3)]
        [TestCase(1, 1, 0)]
        public void LowBits_ComeFromThePins(int first, int second, int low)
        {
            ChipSet chips = new ChipSet();
            chips.Denise.SetPortPins(0, first | 0xA | (second << 2));
            Assert.That(chips.Get(AmigaRegister.JOY0DAT), Is.EqualTo(low << 8).Or.EqualTo((0xFC | low) << 8));
            chips.Denise.SetPortPins(1, (first << 1) | 0x5 | (second << 3));
            Assert.That(chips.Get(AmigaRegister.JOY1DAT) & 0xFF03, Is.EqualTo(low));
        }

        [Test]
        public void UpperBits_CountWithThePulses_BothWays()
        {
            // The levels of pin 2 (bit 1) and pin 4 (bit 3) for the counts 0, 1, 2, 3.
            int[] pins = { 0xF, 0xD, 0x5, 0x7 };
            ChipSet chips = new ChipSet();
            for (int i = 1; i <= 300; i++)
            {
                chips.Denise.SetPortPins(0, pins[i & 3]);
                Assert.That(chips.Get(AmigaRegister.JOY0DAT), Is.EqualTo(i & 0xFF));
            }
            for (int i = 299; i >= 0; i--)
            {
                chips.Denise.SetPortPins(0, pins[i & 3]);
                Assert.That(chips.Get(AmigaRegister.JOY0DAT), Is.EqualTo(i & 0xFF));
            }
        }

        [Test]
        public void Joytest_SetsTheUpperSixBitsOfAllFour()
        {
            ChipSet chips = new ChipSet();
            chips.Denise.SetPortPins(0, 0x7);
            chips.Set(AmigaRegister.JOYTEST, 0xAB57);
            Assert.That(chips.Get(AmigaRegister.JOY0DAT), Is.EqualTo(0xA857));
            Assert.That(chips.Get(AmigaRegister.JOY1DAT), Is.EqualTo(0xA854));
        }

        [TestCase(0, 0x0100, 0x0400)]
        [TestCase(1, 0x1000, 0x4000)]
        public void Buttons_PullTheirPaulaPinLow(int port, int pin5, int pin9)
        {
            ChipSet chips = new ChipSet();
            chips.Paula.SetButtonPins(port, true, false);
            Assert.That(chips.Get(AmigaRegister.POTGOR), Is.EqualTo(0x5500 & ~pin5));
            chips.Set(AmigaRegister.POTGO, 0xFF00);
            chips.Paula.SetButtonPins(port, false, true);
            Assert.That(chips.Get(AmigaRegister.POTGOR), Is.EqualTo(0x5500 & ~pin9));
            chips.Paula.SetButtonPins(port, false, false);
            Assert.That(chips.Get(AmigaRegister.POTGOR), Is.EqualTo(0x5500));
        }
    }
}
