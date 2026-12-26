//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// What a settings window offers in a row of the port forward table
    /// (<see cref="MachineOptionKind.PortForwards"/>): the protocols and the addresses of this
    /// computer to listen on.
    /// </summary>
    /// <remarks>
    /// Nothing here reads a rule: the rules are read once, by the NAT's own reader
    /// (RetroIO.Network.Nat, used through Machines.Base's PortForwardOptions).
    /// </remarks>
    public static class PortForwardChoices
    {
        // ── Constants ──

        /// <summary>The protocol value for TCP.</summary>
        public const string Tcp = "tcp";

        /// <summary>The protocol value for UDP.</summary>
        public const string Udp = "udp";

        /// <summary>The listen address meaning every address of this computer (the default).</summary>
        public const string AllAddresses = "0.0.0.0";

        /// <summary>The listen address meaning this computer only.</summary>
        public const string ThisComputerOnly = "127.0.0.1";

        // ── Public methods ──

        /// <summary>
        /// Gives the listen addresses to offer: every address, this computer only, then each IPv4
        /// address this computer's adapters have now.
        /// </summary>
        /// <returns>The addresses, every address first (the default), each once.</returns>
        public static List<string> ListenAddresses()
        {
            List<string> choices = new List<string> { AllAddresses, ThisComputerOnly };
            NetworkInterface[] adapters;
            try
            {
                adapters = NetworkInterface.GetAllNetworkInterfaces();
            }
            catch (NetworkInformationException)
            {
                // The system would not list its adapters: the two fixed choices still work.
                return choices;
            }
            for (int i = 0; i < adapters.Length; i++)
            {
                if (adapters[i].OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }
                UnicastIPAddressInformationCollection addresses = adapters[i].GetIPProperties().UnicastAddresses;
                for (int a = 0; a < addresses.Count; a++)
                {
                    IPAddress address = addresses[a].Address;
                    if (address.AddressFamily != AddressFamily.InterNetwork)
                    {
                        continue;
                    }
                    string dotted = address.ToString();
                    if (!choices.Contains(dotted))
                    {
                        choices.Add(dotted);
                    }
                }
            }
            return choices;
        }
    }
}
