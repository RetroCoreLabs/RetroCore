//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// A choice parameter that is a network card's station address
    /// (<c>name:Label:address:PREFIX</c>, added 2026-11-18): one field for the six bytes, checked
    /// as typed, and a new random address that keeps the maker's prefix.
    /// </summary>
    [TestFixture]
    public class MachineOptionStationAddressTests
    {
        /// <summary>A machine with the option declared the way the PC/AT's NE2000 address is.</summary>
        [MachineOption(Name = "mac", Default = "default", Values = "default|custom",
            ValueParameters = "custom=address:Station address:address:00001B",
            Description = "The card's station address.")]
        private sealed class CardMachine
        {
        }

        /// <summary>
        /// The declaration gives one station address field with Novell's prefix.
        /// </summary>
        [Test]
        public void Declaration_GivesOneAddressField_WithThePrefix()
        {
            MachineOptionParameter address = Mac().ValueParameters[1][0];

            Assert.That(Mac().ValueParameters[1].Count, Is.EqualTo(1));
            Assert.That(address.Name, Is.EqualTo("address"));
            Assert.That(address.Label, Is.EqualTo("Station address"));
            Assert.That(address.IsStationAddress, Is.True);
            Assert.That(address.IsNumber, Is.False);
            Assert.That(address.AddressPrefix, Is.EqualTo(new byte[] { 0x00, 0x00, 0x1B }));
        }

        /// <summary>
        /// The text is the same as with six one-byte fields: the choice, then the six bytes
        /// joined by colons, and it reads back into the one field.
        /// </summary>
        [Test]
        public void Text_IsCustomAndTheSixBytes_AndReadsBack()
        {
            MachineOptionDescriptor mac = Mac();
            string text = MachineOptionChoiceText.Compose(mac, 1, new[] { "00:00:1B:12:34:56" });
            Assert.That(text, Is.EqualTo("custom:00:00:1B:12:34:56"));

            Assert.That(MachineOptionChoiceText.TryDecompose(mac, text, out int choice, out string[] fields, out string error), Is.True, error);
            Assert.That(choice, Is.EqualTo(1));
            Assert.That(fields, Is.EqualTo(new[] { "00:00:1B:12:34:56" }));
        }

        /// <summary>
        /// Six bytes of one or two hex digits, an individual address: taken; anything else is
        /// refused with a reason in plain words.
        /// </summary>
        /// <param name="value">What was typed.</param>
        /// <param name="valid">Whether it is taken.</param>
        /// <param name="reason">A part of the reason given, when it is refused.</param>
        [TestCase("00:00:1B:12:34:56", true, "")]
        [TestCase("0:0:1b:a:b:c", true, "")]
        [TestCase("00:00:1B:12:34", false, "six bytes")]
        [TestCase("00:00:1B:12:34:5G", false, "byte 6")]
        [TestCase("00:00:1B:12:34:567", false, "byte 6")]
        [TestCase("01:00:1B:12:34:56", false, "multicast")]
        [TestCase("", false, "must not be empty")]
        public void Address_IsCheckedAsTyped(string value, bool valid, string reason)
        {
            MachineOptionParameter address = Mac().ValueParameters[1][0];

            Assert.That(address.Validate(value, out string error), Is.EqualTo(valid), error);
            Assert.That(error, Does.Contain(reason));
        }

        /// <summary>
        /// A new random address keeps the prefix, is valid, and differs from one made before it
        /// (two in a row from different seeds).
        /// </summary>
        [Test]
        public void NewStationAddress_KeepsThePrefix()
        {
            MachineOptionParameter address = Mac().ValueParameters[1][0];

            string first = address.NewStationAddress(new Random(1));
            string second = address.NewStationAddress(new Random(2));

            Assert.That(first, Does.Match("^00:00:1B:[0-9A-F]{2}:[0-9A-F]{2}:[0-9A-F]{2}$"));
            Assert.That(second, Does.StartWith("00:00:1B:"));
            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(address.Validate(first, out string error), Is.True, error);
        }

        /// <summary>
        /// A station address is the first parameter of its choice or nothing: the text gives the
        /// first parameter the rest of the line, colons and all.
        /// </summary>
        [Test]
        public void StationAddress_AfterAnotherParameter_IsRefused()
        {
            Assert.Throws<FormatException>(() => MachineOptionParameter.ParseList("port:Port:int:1:9;address:Address:address:00001B"));
            Assert.Throws<FormatException>(() => MachineOptionParameter.ParseList("address:Address:address:0000"
                + "1B12345"), "a prefix of an odd number of digits");
        }

        /// <summary>
        /// Only a station address parameter makes a new address.
        /// </summary>
        [Test]
        public void NewStationAddress_OnAnotherParameter_Throws()
        {
            MachineOptionParameter port = new MachineOptionParameter("port", "Port", true, 1, 9);
            Assert.That(port.IsStationAddress, Is.False);
            Assert.Throws<InvalidOperationException>(() => port.NewStationAddress(new Random(1)));
        }

        private static MachineOptionDescriptor Mac()
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(CardMachine));
            Assert.That(options.Count, Is.EqualTo(1));
            return options[0];
        }
    }
}
