//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Intel.PIT;
using NUnit.Framework;

namespace RetroCore.Chips.Intel.Tests
{
    /// <summary>
    /// A peek of a counter port gives the byte the next real read would give (latched count,
    /// in the programmed LSB/MSB order), without moving the flip-flop or using up the latch.
    /// </summary>
    [TestFixture]
    [Category("ChipDecoration")]
    public class I8253PeekTests
    {
        private const uint C0 = 0x40;
        private const uint Ctrl = 0x43;

        /// <summary>
        /// After a counter-latch command the peek shows the latched LSB, then (after the real
        /// LSB read) the latched MSB.
        /// </summary>
        [Test]
        public void Peek_follows_the_latched_lsb_then_msb()
        {
            I8253 pit = new I8253(0x40, 4, "8254", is8254: true);
            pit.WritePort(Ctrl, 0x30);            // counter 0, LSB then MSB, mode 0, binary
            pit.WritePort(C0, 0x34);
            pit.WritePort(C0, 0x12);
            pit.WritePort(Ctrl, 0x00);            // latch counter 0

            Assert.That(pit.PeekPort(C0), Is.EqualTo(0x34));
            Assert.That(pit.PeekPort(C0), Is.EqualTo(0x34), "a peek does not move the flip-flop");
            Assert.That(pit.ReadPort(C0), Is.EqualTo(0x34));
            Assert.That(pit.PeekPort(C0), Is.EqualTo(0x12), "the peek now shows the latched MSB");
            Assert.That(pit.ReadPort(C0), Is.EqualTo(0x12));
        }

        /// <summary>
        /// An 8254 read-back status byte is shown by a peek and stays latched for the real read.
        /// </summary>
        [Test]
        public void Peek_shows_a_latched_status_byte_without_using_it_up()
        {
            I8253 pit = new I8253(0x40, 4, "8254", is8254: true);
            pit.WritePort(Ctrl, 0x30);
            pit.WritePort(C0, 0x34);
            pit.WritePort(C0, 0x12);
            pit.WritePort(Ctrl, 0xE2);            // read-back: latch status only (COUNT# = 1), counter 0

            byte peeked = pit.PeekPort(C0);
            Assert.That(pit.PeekPort(C0), Is.EqualTo(peeked));
            Assert.That(pit.ReadPort(C0), Is.EqualTo(peeked), "the real read returns the same status byte");
        }
    }
}
