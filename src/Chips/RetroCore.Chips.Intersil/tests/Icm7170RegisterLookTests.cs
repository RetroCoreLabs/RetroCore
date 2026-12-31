//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Intersil.Tests
{
    /// <summary>
    /// The registers of the ICM7170 as the chip tools show them: a look changes nothing.
    /// </summary>
    [TestFixture]
    public class Icm7170RegisterLookTests
    {
        private const uint Base = 0x60000;

        /// <summary>
        /// Looks at all registers leave the interrupt waiting and the hundredths where they are; a read takes the
        /// interrupt.
        /// </summary>
        [Test]
        public void LooksAtAllRegisters_ChangeNothing()
        {
            Intersil7170 rtc = new Intersil7170(Base, 0x20, clocksPerHsec: 1);
            int released = 0;
            rtc.OnInterrupt += active =>
            {
                if (!active) released++;
            };
            rtc.Write(Base + 0x11, 0x18);
            rtc.Write(Base + 0x10, 0x02);
            rtc.Tick();

            byte interrupts = rtc.PeekByte(Base + 0x10);
            byte hundredths = rtc.PeekByte(Base + 0x00);
            Assert.That(interrupts & 0x82, Is.EqualTo(0x82), "the hundredth of a second interrupt waits");
            for (int i = 0; i < 5; i++)
            {
                for (uint register = 0; register < 0x12; register++) rtc.PeekByte(Base + register);
            }

            Assert.That(released, Is.Zero, "the interrupt line stays on");
            Assert.That(rtc.PeekByte(Base + 0x00), Is.EqualTo(hundredths));
            Assert.That(rtc.ReadByte(Base + 0x10), Is.EqualTo(interrupts), "the real read");
            Assert.That(released, Is.EqualTo(1), "takes the interrupt");
            Assert.That(rtc.PeekByte(Base + 0x10) & 0x02, Is.Zero);
        }
    }
}
