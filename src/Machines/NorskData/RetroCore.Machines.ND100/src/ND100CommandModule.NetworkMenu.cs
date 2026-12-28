//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Buses.NDBus.Network;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The menu of the host's network cards behind <c>device.add ETH 0 --net=select</c>.
    /// </content>
    public sealed partial class ND100CommandModule
    {
        /// <summary>Gives the host's network cards, one label each, in the order <c>pcap:N</c> counts them.</summary>
        internal delegate IReadOnlyList<string> NetworkCardList();

        /// <summary>Where the menu gets the network cards from. A test puts its own list here.</summary>
        internal NetworkCardList NetworkCards { get; set; } = LanceHostLink.ListAdapters;

        /// <summary>
        /// Asks for a network card.
        /// </summary>
        /// <param name="spec"><c>select</c>, or <c>select:</c> and the first numbers of an IPv4 address.</param>
        /// <param name="ctx">Context; its host's prompter asks the question.</param>
        /// <param name="chosen">The network as <c>pcap:N</c>, or null for a card without a network.</param>
        /// <returns>False when this program cannot ask; the reason has been written.</returns>
        /// <remarks>
        /// As in the old command, the card is added without a network when the host has no network
        /// cards or nothing was chosen. A host that never asks (the desktop program) takes the
        /// line the menu starts on.
        /// </remarks>
        internal bool TryChooseNetwork(string spec, ICommandContext ctx, out string? chosen)
        {
            chosen = null;
            if (ctx.Services.GetService(typeof(ICommandPrompter)) is not ICommandPrompter prompter)
            {
                ctx.Output.WriteError("--net=select: this program cannot ask a question. Name the network: " + LanceHostLink.SpecHelp);
                return false;
            }

            IReadOnlyList<string> cards = NetworkCards();
            if (cards.Count == 0)
            {
                ctx.Output.WriteLine("No host network interfaces found (is Npcap installed?). ETH added without a network.");
                return true;
            }

            int colon = spec.IndexOf(':', StringComparison.Ordinal);
            string filter = colon < 0 ? string.Empty : spec.Substring(colon + 1).Trim();

            // The last line is "no network"; the menu starts on it when no card is on the wanted network.
            int none = cards.Count;
            int start = none;
            List<string> lines = new List<string>(cards.Count + 1);
            for (int i = 0; i < cards.Count; i++)
            {
                if (start == none && LabelHasAddressPrefix(cards[i], filter)) start = i;
                lines.Add(i.ToString(CultureInfo.InvariantCulture) + ". " + cards[i]);
            }
            lines.Add("N. No network");

            int? answer = prompter.Choose("Select the Ethernet network for ETH", lines, start, null);
            if (answer == null || answer.Value < 0 || answer.Value >= none)
            {
                ctx.Output.WriteLine("No selection - ETH added without a network.");
                return true;
            }

            string number = answer.Value.ToString(CultureInfo.InvariantCulture);
            ctx.Output.WriteLine("Selected network #" + number + ".");
            chosen = "pcap:" + number;
            return true;
        }

        /// <summary>
        /// True when the address list at the end of a network card's label ("... [a.b.c.d, e.f.g.h]")
        /// holds an IPv4 address that starts with <paramref name="prefix"/> in whole numbers:
        /// 192.168.1 is the start of 192.168.1.5, not of 192.168.199.1.
        /// </summary>
        /// <param name="label">The label.</param>
        /// <param name="prefix">The start of an address.</param>
        private static bool LabelHasAddressPrefix(string label, string prefix)
        {
            int open = label.LastIndexOf('[');
            int close = label.LastIndexOf(']');
            if (open < 0 || close < open || prefix.Length == 0) return false;

            string[] addresses = label.Substring(open + 1, close - open - 1).Split(',');
            for (int i = 0; i < addresses.Length; i++)
            {
                string address = addresses[i].Trim();
                if (!address.StartsWith(prefix, StringComparison.Ordinal)) continue;
                if (prefix[prefix.Length - 1] == '.' || address.Length == prefix.Length || address[prefix.Length] == '.') return true;
            }

            return false;
        }
    }
}
