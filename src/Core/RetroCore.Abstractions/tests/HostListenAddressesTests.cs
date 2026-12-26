//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Net;
using RetroCore.Abstractions.Network;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>Tests for <see cref="HostListenAddresses"/>: the words, cards and addresses a listen setting takes.</summary>
    [TestFixture]
    public class HostListenAddressesTests
    {
        [TestCase("all")]
        [TestCase("ALL")]
        [TestCase(" all ")]
        public void All_is_every_address(string text)
        {
            Assert.That(HostListenAddresses.TryResolve(text, out IPAddress[] addresses, out string error), Is.True, error);
            Assert.That(addresses, Is.EqualTo(new[] { IPAddress.Any }));
        }

        [TestCase("local")]
        [TestCase("Local")]
        public void Local_is_this_computer_only(string text)
        {
            Assert.That(HostListenAddresses.TryResolve(text, out IPAddress[] addresses, out string error), Is.True, error);
            Assert.That(addresses, Is.EqualTo(new[] { IPAddress.Loopback }));
        }

        [TestCase("127.0.0.1")]
        [TestCase("0.0.0.0")]
        [TestCase("192.168.1.20")]
        public void An_ipv4_address_is_taken_as_written(string text)
        {
            Assert.That(HostListenAddresses.TryResolve(text, out IPAddress[] addresses, out string error), Is.True, error);
            Assert.That(addresses, Is.EqualTo(new[] { IPAddress.Parse(text) }));
        }

        [Test]
        public void An_ipv6_address_is_refused()
        {
            Assert.That(HostListenAddresses.TryResolve("::1", out _, out string error), Is.False);
            Assert.That(error, Does.Contain("IPv4"));
        }

        [TestCase("")]
        [TestCase(null)]
        [TestCase("no-such-card-xyz")]
        public void Anything_else_is_refused_naming_the_cards(string? text)
        {
            Assert.That(HostListenAddresses.TryResolve(text, out IPAddress[] addresses, out string error), Is.False);
            Assert.That(addresses, Is.Empty);
            Assert.That(error, Does.Contain("cards now:").Or.Contain("no card with an IPv4 address is up"));
        }

        [Test]
        public void Every_card_listed_resolves_by_its_name_to_its_ipv4_addresses_in_any_case()
        {
            List<HostNetworkCard> cards = HostListenAddresses.Cards();
            Assert.That(cards, Is.Not.Empty, "Windows' loopback card is always up with 127.0.0.1");
            for (int i = 0; i < cards.Count; i++)
            {
                Assert.That(HostListenAddresses.TryResolve(cards[i].Name.ToUpperInvariant(), out IPAddress[] addresses, out string error), Is.True, error);
                Assert.That(addresses, Is.EqualTo(cards[i].Addresses.ToArray()), cards[i].Name);
                for (int a = 0; a < addresses.Length; a++)
                {
                    Assert.That(addresses[a].AddressFamily, Is.EqualTo(System.Net.Sockets.AddressFamily.InterNetwork), cards[i].Name);
                }
            }
        }

        [Test]
        public void A_listen_parameter_is_declared_as_listen_and_checks_the_value()
        {
            RetroCore.Abstractions.Machines.MachineOptionParameter[] list =
                RetroCore.Abstractions.Machines.MachineOptionParameter.ParseList("port:Port:int:0:65535;listen:Where it listens:listen");
            Assert.That(list[1].IsListenAddress, Is.True);
            Assert.That(list[0].IsListenAddress, Is.False);
            Assert.That(list[1].Validate("all", out string e1), Is.True, e1);
            Assert.That(list[1].Validate("local", out string e2), Is.True, e2);
            Assert.That(list[1].Validate("10.0.0.5", out string e3), Is.True, e3);
            Assert.That(list[1].Validate("no-such-card-xyz", out string e4), Is.False);
            Assert.That(e4, Does.StartWith("Where it listens: "));
        }

        [Test]
        public void The_choices_are_all_local_then_the_card_names()
        {
            List<string> choices = HostListenAddresses.Choices();
            List<HostNetworkCard> cards = HostListenAddresses.Cards();
            Assert.That(choices[0], Is.EqualTo("all"));
            Assert.That(choices[1], Is.EqualTo("local"));
            Assert.That(choices.Count, Is.EqualTo(2 + cards.Count));
            for (int i = 0; i < cards.Count; i++)
            {
                Assert.That(choices[2 + i], Is.EqualTo(cards[i].Name));
            }
        }
    }
}
