//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// The paddle registers of the C128 as a program reads them: SID <c>$D419</c> / <c>$D41A</c>
    /// show the control port that CIA #1 port A bits 6 and 7 select (bit 6 = port 1, bit 7 =
    /// port 2; sources on <see cref="CommodorePaddleSwitch"/>). Fixed values, no mouse, no ROM.
    /// </summary>
    [TestFixture]
    public class C128PaddleTests
    {
        private static C128Machine NewMachine()
        {
            C128Machine c128 = new C128Machine(c64Rom: null);
            // The C128 has a 1351 mouse in control port 1 unless told otherwise (the mouse
            // option), and a mouse puts its counters on that port's paddle lines. These tests
            // are about the lines with nothing, or a fixed value, on them: no mouse.
            c128.ConfigureFromArgs(new[] { "--mouse=none" });
            c128.Run(1);          // takes the RESET that building the machine left waiting
            return c128;
        }

        /// <summary>Nothing in the ports: both registers read $FF.</summary>
        [Test]
        public void NothingConnected_ReadsFF()
        {
            C128Machine c128 = NewMachine();
            Assert.That(c128.Peek(0xD419), Is.EqualTo(0xFF));
            Assert.That(c128.Peek(0xD41A), Is.EqualTo(0xFF));
        }

        /// <summary>$DC00 bit 6 shows port 1's values, bit 7 port 2's, neither bit $FF.</summary>
        [Test]
        public void Cia1PortABits6And7_SelectThePort()
        {
            C128Machine c128 = NewMachine();
            c128.Paddles.SetPort(1, 0x21, 0x43);
            c128.Paddles.SetPort(2, 0x65, 0x87);

            c128.Poke(0xDC02, 0xFF);      // port A all outputs, as the KERNAL and the GEOS mouse driver set it
            c128.Poke(0xDC00, 0x40);      // bit 6: control port 1
            Assert.That(c128.Peek(0xD419), Is.EqualTo(0x21));
            Assert.That(c128.Peek(0xD41A), Is.EqualTo(0x43));

            c128.Poke(0xDC00, 0x80);      // bit 7: control port 2
            Assert.That(c128.Peek(0xD419), Is.EqualTo(0x65));
            Assert.That(c128.Peek(0xD41A), Is.EqualTo(0x87));

            c128.Poke(0xDC00, 0x00);      // neither
            Assert.That(c128.Peek(0xD419), Is.EqualTo(0xFF));
            Assert.That(c128.Peek(0xD41A), Is.EqualTo(0xFF));
        }

        /// <summary>
        /// After a reset port A is all inputs and its pins are pulled high, so both ports are
        /// connected: a paddle in port 1 with port 2 empty reads as itself.
        /// </summary>
        [Test]
        public void AfterReset_BothPortsAreConnected()
        {
            C128Machine c128 = NewMachine();
            c128.Paddles.SetPort(1, 0x30, 0x31);
            c128.Reset();
            c128.Run(1);
            Assert.That(c128.Peek(0xD419), Is.EqualTo(0x30));
            Assert.That(c128.Peek(0xD41A), Is.EqualTo(0x31));
        }
    }
}
