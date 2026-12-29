//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Base.Network
{
    /// <summary>
    /// The network settings of one network card: what its network is, the adapter for pcap, and
    /// the ports forwarded with nat.
    /// </summary>
    /// <remarks>
    /// A machine with a card list has these for each network card in it. They are the same
    /// settings, with the same meaning, as the machine-wide options (<see cref="HostNetworkOptions"/>).
    /// </remarks>
    public sealed class CardNetworkSettings
    {
        // ── Constructors ──

        /// <summary>
        /// Makes the settings of one card.
        /// </summary>
        /// <param name="net">
        /// What its network is (<see cref="HostNetworkOptions.NetValues"/>, or a link to another
        /// emulator); null or empty for none.
        /// </param>
        /// <param name="device">
        /// The adapter for pcap; null or empty for the first one.
        /// </param>
        /// <param name="forwards">
        /// The port forwards, joined by <c>;</c>; null or empty for none.
        /// </param>
        public CardNetworkSettings(string? net, string? device, string? forwards)
        {
            string normal = HostNetworkOptions.Normalise(net);
            Net = normal.Length == 0 ? HostNetworkOptions.None : normal;
            Device = (device ?? string.Empty).Trim();
            Forwards = (forwards ?? string.Empty).Trim();
        }

        // ── Properties ──

        /// <summary>
        /// Gets what the card's network is.
        /// </summary>
        public string Net { get; }

        /// <summary>
        /// Gets the adapter for pcap; empty for the first one.
        /// </summary>
        public string Device { get; }

        /// <summary>
        /// Gets the port forwards, joined by <c>;</c>.
        /// </summary>
        public string Forwards { get; }

        // ── Public methods ──

        /// <summary>
        /// Checks the settings without using them, so a wrong one changes nothing.
        /// </summary>
        /// <param name="error">
        /// Gets, in plain words, what is wrong.
        /// </param>
        /// <returns>
        /// True when they can be used.
        /// </returns>
        public bool Check(out string error)
        {
            if (Net != HostNetworkOptions.None && Net != HostNetworkOptions.Nat && Net != HostNetworkOptions.Pcap && !HostNetworkOptions.IsLink(Net))
            {
                error = HostNetworkOptions.Net + ": '" + Net + "' is not one of " + HostNetworkOptions.NetValues.Replace("|", ", ", StringComparison.Ordinal) + ", or tcp:HOST:PORT.";
                return false;
            }
            if (!PortForwardOptions.TryParseList(Forwards, out System.Collections.Generic.List<RetroIO.Network.Nat.NatPortForward> rules, out string wrong))
            {
                error = HostNetworkOptions.NetForward + ": " + wrong;
                return false;
            }
            if (rules.Count > 0 && Net != HostNetworkOptions.Nat)
            {
                error = HostNetworkOptions.NetForward + ": port forwards need the built-in NAT (net=nat), not net=" + Net + ".";
                return false;
            }
            error = string.Empty;
            return true;
        }

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            return obj is CardNetworkSettings other && string.Equals(Net, other.Net, StringComparison.Ordinal)
                && string.Equals(Device, other.Device, StringComparison.OrdinalIgnoreCase) && string.Equals(Forwards, other.Forwards, StringComparison.Ordinal);
        }

        /// <inheritdoc/>
        public override int GetHashCode() => HashCode.Combine(Net, Forwards);
    }
}
