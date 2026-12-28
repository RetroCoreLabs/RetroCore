//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Buses.NDBus;
using RetroCore.Common;

namespace RetroCore.Buses.NDBus.Tests
{
    /// <summary>
    /// A card's I/O address and ident code are set by a switch on the card. They must not depend
    /// on the number base the program happens to show numbers in.
    /// </summary>
    [TestFixture]
    [NonParallelizable] // changes a setting of the whole program
    public sealed class CardAddressTests
    {
        private static readonly string[] Cards =
        {
            "TERMINAL", "RTC", "FLOPPY", "FLOPPY-PIO", "SMD", "WINCHESTER", "TAPE", "ND500", "OCTOBUS", "HDLC", "PRINTER",
        };

        [Test]
        public void AddressAndIdent_AreTheSame_InEveryNumberBase([ValueSource(nameof(Cards))] string card, [Values(0, 1)] int position)
        {
            Numeric.NumericPresentation before = Numeric.currentNumericPresentation;
            try
            {
                Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
                NDBusDeviceBase expected = Make(card, (byte)position);
                Numeric.currentNumericPresentation = Numeric.NumericPresentation.Hex;
                NDBusDeviceBase hex = Make(card, (byte)position);
                Numeric.currentNumericPresentation = Numeric.NumericPresentation.Decimal;
                NDBusDeviceBase dec = Make(card, (byte)position);

                Assert.That(hex.NDBusAddressBase, Is.EqualTo(expected.NDBusAddressBase), "address, hexadecimal");
                Assert.That(hex.IdentCode, Is.EqualTo(expected.IdentCode), "ident code, hexadecimal");
                Assert.That(dec.NDBusAddressBase, Is.EqualTo(expected.NDBusAddressBase), "address, decimal");
                Assert.That(dec.IdentCode, Is.EqualTo(expected.IdentCode), "ident code, decimal");
            }
            finally
            {
                Numeric.currentNumericPresentation = before;
            }
        }

        /// <summary>The console is at 300 octal, ident 1, also when the first card is made in hexadecimal.</summary>
        [Test]
        public void Console_IsAt300Octal()
        {
            NDBusTerminal console = new NDBusTerminal(0);

            Assert.That(console.NDBusAddressBase, Is.EqualTo(0xC0));
            Assert.That(console.IdentCode, Is.EqualTo(1));
        }

        /// <summary>ND-06.015.02: magtape system 1 is device 520 with ident 3, system 2 device 530 with ident 7.</summary>
        [TestCase(0, 0x150, 3)]
        [TestCase(1, 0x158, 7)]
        public void Tape_HasTheIdentCodeOfTheManual(int position, int address, int ident)
        {
            NDBusMagTape tape = new NDBusMagTape((byte)position);

            Assert.That(tape.NDBusAddressBase, Is.EqualTo(address));
            Assert.That(tape.IdentCode, Is.EqualTo(ident));
        }

        private static NDBusDeviceBase Make(string card, byte position)
        {
            switch (card)
            {
                case "TERMINAL": return new NDBusTerminal(position);
                case "RTC": return new NDBusRTC(position);
                case "FLOPPY": return new NDBusFloppyDMA(position);
                case "FLOPPY-PIO": return new NDBusFloppyPIO(position);
                case "SMD": return new NDBusDiscControllerSMD(ControllerType.ECC_DISC_CONTR, position);
                case "WINCHESTER": return new NDBusDiscControllerWinchester(position);
                case "TAPE": return new NDBusMagTape(position);
                case "ND500": return new NDBusND500IF(position);
                case "OCTOBUS": return new NDBusOctobus(position);
                case "HDLC": return new NDBusHDLC((byte)(position + 1), string.Empty); // the switch on this card starts at 1
                case "PRINTER": return new NDBusLinePrinter(position);
                default: throw new ArgumentException("no such card: " + card, nameof(card));
            }
        }
    }
}
