//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// The paddle registers of the C64 as a program reads them: SID <c>$D419</c> / <c>$D41A</c>
    /// show the control port that CIA #1 port A bits 6 and 7 select (bit 6 = port 1, bit 7 =
    /// port 2; sources on <see cref="CommodorePaddleSwitch"/>). Fixed values, no mouse, no ROM.
    /// </summary>
    [TestFixture]
    public class C64PaddleTests
    {
        private static C64Machine NewMachine()
        {
            C64Machine c64 = new C64Machine(basicRom: null);
            c64.Run(1);          // takes the RESET that building the machine left waiting
            return c64;
        }

        /// <summary>Nothing in the ports: both registers read $FF.</summary>
        [Test]
        public void NothingConnected_ReadsFF()
        {
            C64Machine c64 = NewMachine();
            Assert.That(c64.Peek(0xD419), Is.EqualTo(0xFF));
            Assert.That(c64.Peek(0xD41A), Is.EqualTo(0xFF));
        }

        /// <summary>$DC00 bit 6 shows port 1's values, bit 7 port 2's, neither bit $FF.</summary>
        [Test]
        public void Cia1PortABits6And7_SelectThePort()
        {
            C64Machine c64 = NewMachine();
            c64.Paddles.SetPort(1, 0x21, 0x43);
            c64.Paddles.SetPort(2, 0x65, 0x87);

            c64.Poke(0xDC02, 0xFF);      // port A all outputs, as the KERNAL and the GEOS mouse driver set it
            c64.Poke(0xDC00, 0x40);      // bit 6: control port 1
            Assert.That(c64.Peek(0xD419), Is.EqualTo(0x21));
            Assert.That(c64.Peek(0xD41A), Is.EqualTo(0x43));

            c64.Poke(0xDC00, 0x80);      // bit 7: control port 2
            Assert.That(c64.Peek(0xD419), Is.EqualTo(0x65));
            Assert.That(c64.Peek(0xD41A), Is.EqualTo(0x87));

            c64.Poke(0xDC00, 0x00);      // neither
            Assert.That(c64.Peek(0xD419), Is.EqualTo(0xFF));
            Assert.That(c64.Peek(0xD41A), Is.EqualTo(0xFF));
        }

        /// <summary>
        /// After a reset port A is all inputs and its pins are pulled high, so both ports are
        /// connected: a paddle in port 1 with port 2 empty reads as itself.
        /// </summary>
        [Test]
        public void AfterReset_BothPortsAreConnected()
        {
            C64Machine c64 = NewMachine();
            c64.Paddles.SetPort(1, 0x30, 0x31);
            c64.Reset();
            c64.Run(1);
            Assert.That(c64.Peek(0xD419), Is.EqualTo(0x30));
            Assert.That(c64.Peek(0xD41A), Is.EqualTo(0x31));
        }
    }
}
