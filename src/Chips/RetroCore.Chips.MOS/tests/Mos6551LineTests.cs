//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.MOS.Acia.MOS6551;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The 6551 with a serial line on it. Source: Rockwell document 29000 D53, January 1981.
    /// </summary>
    [TestFixture]
    public class Mos6551LineTests
    {
        private const uint Data = 0, Status = 1, Command = 2, Control = 3;
        private const byte Overrun = 0x04, Full = 0x08, Empty = 0x10, NoCarrier = 0x20, NotReady = 0x40, Interrupt = 0x80;

        private MOS6551 _chip = null!;
        private List<byte> _sent = null!;
        private bool _irq;

        [SetUp]
        public void SetUp()
        {
            _chip = new MOS6551(0, 4, hasLine: true);
            _sent = new List<byte>();
            _irq = false;
            _chip.OnCharacterSent += _sent.Add;
            _chip.OnInterruptChanged += on => _irq = on;
            _chip.SetModemInputs(true, true, true);
        }

        private void Pass(int clocks)
        {
            for (int i = 0; i < clocks; i++) _chip.Clock(new SchedulerTick(0, i));
        }

        /// <summary>
        /// The transmitter has two registers: the second character can be given while the first one goes out, and
        /// each takes its ten bits of time.
        /// </summary>
        [Test]
        public void ACharacter_TakesItsTimeOnTheLine()
        {
            _chip.WriteByte(Control, 0x1E);     // 9600 baud, 8 data bits, 1 stop bit: 12 clocks a bit
            _chip.WriteByte(Command, 0x0B);

            _chip.WriteByte(Data, 0x41);
            Assert.That(_chip.ReadByte(Status) & Empty, Is.Zero);
            Pass(1);
            Assert.That(_chip.ReadByte(Status) & Empty, Is.Not.Zero, "it is in the shift register now");
            _chip.WriteByte(Data, 0x42);

            Pass(119);
            Assert.That(_sent, Is.Empty);
            Pass(1);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x41 }));
            Pass(120);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x41, 0x42 }));
        }

        /// <summary>The length of a character: start bit, data bits, parity bit and stop bits.</summary>
        [TestCase(0x1E, 0x0B, 9600, 8, 12 * 10)]
        [TestCase(0x38, 0x0B, 1200, 7, 96 * 9)]
        [TestCase(0x98, 0x0B, 1200, 8, 96 * 11)]
        [TestCase(0x98, 0x2B, 1200, 8, 96 * 11)]        // 8 bits and parity: 1 stop bit
        [TestCase(0xF8, 0x0B, 1200, 5, 96 * 15 / 2)]    // 5 bits, no parity: 1 1/2 stop bits
        [TestCase(0x1F, 0x0B, 19200, 8, 6 * 10)]
        public void TheRegisters_GiveSpeedAndLength(int control, int command, int speed, int bits, int clocks)
        {
            _chip.WriteByte(Control, (byte)control);
            _chip.WriteByte(Command, (byte)command);

            Assert.That(_chip.BitsPerSecond, Is.EqualTo(speed));
            Assert.That(_chip.DataBits, Is.EqualTo(bits));
            Assert.That(_chip.CharacterClocks, Is.EqualTo(clocks));
        }

        /// <summary>The receiver takes characters only while DTR is on, and tells when one was not read in time.</summary>
        [Test]
        public void TheReceiver_HoldsOneCharacter()
        {
            _chip.Receive(0x31);
            Assert.That(_chip.ReadByte(Status) & Full, Is.Zero, "the chip is off");

            _chip.WriteByte(Command, 0x0B);
            _chip.Receive(0x32);
            _chip.Receive(0x33);

            Assert.That(_chip.ReadByte(Status) & (Full | Overrun), Is.EqualTo(Full | Overrun));
            Assert.That(_chip.PeekByte(Data), Is.EqualTo(0x32));
            Assert.That(_chip.ReadByte(Data), Is.EqualTo(0x32));
            Assert.That(_chip.ReadByte(Status) & (Full | Overrun), Is.Zero);
        }

        /// <summary>A character interrupts when command bit 1 is 0, and a read of the status lets the pin go.</summary>
        [Test]
        public void ACharacter_Interrupts()
        {
            _chip.WriteByte(Command, 0x0B);
            _chip.Receive(0x31);
            Assert.That(_irq, Is.False);

            _chip.ReadByte(Data);
            _chip.WriteByte(Command, 0x09);
            _chip.Receive(0x31);
            Assert.That(_irq, Is.True);
            Assert.That(_chip.PeekByte(Status) & Interrupt, Is.Not.Zero);
            Assert.That(_irq, Is.True, "a debugger's look changes nothing");
            Assert.That(_chip.ReadByte(Status) & Interrupt, Is.Not.Zero);
            Assert.That(_irq, Is.False);
            Assert.That(_chip.ReadByte(Status) & Interrupt, Is.Zero);
        }

        /// <summary>The empty transmitter interrupts for command bits 3 and 2 = 01.</summary>
        [Test]
        public void TheEmptyTransmitter_Interrupts()
        {
            _chip.WriteByte(Control, 0x1E);
            _chip.WriteByte(Command, 0x07);
            Assert.That(_irq, Is.True);
            _chip.ReadByte(Status);

            _chip.WriteByte(Data, 0x41);
            Assert.That(_irq, Is.False);
            Pass(1);

            Assert.That(_irq, Is.True);
        }

        /// <summary>The modem lines are in the status, 1 for off, and CTS stops the transmitter.</summary>
        [Test]
        public void TheModemLines_AreSeen()
        {
            _chip.WriteByte(Control, 0x1E);
            _chip.WriteByte(Command, 0x09);
            Assert.That(_chip.ReadByte(Status) & (NoCarrier | NotReady), Is.Zero);

            _chip.SetModemInputs(true, false, false);
            Assert.That(_irq, Is.True);
            Assert.That(_chip.ReadByte(Status) & (NoCarrier | NotReady), Is.EqualTo(NoCarrier));

            _chip.WriteByte(Data, 0x41);
            Pass(500);
            Assert.That(_sent, Is.Empty);
            _chip.SetModemInputs(true, true, true);
            Pass(121);
            Assert.That(_sent, Has.Count.EqualTo(1));
        }

        /// <summary>A programmed reset clears command bits 0 to 4 only; the RES pin clears both registers.</summary>
        [Test]
        public void TheTwoResets_AreNotTheSame()
        {
            _chip.WriteByte(Control, 0x1E);
            _chip.WriteByte(Command, 0x6B);

            _chip.WriteByte(Status, 0);
            Assert.That(_chip.ReadByte(Command), Is.EqualTo(0x60));
            Assert.That(_chip.ReadByte(Control), Is.EqualTo(0x1E));

            _chip.Reset();
            Assert.That(_chip.ReadByte(Command), Is.Zero);
            Assert.That(_chip.ReadByte(Control), Is.Zero);
        }
    }
}
