//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Amd;
using RetroCore.Machines.Amiga.Expansion;
using RetroCore.Machines.Base.Network;

namespace RetroCore.Machines.Amiga
{
    // The A2065 network card of the Amiga 4000, and what its cable is connected to.
    public abstract partial class AmigaMachineBase
    {
        private const string NetworkCardOption = "--a2065=";

        private readonly A2065Address _networkAddress = new A2065Address();
        private Am7990EthernetController? _networkController;

        internal A2065Card? NetworkCard { get; private set; }

        private void ConnectNetworkCard()
        {
            RegisterNonVolatileMemory(_networkAddress);
            LoadNonVolatileMemory();
        }

        // True when a card came or went and the machine must start again. The cable can change while it runs.
        private bool TakeNetworkOptions(string[] args)
        {
            bool wanted = NetworkCard != null;
            string net = "";
            string device = "";
            bool isCableAsked = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith(NetworkCardOption, StringComparison.Ordinal))
                {
                    string value = args[i].Substring(NetworkCardOption.Length).Trim();
                    wanted = string.Equals(value, "on", StringComparison.OrdinalIgnoreCase);
                    if (!wanted && !string.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("--a2065 must be on or off, not " + value, nameof(args));
                }
                else isCableAsked |= HostNetworkOptions.TryRead(args[i], ref net, ref device);
            }
            bool changed = wanted != (NetworkCard != null);
            if (changed && wanted) FitNetworkCard();
            else if (changed) RemoveNetworkCard();
            if (isCableAsked) Ethernet.ApplyHostNetworking(net, device);
            PortForwardOptions.Apply(Ethernet, args);
            return changed;
        }

        private void FitNetworkCard()
        {
            A2065Card card = new A2065Card();
            card.SetAddress(_networkAddress.LastBytes);
            card.OnInterruptChanged += asserted => SetPortsSource(PortsSources.Network, asserted);
            RegisterDeviceByFrequency(card.Chip, card.ClockHz, "A2065");
            _networkController = new Am7990EthernetController("a2065", card.Chip);
            Ethernet.Register(_networkController);
            NetworkCard = card;
        }

        private void RemoveNetworkCard()
        {
            Ethernet.Unregister(_networkController!);
            DeviceScheduler!.UnregisterDevice(NetworkCard!.Chip);
            SetPortsSource(PortsSources.Network, false);
            _networkController = null;
            NetworkCard = null;
        }
    }
}
