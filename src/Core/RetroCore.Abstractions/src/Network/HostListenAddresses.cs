//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace RetroCore.Abstractions.Network
{
    /// <summary>
    /// Which addresses of this computer a server listens on, named the easy way: <c>all</c> (every
    /// network card), <c>local</c> (this computer only), a network card's name as Windows shows it
    /// (<c>Ethernet</c>, <c>Wi-Fi</c>; its IPv4 addresses), or an IPv4 address written out.
    /// </summary>
    /// <remarks>
    /// A card name gives only the card's IPv4 addresses (Ronny, 2026-12-10). The cards are read
    /// when asked, so a card plugged in later is found at the next start of the server.
    /// </remarks>
    public static class HostListenAddresses
    {
        // ── Constants ──

        /// <summary>The word for every network card of this computer.</summary>
        public const string All = "all";

        /// <summary>The word for this computer only (the loopback address).</summary>
        public const string Local = "local";

        // ── Public methods ──

        /// <summary>
        /// Turns a listen setting into the addresses to listen on.
        /// </summary>
        /// <param name="text">
        /// <c>all</c>, <c>local</c>, a network card's name (case is ignored), or an IPv4 address
        /// (<c>0.0.0.0</c> is every card, <c>127.0.0.1</c> this computer only).
        /// </param>
        /// <param name="addresses">The addresses, at least one, when the text is understood.</param>
        /// <param name="error">Why the text was not understood (naming the cards there are), or empty.</param>
        /// <returns>True when the text was understood.</returns>
        public static bool TryResolve(string? text, out IPAddress[] addresses, out string error)
        {
            addresses = Array.Empty<IPAddress>();
            error = string.Empty;
            string value = (text ?? string.Empty).Trim();
            if (string.Equals(value, All, StringComparison.OrdinalIgnoreCase))
            {
                addresses = new[] { IPAddress.Any };
                return true;
            }
            if (string.Equals(value, Local, StringComparison.OrdinalIgnoreCase))
            {
                addresses = new[] { IPAddress.Loopback };
                return true;
            }
            if (IPAddress.TryParse(value, out IPAddress? written))
            {
                if (written.AddressFamily != AddressFamily.InterNetwork)
                {
                    error = "the listen address must be IPv4, not '" + value + "'.";
                    return false;
                }
                addresses = new[] { written };
                return true;
            }

            List<HostNetworkCard> cards = Cards();
            for (int i = 0; i < cards.Count; i++)
            {
                if (string.Equals(cards[i].Name, value, StringComparison.OrdinalIgnoreCase))
                {
                    addresses = cards[i].Addresses.ToArray();
                    return true;
                }
            }

            StringBuilder names = new StringBuilder();
            for (int i = 0; i < cards.Count; i++)
            {
                if (names.Length > 0) names.Append(", ");
                names.Append(cards[i].Name);
            }
            error = "'" + value + "' is not all, local, an IPv4 address or the name of a network card that is up"
                + (names.Length > 0 ? " (cards now: " + names + ")." : " (no card with an IPv4 address is up).");
            return false;
        }

        /// <summary>
        /// The choices to offer for a listen setting: <c>all</c>, <c>local</c>, then each network
        /// card that is up and has an IPv4 address, by name.
        /// </summary>
        /// <returns>The choices, <c>all</c> first.</returns>
        public static List<string> Choices()
        {
            List<string> choices = new List<string> { All, Local };
            List<HostNetworkCard> cards = Cards();
            for (int i = 0; i < cards.Count; i++)
            {
                choices.Add(cards[i].Name);
            }
            return choices;
        }

        /// <summary>
        /// The network cards that are up and have at least one IPv4 address, with those addresses.
        /// </summary>
        /// <returns>The cards; empty when the system will not list them.</returns>
        public static List<HostNetworkCard> Cards()
        {
            List<HostNetworkCard> cards = new List<HostNetworkCard>();
            NetworkInterface[] adapters;
            try
            {
                adapters = NetworkInterface.GetAllNetworkInterfaces();
            }
            catch (NetworkInformationException)
            {
                // The system would not list its adapters: all, local and written addresses still work.
                return cards;
            }
            for (int i = 0; i < adapters.Length; i++)
            {
                if (adapters[i].OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }
                List<IPAddress> found = new List<IPAddress>();
                UnicastIPAddressInformationCollection unicast = adapters[i].GetIPProperties().UnicastAddresses;
                for (int a = 0; a < unicast.Count; a++)
                {
                    if (unicast[a].Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        found.Add(unicast[a].Address);
                    }
                }
                if (found.Count > 0)
                {
                    cards.Add(new HostNetworkCard(adapters[i].Name, found));
                }
            }
            return cards;
        }
    }

    /// <summary>A network card of this computer: its name as Windows shows it, and its IPv4 addresses.</summary>
    public sealed class HostNetworkCard
    {
        /// <summary>Makes the card.</summary>
        /// <param name="name">The card's name, such as <c>Ethernet</c>.</param>
        /// <param name="addresses">Its IPv4 addresses.</param>
        public HostNetworkCard(string name, List<IPAddress> addresses)
        {
            Name = name;
            Addresses = addresses;
        }

        /// <summary>Gets the card's name, such as <c>Ethernet</c>.</summary>
        public string Name { get; }

        /// <summary>Gets the card's IPv4 addresses.</summary>
        public List<IPAddress> Addresses { get; }
    }
}
