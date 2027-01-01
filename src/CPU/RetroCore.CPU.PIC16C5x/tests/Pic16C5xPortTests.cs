//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// I/O-port behaviour. The GI parts (PIC1654S) use a wired-AND read model (external
    /// pins AND the output latch) with full-width drive on write; the CMOS parts use a
    /// tri-state model (input pins read the world, output pins read the latch) and drive
    /// only the output pins. With no read hook attached, a read returns the output latch
    /// (read-back).
    /// </summary>
    public class Pic16C5xPortTests
    {
        /// <summary>
        /// GI PIC1654S — wired-AND ports, full-width drive, no functional TRIS.
        /// </summary>
        [TestFixture]
        public class GiPorts : Pic16C5xTestFixture
        {
            // Default fixture variant is the GI PIC1654S.

            [Test]
            public void PortWrite_DrivesHook_WithFullWidth()
            {
                Pic16C5xPort firedPort = (Pic16C5xPort)(-1);
                byte firedValue = 0;
                byte firedTris = 0xFF;
                cpu.OnPortWrite += (port, value, tris) => { firedPort = port; firedValue = value; firedTris = tris; };

                Poke(0x06, 0xAA); // write PORTB latch

                Assert.That(firedPort, Is.EqualTo(Pic16C5xPort.PortB));
                Assert.That(firedValue, Is.EqualTo((byte)0xAA));
                Assert.That(firedTris, Is.EqualTo((byte)0x00)); // GI drives all bits
            }

            [Test]
            public void PortRead_NoHook_ReturnsLatch_ReadBack()
            {
                Poke(0x06, 0x5A);           // latch = 0x5A
                Assert.That(Peek(0x06), Is.EqualTo((byte)0x5A)); // 0xFF & latch = latch
            }

            [Test]
            public void PortRead_WithHook_WiredAndWithLatch()
            {
                cpu.OnPortRead = port => 0x0F; // external pins low nibble high
                Poke(0x06, 0xF0);              // latch high nibble
                Assert.That(Peek(0x06), Is.EqualTo((byte)0x00)); // 0x0F & 0xF0 = 0x00
            }

            [Test]
            public void PortA_Read_GivesFourPinsOnPic1654S()
            {
                cpu.OnPortRead = port => 0xFF;
                Poke(0x05, 0xC3); // PORTA latch
                // "The four MSB's are always read as logic 0's" (Microchip DS33013A, "PIC1654S", 1990, page 4-37;
                // also page 4-38).
                Assert.That(Peek(0x05), Is.EqualTo((byte)0x03));
            }
        }

        /// <summary>
        /// CMOS PIC16C55 — tri-state ports with a real TRIS direction register.
        /// </summary>
        [TestFixture]
        public class CmosPorts : Pic16C5xTestFixture
        {
            protected override Pic16C5xVariant Variant => Pic16C5xVariant.Pic16C55;

            [Test]
            public void PortRead_TriState_InputsFromWorld_OutputsFromLatch()
            {
                // TRIS B = 0x0F → low nibble input, high nibble output.
                cpu.Registers.TRISB = 0x0F;
                cpu.OnPortRead = port => 0x00; // world drives all lines low
                Poke(0x06, 0xFF);              // latch all high
                // input bits (low nibble) read 0 from the world; output bits read the latch (0xF).
                Assert.That(Peek(0x06), Is.EqualTo((byte)0xF0));
            }

            [Test]
            public void PortWrite_DrivesOnlyOutputPins()
            {
                cpu.Registers.TRISB = 0x0F; // low nibble input
                byte firedValue = 0xFF;
                byte firedTris = 0x00;
                cpu.OnPortWrite += (port, value, tris) => { firedValue = value; firedTris = tris; };
                Poke(0x06, 0xFF); // write all ones
                Assert.That(firedValue, Is.EqualTo((byte)0xF0)); // only output pins driven
                Assert.That(firedTris, Is.EqualTo((byte)0x0F));  // direction mask reported
            }

            [Test]
            public void PortA_Is4BitOnCmos()
            {
                cpu.Registers.TRISA = 0x00; // all output
                Poke(0x05, 0xFF);           // write all ones
                // PORTA is a 4-bit port; the latch holds only the low nibble.
                Assert.That(Peek(0x05), Is.EqualTo((byte)0x0F));
            }
        }
    }
}
