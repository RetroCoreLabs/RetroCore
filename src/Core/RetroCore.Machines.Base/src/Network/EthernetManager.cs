//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RetroCore.Abstractions.Network;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Base.Scheduler;
using RetroIO.Network.Ethernet;

namespace RetroCore.Machines.Base.Network
{
    /// <summary>
    /// A machine's network cards, each with its own connection to the outside
    /// (<see cref="EthernetConnection"/>). An emulated NIC controller registers here
    /// (<see cref="Register"/>) and gets its connection; the host picks what the connection leads
    /// to (nothing / the built-in NAT / pcap / a link) - no machine or chip change is needed to go
    /// from "no networking" to a real wire.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Symmetric to the block <c>StorageManager</c> and the byte-stream
    /// <c>CharacterDeviceManager</c> on <see cref="MachineBase"/>. Always present. A machine with a
    /// NIC runs cleanly with no host networking attached: what it sends is dropped and it never
    /// receives.
    /// </para>
    /// <para>
    /// <see cref="Backend"/>, <see cref="SetBackend"/>, <see cref="Start"/> and <see cref="Stop"/>
    /// mean the first card (<see cref="First"/>), for the machines with one. They work before there is a card too: the connection waits, and the first card
    /// put in gets it.
    /// </para>
    /// </remarks>
    public sealed class EthernetManager
    {
        // ── Constants ──

        /// <summary>
        /// Shortest frame a real Ethernet segment delivers, without the 4-byte FCS. A software
        /// adapter (loopback, TAP, virtual switch) hands over the unpadded frame; the manager
        /// pads it to this length before any card sees it.
        /// </summary>
        public const int MinEthernetFrameBytes = 60;

        /// <summary>
        /// How often the machine takes the frames that wait at the host, per second of its own time.
        /// </summary>
        /// <remarks>
        /// The host's loop takes them once per picture. A guest that sends one window of data and waits
        /// for the answer then stands still for up to 16 ms each time: SunOS 4.1.4, with a window of 4096
        /// bytes, took 40 KB/s over a TAP interface. A frame of 1500 bytes needs 1.2 ms on the cable, so
        /// a look each millisecond adds less than one frame's time.
        /// </remarks>
        public const double HostPollHz = 1000.0;

        // ── Fields ──

        /// <summary>
        /// The connections, in the order the cards came. There is always one, also with no card.
        /// A connection without a card keeps its place and its name for the card that was in it.
        /// </summary>
        private readonly List<EthernetConnection> _connections = new List<EthernetConnection> { new EthernetConnection() };

        /// <summary>Connections of <see cref="_connections"/> whose card fetches its frames itself (<see cref="Adopt"/>).</summary>
        private readonly List<EthernetConnection> _pollThemselves = new List<EthernetConnection>();

        /// <summary>
        /// The emulated dial-up ISP a modem on this machine is calling, or <c>null</c>: it uses
        /// the network too, and is polled with the backend (Nuget/TODO.md item 18).
        /// </summary>
        private RetroCore.Machines.Base.Console.IDialUpService? _dialUp;

        /// <summary>
        /// The machine's one set of network settings as last given; null when never given.
        /// </summary>
        private string? _machineNet;

        /// <summary>
        /// The adapter that goes with <see cref="_machineNet"/>.
        /// </summary>
        private string? _machineDevice;

        /// <summary>The machine's scheduler, or <c>null</c> before it has one.</summary>
        private DeviceScheduler? _scheduler;

        /// <summary>The device that polls the backend, once it is registered with <see cref="_scheduler"/>.</summary>
        private HostPoller? _poller;

        // ── Properties ──

        /// <summary>
        /// Gets the connection of the first card; with no card, the one that waits for it.
        /// </summary>
        public EthernetConnection First
        {
            get
            {
                for (int i = 0; i < _connections.Count; i++)
                {
                    if (_connections[i].Controller != null)
                    {
                        return _connections[i];
                    }
                }
                return _connections[0];
            }
        }

        /// <summary>
        /// Gets the cards' connections, in the order the cards came. Card number N of the
        /// <c>net.*</c> commands is entry N - 1. Empty without a card.
        /// </summary>
        public IReadOnlyList<EthernetConnection> Cards
        {
            get
            {
                List<EthernetConnection> cards = new List<EthernetConnection>(_connections.Count);
                for (int i = 0; i < _connections.Count; i++)
                {
                    if (_connections[i].Controller != null)
                    {
                        cards.Add(_connections[i]);
                    }
                }
                return cards;
            }
        }

