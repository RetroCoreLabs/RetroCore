//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Motorola.ACIA.MC6850;
using RetroCore.Chips.Motorola.ADLC.MC6854;
using RetroCore.Chips.Motorola.DUART.SCN2681;
using RetroCore.Chips.Motorola.PIA.MC6821;

namespace RetroCore.Chips.Motorola.Tests
{
    /// <summary>
    /// The registers of the Motorola chips as the chip tools show them: also what a program can only write, and without a
    /// change to the chip.
    /// </summary>
    [TestFixture]
    public class MotorolaRegisterLookTests
    {
        private static ulong Look(object chip, string register)
        {
            bool found = ChipRegisterInspection.TryResolveRegister(chip, register, out ChipRegisterDescriptor? descriptor);
            Assert.That(found, Is.True, register);
            return ChipRegisterInspection.ReadRegister(chip, descriptor!, 0, live: false);
        }

        /// <summary>
        /// The control register shares its address with the status register, which is all that a program can read there.
        /// </summary>
        [Test]
        public void Acia6850_TheControlRegisterIsShown()
        {
            MC6850ACIA acia = new MC6850ACIA(0, 2);
            acia.WriteByte(0, 0x95);
            Assert.That(Look(acia, "Control"), Is.EqualTo(0x95));
        }

        /// <summary>
        /// The four control registers of the 6854 can only be written; bit 0 of the first picks which of two is written.
        /// </summary>
        [Test]
        public void Adlc6854_TheFourControlRegistersAreShown()
        {
            MC6854ADLC adlc = new MC6854ADLC(0, 4);
            adlc.WriteByte(0, 0x00);
            adlc.WriteByte(1, 0x02);
            adlc.WriteByte(0, 0x01);
            adlc.WriteByte(1, 0x80);
            adlc.WriteByte(3, 0x1E);
            Assert.That(Look(adlc, "Control1"), Is.EqualTo(0x01));
            Assert.That(Look(adlc, "Control2"), Is.EqualTo(0x02));
            Assert.That(Look(adlc, "Control3"), Is.EqualTo(0x80));
            Assert.That(Look(adlc, "Control4"), Is.EqualTo(0x1E));
        }

        /// <summary>
        /// A read of the port takes the interrupt flag back. A look must leave it, and shows the register behind the port.
        /// </summary>
        [Test]
        public void Pia6821_ALookAtThePort_LeavesTheInterruptFlag()
        {
            MC6821PIA pia = new MC6821PIA(0, 4);
            pia.WriteByte(0, 0xF0);
            pia.WriteByte(1, 0x05);
            pia.WriteByte(0, 0xA0);
            pia.SetControlLine(ControlPin.CA1, SignalEdge.HIGH_LOW);

            Assert.That(Look(pia, "DirectionA"), Is.EqualTo(0xF0));
            Assert.That(Look(pia, "OutputA"), Is.EqualTo(0xA0));
            Look(pia, "PeripheralA");
            Assert.That(Look(pia, "ControlA"), Is.EqualTo(0x85), "a look leaves the flag");
            pia.ReadByte(0);
            Assert.That(Look(pia, "ControlA"), Is.EqualTo(0x05), "a read takes it back");
        }

        /// <summary>
        /// The two mode registers share one address and a pointer that a read moves on.
        /// </summary>
        [Test]
        public void Duart2681_BothModeRegistersAreShown_AndThePointerStays()
        {
            SCN2681Duart duart = new SCN2681Duart(0);
            duart.WriteByte(0x0, 0x13);
            duart.WriteByte(0x0, 0x07);
            duart.WriteByte(0x5, 0x22);
            duart.WriteByte(0x2, 0x10);   // the pointer back to mode register 1

            Assert.That(Look(duart, "Mode1A"), Is.EqualTo(0x13));
            Assert.That(Look(duart, "Mode2A"), Is.EqualTo(0x07));
            Assert.That(Look(duart, "InterruptMask"), Is.EqualTo(0x22));
            Assert.That(Look(duart, "MrA"), Is.EqualTo(0x13));
            Assert.That(Look(duart, "MrA"), Is.EqualTo(0x13), "a look leaves the pointer");
            Assert.That(duart.ReadByte(0x0), Is.EqualTo(0x13));
            Assert.That(Look(duart, "MrA"), Is.EqualTo(0x07), "a read moves it on");
        }

        /// <summary>
        /// A read takes the character out of the queue; a look must not. A look at the counter commands runs none.
        /// </summary>
        [Test]
        public void Duart2681_ALookLeavesTheReceivedCharacters_AndTheCounter()
        {
            SCN2681Duart duart = new SCN2681Duart(0);
            duart.WriteByte(0x2, 0x01);
            duart.ReceiveByte(0, 0x41);
            duart.ReceiveByte(0, 0x42);
            duart.WriteByte(0x6, 0x00);
            duart.WriteByte(0x7, 0x10);
            duart.ReadByte(0xE);          // starts the counter
            duart.TickCounter(5);

            Assert.That(Look(duart, "RhrA"), Is.EqualTo(0x41));
            Assert.That(Look(duart, "RhrA"), Is.EqualTo(0x41), "still the first");
            Assert.That(duart.GetReceiveCount(0), Is.EqualTo(2));
            Look(duart, "StartCounter");
            Look(duart, "StopCounter");
            duart.TickCounter(1);
            Assert.That(Look(duart, "Ctlr"), Is.EqualTo(0x0A), "neither started again nor stopped");
        }
    }
}