        /// <summary>
        /// Gets the host backend of the first card, or <c>null</c> when none is attached.
        /// </summary>
        /// <value>
        /// The active <see cref="IEthernetBackend"/>, or <c>null</c>.
        /// </value>
        public IEthernetBackend? Backend => First.Backend;

        /// <summary>
        /// Gets the registered NIC controllers.
        /// </summary>
        /// <value>
        /// The controllers, in registration order.
        /// </value>
        public IReadOnlyList<IEthernetController> Controllers
        {
            get
            {
                IReadOnlyList<EthernetConnection> cards = Cards;
                IEthernetController[] controllers = new IEthernetController[cards.Count];
                for (int i = 0; i < controllers.Length; i++)
                {
                    controllers[i] = cards[i].Controller!;
                }
                return controllers;
            }
        }

        /// <summary>Gets the number of frames the first card has TRANSMITTED toward the wire.</summary>
        public long TxFrames => First.TxFrames;

        /// <summary>Gets the number of frames DELIVERED from the wire to the first card.</summary>
        public long RxFrames => First.RxFrames;

        /// <summary>
        /// Gets the number of frames for the first card padded up to <see cref="MinEthernetFrameBytes"/>.
        /// </summary>
        public long RuntFramesPadded => First.RuntFramesPadded;

        /// <summary>
        /// Gets or sets which card the machine's network options (<c>net</c>, <c>net-device</c>,
        /// <c>net-forward</c>) are for: a number or name as in <see cref="TryFind"/>; empty for none
        /// named (<see cref="HostNetworkOptions.NetCard"/>).
        /// </summary>
        public string SettingsCard { get; set; } = string.Empty;

        /// <summary>
        /// Gets why the network the <c>net</c> option asked for is not there, for the first card that has
        /// such a problem (<see cref="EthernetConnection.HostNetworkProblem"/>); <c>null</c> when nothing
        /// is wrong.
        /// </summary>
        public string? HostNetworkProblem
        {
            get
            {
                for (int i = 0; i < _connections.Count; i++)
                {
                    if (_connections[i].HostNetworkProblem != null)
                    {
                        return _connections[i].HostNetworkProblem;
                    }
                }
                return null;
            }
        }

        /// <summary>
        /// Gets the connection whose network the machine's one set of network settings holds: that of the
        /// card <see cref="SettingsCard"/> names, or else of any card without settings of its own.
        /// </summary>
        /// <value>
        /// The connection; <c>null</c> when the setup cannot hold the network: every card has its own
        /// settings, or none is named and the cards are on different networks.
        /// </value>
        public EthernetConnection? CardOfTheSetup
        {
            get
            {
                if (SettingsCard.Length > 0)
                {
                    return TryFind(SettingsCard, out EthernetConnection named, out _) && named.OwnSettings == null ? named : null;
                }
                IReadOnlyList<EthernetConnection> cards = CardsOfTheMachine();
                if (cards.Count == 0)
                {
                    return Cards.Count == 0 ? First : null;
                }
                for (int i = 1; i < cards.Count; i++)
                {
                    if (cards[i].NetSetting != cards[0].NetSetting || cards[i].NetDeviceSetting != cards[0].NetDeviceSetting)
                    {
                        return null;
                    }
                }
                return cards[0];
            }
        }

        /// <summary>
        /// Gets a value indicating whether the machine's one set of network settings is for one card, so
        /// that it can hold port forwards.
        /// </summary>
        public bool HasOneCardForTheSetup => SettingsCard.Length > 0 || CardsOfTheMachine().Count < 2;

        // ── Public methods ──

        /// <summary>
        /// Registers a NIC controller and gives it its connection.
        /// </summary>
        /// <remarks>
        /// Idempotent - registering the same controller twice is a no-op. A card that comes back
        /// under the name it had gets its old connection, with the backend that is on it. The first
        /// card of a machine gets the connection that waited, with whatever was attached to it.
        /// </remarks>
        /// <param name="controller">The controller to register.</param>
        /// <returns>The card's connection.</returns>
        public EthernetConnection Register(IEthernetController controller)
        {
            ArgumentNullException.ThrowIfNull(controller);

            EthernetConnection? free = null;
            bool anyCard = false;
            for (int i = 0; i < _connections.Count; i++)
            {
                EthernetConnection c = _connections[i];
                if (ReferenceEquals(c.Controller, controller))
                {
                    return c;
                }
                if (c.Controller != null)
                {
                    anyCard = true;
                }
                else if (free == null && c.Name == controller.Name)
                {
                    free = c;
                }
            }

            if (free == null && !anyCard)
            {
                free = _connections[0];
            }
            if (free == null)
            {
                free = new EthernetConnection();
                _connections.Add(free);
            }
            free.Fit(controller);
            StartPolling();
            return free;
        }

        /// <summary>
        /// Takes in a card that made its connection itself and fetches its frames itself, such as
        /// the ND-100's Ethernet card, so that the machine lists it with the others.
        /// </summary>
        /// <remarks>
        /// What was attached before there was a card goes over to it, unless it has a backend of
        /// its own.
        /// </remarks>
        /// <param name="connection">The card's connection, with the card on it.</param>
        /// <param name="name">What the machine calls the card, for the commands and the status text.</param>
        public void Adopt(EthernetConnection connection, string name)
        {
            ArgumentNullException.ThrowIfNull(connection);
            connection.Name = name;
            if (_connections.Contains(connection))
            {
                return;
            }

            EthernetConnection waiting = First;
            if (waiting.Controller == null && waiting.NetSetting + waiting.Spec != string.Empty && connection.Backend == null)
            {
                connection.TakeOver(waiting);
            }
            _connections.Add(connection);
            _pollThemselves.Add(connection);
        }

        /// <summary>
        /// Gives the manager the machine's scheduler, so that the frames waiting at the host are taken
        /// <see cref="HostPollHz"/> times a second of machine time. A machine without a network card
        /// gets no such device.
        /// </summary>
        /// <param name="scheduler">
        /// The machine's new scheduler.
        /// </param>
        public void ConnectScheduler(DeviceScheduler scheduler)
        {
            _scheduler = scheduler;
            _poller = null;
            StartPolling();
        }

        /// <summary>
        /// Takes a NIC controller off the manager, for a card that is removed: its transmits no
        /// longer reach the backend and received frames are no longer delivered to it.
        /// </summary>
        /// <remarks>
        /// A controller that is not registered is ignored. The connection and its backend stay for
        /// the card that comes back (<see cref="Register"/>).
        /// </remarks>
        /// <param name="controller">
        /// The controller to remove.
        /// </param>
        public void Unregister(IEthernetController controller)
        {
            if (controller == null)
            {
                return;
            }

            for (int i = 0; i < _connections.Count; i++)
            {
                if (ReferenceEquals(_connections[i].Controller, controller))
                {
                    _connections[i].Remove();
                    return;
                }
            }
        }

        /// <summary>
        /// Finds the card a command names.
        /// </summary>
        /// <param name="card">The card's number (1 is the first) or its name; nothing names the only card.</param>
        /// <param name="connection">The card's connection.</param>
        /// <param name="problem">When there is no such card, or the name is needed: what to tell the user.</param>
        /// <returns><c>true</c> when the card is clear.</returns>
        public bool TryFind(string? card, out EthernetConnection connection, out string problem)
        {
            IReadOnlyList<EthernetConnection> cards = Cards;
            string wanted = (card ?? string.Empty).Trim();
            problem = string.Empty;
            connection = First;
            if (wanted.Length == 0)
            {
                if (cards.Count < 2)
                {
                    return true;
                }
                problem = "this machine has " + cards.Count.ToString(CultureInfo.InvariantCulture)
                    + " network cards (" + Describe(cards) + "); say which with --card=<number or name>.";
                return false;
            }

            if (int.TryParse(wanted, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                && number >= 1 && number <= cards.Count)
            {
                connection = cards[number - 1];
                return true;
            }

            int found = 0;
            for (int i = 0; i < cards.Count; i++)
            {
                if (string.Equals(cards[i].Name, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    connection = cards[i];
                    found++;
                }
            }
            if (found == 1)
            {
                return true;
            }
            if (found > 1)
            {
                problem = "more than one network card is called '" + wanted + "' (" + Describe(cards) + "); use the number.";
                return false;
            }

            problem = cards.Count == 0
                ? "this machine has no network card."
                : "there is no network card '" + wanted + "'; the cards are " + Describe(cards) + ".";
            return false;
        }

        /// <summary>
        /// Attaches (or replaces) the host backend of the first card; see
        /// <see cref="EthernetConnection.SetBackend"/>.
        /// </summary>
        /// <param name="backend">The backend to attach, or <c>null</c> to detach.</param>
        /// <param name="spec">What the backend was made from, for status text.</param>
        public void SetBackend(IEthernetBackend? backend, string spec = "") => First.SetBackend(backend, spec);

        /// <summary>
        /// Applies a machine's <c>net</c> / <c>net-device</c> options; see
        /// <see cref="EthernetConnection.ApplyHostNetworking"/>. Every machine calls this one
        /// method, so every machine treats the same value the same way.
        /// </summary>
        /// <remarks>
        /// They are for the card <see cref="SettingsCard"/> names. With several cards and none
        /// named, every card gets a connection of that kind of its own.
        /// </remarks>
        /// <param name="mode">
        /// The <c>net</c> value, one of <see cref="HostNetworkOptions.NetValues"/>.
        /// </param>
        /// <param name="device">
        /// The <c>net-device</c> value (pcap adapter; empty = first available).
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="mode"/> is not a known value, when the named card is not
        /// there, or when only one card can have that network and none is named.
        /// </exception>
        public void ApplyHostNetworking(string? mode, string? device)
        {
            _machineNet = mode;
            _machineDevice = device;
            IReadOnlyList<EthernetConnection> cards = CardsOfTheMachine();
            if (cards.Count == 0 && Cards.Count > 0)
            {
                // Every card has its own settings.
                return;
            }
            if (SettingsCard.Length == 0 && cards.Count > 1 && !HostNetworkOptions.IsForOneCard(HostNetworkOptions.Normalise(mode)))
            {
                for (int i = 0; i < cards.Count; i++)
                {
                    cards[i].ApplyHostNetworking(mode, device);
                }
                return;
            }
            EthernetConnection card = CardOfSettings(HostNetworkOptions.Net);
            if (card.OwnSettings == null)
            {
                card.ApplyHostNetworking(mode, device);
            }
        }

        /// <summary>
        /// Gives the cards their own network settings, each to its own connection. A card with its
        /// own settings no longer follows the machine's one set of them; a card that had some and
        /// has none now goes back to it.
        /// </summary>
        /// <param name="cards">
        /// The cards' connections.
        /// </param>
        /// <param name="wanted">
        /// The settings of each, at the same place; null for none of its own.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown, in plain words, when a setting cannot be used.
        /// </exception>
        /// <remarks>
        /// A card whose settings are the ones it has already is left alone, so its connections to
        /// the outside stay open.
        /// </remarks>
        public void ApplyCardSettings(IReadOnlyList<EthernetConnection> cards, IReadOnlyList<CardNetworkSettings?> wanted)
        {
            ArgumentNullException.ThrowIfNull(cards);
            ArgumentNullException.ThrowIfNull(wanted);
            if (cards.Count != wanted.Count) throw new ArgumentException("Each card needs one place in the list of settings.", nameof(wanted));

            // First let go of what changes, also on a connection whose card is gone, so a port one
            // card waited on is free for another.
            List<EthernetConnection> released = new List<EthernetConnection>();
            for (int i = 0; i < _connections.Count; i++)
            {
                EthernetConnection connection = _connections[i];
                if (connection.OwnSettings == null
                    || (connection.OwnSettings.Equals(WantedOf(connection, cards, wanted)) && connection.Spec == connection.OwnSpec))
                {
                    continue;
                }
                connection.OwnSettings = null;
                connection.ApplyHostNetworking(HostNetworkOptions.None, null);
                released.Add(connection);
            }

            for (int i = 0; i < cards.Count; i++)
            {
                CardNetworkSettings? settings = wanted[i];
                EthernetConnection connection = cards[i];
                if (settings != null && connection.OwnSettings == null)
                {
                    connection.ApplyHostNetworking(settings.Net, settings.Device);
                    connection.OwnSettings = settings;
                    connection.OwnSpec = connection.Spec;
                    PortForwardOptions.ApplyTo(connection, settings.Forwards);
                }
                else if (settings == null && released.Contains(connection) && _machineNet != null && FollowsTheMachine(connection))
                {
                    connection.ApplyHostNetworking(_machineNet, _machineDevice);
                }
            }
        }

        /// <summary>
        /// Gets the one card a network option is for.
        /// </summary>
        /// <param name="option">The option, for the error text.</param>
        /// <returns>The connection of the card <see cref="SettingsCard"/> names, or of the only card.</returns>
        /// <exception cref="ArgumentException">There is no such card, or there are several and none is named.</exception>
        public EthernetConnection CardOfSettings(string option)
        {
            if (SettingsCard.Length == 0)
            {
                // The only card without settings of its own needs no name.
                IReadOnlyList<EthernetConnection> cards = CardsOfTheMachine();
                if (cards.Count == 1)
                {
                    return cards[0];
                }
            }
            if (!TryFind(SettingsCard, out EthernetConnection connection, out string problem))
            {
                throw new ArgumentException(option + ": " + problem.Replace("--card=", HostNetworkOptions.NetCard + "="));
            }
            return connection;
        }

        /// <summary>
        /// Starts the first card's backend (no-op when none is attached).
        /// </summary>
        public void Start() => First.Start();

        /// <summary>
        /// Stops the first card's backend (no-op when none is attached).
        /// </summary>
        public void Stop() => First.Stop();

        /// <summary>
        /// Closes every card's connection: the backends are stopped and taken off, so their ports
        /// and adapters are free for others. The host calls this when the machine is put away.
        /// </summary>
        public void CloseAll()
        {
            for (int i = 0; i < _connections.Count; i++)
            {
                _connections[i].Stop();
                _connections[i].SetBackend(null);
            }
        }

        /// <summary>
        /// Drains any received frames buffered by the cards' backends, delivering them to the
        /// cards on the CALLING thread. That is the emulation thread: the machine's
        /// scheduler calls this <see cref="HostPollHz"/> times a second, and the host once per picture
        /// (no-op when no backend is attached).
        /// </summary>
        public void Poll()
        {
            for (int i = 0; i < _connections.Count; i++)
            {
                if (!_pollThemselves.Contains(_connections[i]))
                {
                    _connections[i].Poll();
                }
            }
            _dialUp?.Poll();
        }

        /// <summary>
        /// Sets the emulated dial-up ISP that <see cref="Poll"/> moves along with the backend, or
        /// clears it with <c>null</c>.
        /// </summary>
        /// <param name="service">The ISP, or <c>null</c>.</param>
        public void SetDialUpService(RetroCore.Machines.Base.Console.IDialUpService? service)
        {
            _dialUp = service;
        }

        // ── Private methods ──

        // The scheduler and the first card can come in either order.
        private void StartPolling()
        {
            if (_scheduler == null || _poller != null || !AnyCardToPoll()) return;
            _poller = new HostPoller(this);
            _scheduler.RegisterDeviceByFrequency(_poller, HostPollHz);
        }

        // A card that fetches its frames itself (Adopt) needs no poller.
        private bool AnyCardToPoll()
        {
            for (int i = 0; i < _connections.Count; i++)
            {
                if (_connections[i].Controller != null && !_pollThemselves.Contains(_connections[i])) return true;
            }
            return false;
        }

        // The cards that follow the machine's one set of network settings.
        private IReadOnlyList<EthernetConnection> CardsOfTheMachine()
        {
            List<EthernetConnection> cards = new List<EthernetConnection>(_connections.Count);
            for (int i = 0; i < _connections.Count; i++)
            {
                if (_connections[i].Controller != null && _connections[i].OwnSettings == null)
                {
                    cards.Add(_connections[i]);
                }
            }
            return cards;
        }

        // What a connection's card is to have; null when it is not among the cards.
        private static CardNetworkSettings? WantedOf(EthernetConnection connection, IReadOnlyList<EthernetConnection> cards, IReadOnlyList<CardNetworkSettings?> wanted)
        {
            for (int i = 0; i < cards.Count; i++)
            {
                if (ReferenceEquals(cards[i], connection)) return wanted[i];
            }
            return null;
        }

        // Whether the machine's network settings are for this card: it is the one they name, or
        // they name none and every card can have that network.
        private bool FollowsTheMachine(EthernetConnection connection)
        {
            if (SettingsCard.Length == 0)
            {
                return CardsOfTheMachine().Count == 1 || !HostNetworkOptions.IsForOneCard(HostNetworkOptions.Normalise(_machineNet));
            }
            return TryFind(SettingsCard, out EthernetConnection named, out _) && ReferenceEquals(named, connection);
        }

        /// <summary>The cards as "1 le, 2 ne2000".</summary>
        private static string Describe(IReadOnlyList<EthernetConnection> cards)
        {
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < cards.Count; i++)
            {
                if (i > 0)
                {
                    text.Append(", ");
                }
                text.Append(i + 1).Append(' ').Append(cards[i].Name);
            }
            return text.ToString();
        }

        // ── Nested types ──

        // Polls the backend on the machine's thread, like the host's loop, but in between pictures too.
        private sealed class HostPoller : ISchedulableDevice
        {
            private readonly EthernetManager _manager;

            internal HostPoller(EthernetManager manager)
            {
                _manager = manager;
            }

            public void Clock(in SchedulerTick tick)
            {
                _manager.Poll();
            }
        }
    }
}
