//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net.Sockets;
using RetroCore.Abstractions.Network;
using RetroIO.Network.Ethernet;

namespace RetroCore.Machines.Base.Network
{
    /// <summary>
    /// One network card's own connection to the outside: the host
    /// <see cref="IEthernetBackend"/> that carries its frames (the built-in NAT, a real adapter, a
    /// link to other emulators), and what went through it. Every card has its own, as every card
    /// has its own socket for the cable, so two cards of one machine can be on two networks.
    /// </summary>
    /// <remarks>
    /// Made by <see cref="EthernetManager"/>, which lists a machine's cards. With no backend the
    /// card runs with the cable out: what it sends is dropped and nothing arrives.
    /// </remarks>
    public sealed class EthernetConnection
    {
        // ── Fields ──

        /// <summary>The card, or <c>null</c> while the connection waits for one.</summary>
        private IEthernetController? _controller;

        /// <summary>The current host backend, or <c>null</c> when none is attached (transmits are dropped).</summary>
        private IEthernetBackend? _backend;

        /// <summary>
        /// The station address the backend was last told (RetroIO
        /// <see cref="IEthernetGuestAddresses"/>); all zeros for none.
        /// </summary>
        private readonly byte[] _announced = new byte[6];

        /// <summary>The backend <see cref="_announced"/> refers to; a new backend is told again.</summary>
        private IEthernetBackend? _announcedTo;

        /// <summary>
        /// Scratch buffer for a padded copy of a short received frame. Received frames are
        /// delivered on the emulation thread one at a time and every card copies the bytes out
        /// before returning (the <see cref="IEthernetController.DeliverFrame"/> contract), so one
        /// buffer is enough.
        /// </summary>
        private readonly byte[] _runtPad = new byte[EthernetManager.MinEthernetFrameBytes];

        // ── Properties ──

        /// <summary>Gets the card, or <c>null</c> while the connection waits for one.</summary>
        public IEthernetController? Controller => _controller;

        /// <summary>Gets the card's name ("le", "ne2000"); empty before the first card.</summary>
        public string Name { get; internal set; } = string.Empty;

        /// <summary>
        /// Gets the host backend currently carrying traffic, or <c>null</c> when none is attached.
        /// </summary>
        /// <value>
        /// The active <see cref="IEthernetBackend"/>, or <c>null</c>.
        /// </value>
        public IEthernetBackend? Backend => _backend;

        /// <summary>Gets what the backend was made from, as typed ("nat", "listen:3094"); empty when nobody said.</summary>
        public string Spec { get; private set; } = string.Empty;

        /// <summary>
        /// Gets why the network the <c>net</c> option asked for is not there, with what to do about
        /// it, or <c>null</c> when nothing is wrong. The machine runs on without a network.
        /// </summary>
        public string? HostNetworkProblem { get; private set; }

        /// <summary>
        /// Gets the <c>net</c> value the network was last set to, also when it could not be opened; null
        /// when nobody has set it on this card.
        /// </summary>
        public string? NetSetting { get; private set; }

        /// <summary>
        /// Gets the <c>net-device</c> value that goes with <see cref="NetSetting"/>, or empty.
        /// </summary>
        public string NetDeviceSetting { get; private set; } = string.Empty;

        /// <summary>Gets the number of frames the card has TRANSMITTED toward the wire.</summary>
        public long TxFrames { get; private set; }

        /// <summary>Gets the number of frames DELIVERED from the wire to the card.</summary>
        public long RxFrames { get; private set; }

        /// <summary>
        /// Gets the number of received frames padded up to
        /// <see cref="EthernetManager.MinEthernetFrameBytes"/>. Shown by <c>net.status</c>; a
        /// non-zero count means the segment is a software adapter.
        /// </summary>
        public long RuntFramesPadded { get; private set; }

        // ── Public methods ──

        /// <summary>
        /// Attaches (or replaces) the host backend that carries the card's traffic.
        /// </summary>
        /// <remarks>
        /// Detaches the previous backend's receive wiring first, then attaches the new one.
        /// Passing <c>null</c> detaches networking entirely (transmits are then dropped).
        /// The caller decides when to <see cref="Start"/> the backend.
        /// </remarks>
        /// <param name="backend">The backend to attach, or <c>null</c> to detach.</param>
        /// <param name="spec">What the backend was made from, for status text.</param>
        public void SetBackend(IEthernetBackend? backend, string spec = "")
        {
            HostNetworkProblem = null;
            Spec = backend == null ? string.Empty : spec;
            if (ReferenceEquals(_backend, backend))
            {
                return;
            }

            if (_backend != null)
            {
                _backend.OnFrameReceived -= OnBackendReceived;
            }

            _backend = backend;

            if (_backend != null)
            {
                _backend.OnFrameReceived += OnBackendReceived;
            }
        }

        /// <summary>
        /// Applies a machine's <c>net</c> / <c>net-device</c> options: attaches and starts the
        /// backend they name, or detaches networking for <c>none</c>. Every machine goes
        /// through this one method, so every machine treats the same value the same way.
        /// </summary>
        /// <remarks>
        /// <c>none</c> or empty detaches networking (transmits dropped). <c>nat</c> asks the
        /// host-registered factory for the built-in NAT (spec <c>nat</c>; <paramref name="device"/>
        /// is not used). <c>pcap</c> (with an
        /// optional adapter in <paramref name="device"/>) asks the host-registered
        /// <see cref="EthernetBackends"/> factory for <c>pcap</c> or <c>pcap:adapter</c>, so the
        /// machine carries no pcap code; when no host registered a pcap factory the result is
        /// no backend (the option is harmless rather than an error, as before). Any other value
        /// is refused with an <see cref="ArgumentException"/> - before this method existed the
        /// Sun-3 quietly ignored such a value and the RISC-V machine threw, so the same line in
        /// an .ini file meant two different things. A host that cannot give what was asked (a TAP
        /// card that is not there, a port in use) is not an error of the value: the machine gets no
        /// network and <see cref="HostNetworkProblem"/> says why.
        /// </remarks>
        /// <param name="mode">
        /// The <c>net</c> value, one of <see cref="HostNetworkOptions.NetValues"/>.
        /// </param>
        /// <param name="device">
        /// The <c>net-device</c> value (pcap adapter; empty = first available).
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="mode"/> is not a known value.
        /// </exception>
        public void ApplyHostNetworking(string? mode, string? device)
        {
            string net = HostNetworkOptions.Normalise(mode);
            string adapter = (device ?? string.Empty).Trim();

            if (net.Length == 0 || net == HostNetworkOptions.None)
            {
                RememberSetting(HostNetworkOptions.None, string.Empty);
                Stop();
                SetBackend(null);
                return;
            }

            bool link = HostNetworkOptions.IsLink(net);
            if (net != HostNetworkOptions.Pcap && net != HostNetworkOptions.Nat && !link)
            {
                throw new ArgumentException(
                    "Unknown net value '" + net + "'. Use one of: none, nat, pcap, tap:CARD, tcp:HOST[:PORT], listen[:PORT], hub[:PORT], udp[:GROUP:PORT].",
                    nameof(mode));
            }

            // The NAT and the links to other emulators have no adapter: net-device names a pcap adapter only.
            RememberSetting(net, adapter);
            string spec = net == HostNetworkOptions.Nat || link || adapter.Length == 0 ? net : net + ":" + adapter;
            IEthernetBackend? backend = EthernetBackends.Create(spec);
            if (backend == null && link)
            {
                throw new ArgumentException(
                    "The net value '" + net + "' is a link to other emulators, but this program has not registered those links.",
                    nameof(mode));
            }
            if (!ReferenceEquals(backend, _backend))
            {
                Stop();
            }
            SetBackend(backend, spec);
            if (backend == null)
            {
                return;
            }
            try
            {
                Start();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is PlatformNotSupportedException || ex is SocketException)
            {
                // The machine's other options must still be applied, so this is kept, not thrown.
                SetBackend(null);
                HostNetworkProblem = "No network. "
                    + (HostNetworkOptions.TryDescribeMissingCard(net, out string missing) ? missing : ex.Message);
                RetroCore.Common.Logger.Log("[Ethernet] " + HostNetworkProblem, RetroCore.Common.Logger.LogLevel.Error);
            }
        }

        /// <summary>
        /// Notes what the network is set to, for a host that attaches a backend itself (the <c>net.*</c>
        /// commands), so that saving the machine's setup keeps it.
        /// </summary>
        /// <param name="net">
        /// The value of the <c>net</c> option that gives this network at the next start.
        /// </param>
        /// <param name="device">
        /// The value of <c>net-device</c>, or empty.
        /// </param>
        public void RememberSetting(string net, string device)
        {
            NetSetting = net;
            NetDeviceSetting = device;
        }

        /// <summary>
        /// Starts the attached backend (no-op when none is attached).
        /// </summary>
        public void Start()
        {
            _backend?.Start();
        }

        /// <summary>
        /// Stops the attached backend (no-op when none is attached).
        /// </summary>
        public void Stop()
        {
            _backend?.Stop();
        }

        /// <summary>
        /// Drains any received frames buffered by the backend, delivering them to the card on the
        /// CALLING thread, the emulation thread (no-op when no backend is attached).
        /// </summary>
        public void Poll()
        {
            AnnounceGuestAddress();
            _backend?.Poll();
        }

        /// <summary>
        /// Gets the card's own network settings, or null when it follows the machine's one set of
        /// them (<c>net</c>, <c>net-device</c>, <c>net-forward</c>).
        /// </summary>
        public CardNetworkSettings? OwnSettings { get; internal set; }

        /// <summary>
        /// Gets or sets what <see cref="Spec"/> was when <see cref="OwnSettings"/> were put to
        /// use: another value now means the backend was changed since (a <c>net.*</c> command, or
        /// the machine closed its network).
        /// </summary>
        internal string OwnSpec { get; set; } = string.Empty;

        // ── Internal methods ──

        /// <summary>
        /// Takes over the network that was set before there was a card, with what it was set to and why
        /// it is not there when it could not be opened.
        /// </summary>
        /// <param name="waiting">The connection that waited for the card.</param>
        internal void TakeOver(EthernetConnection waiting)
        {
            IEthernetBackend? backend = waiting.Backend;
            string spec = waiting.Spec;
            string? problem = waiting.HostNetworkProblem;
            waiting.SetBackend(null);
            if (backend != null)
            {
                SetBackend(backend, spec);
            }
            HostNetworkProblem = problem;
            NetSetting = waiting.NetSetting;
            NetDeviceSetting = waiting.NetDeviceSetting;
        }

        /// <summary>Puts a card on this connection; its frames go to the backend from here on.</summary>
        /// <param name="controller">The card.</param>
        internal void Fit(IEthernetController controller)
        {
            _controller = controller;
            Name = controller.Name ?? string.Empty;
            controller.FrameTransmitted += OnControllerTransmit;
        }

        /// <summary>
        /// Takes the card off. The backend stays, as the cable stays when a card is pulled out: the
        /// next card on this connection gets it. The card's address is taken off the backend on the
        /// next <see cref="Poll"/>, the thread that calls Send.
        /// </summary>
        internal void Remove()
        {
            if (_controller == null)
            {
                return;
            }
            _controller.FrameTransmitted -= OnControllerTransmit;
            _controller = null;
        }

        // ── Private methods ──

        /// <summary>
        /// Gives a backend that filters by card address (<see cref="IEthernetGuestAddresses"/>)
        /// the card's current station address (<see cref="IEthernetStationAddress"/>): a new
        /// address is added, a changed one removed and the new one added, a removed card's taken
        /// off. Runs at the start of <see cref="Poll"/>, on the emulation thread, which is the
        /// thread that calls <see cref="IEthernetBackend.Send"/> as RetroIO asks. Reading the
        /// address on every poll follows a guest that reprograms its card without an event.
        /// </summary>
        private void AnnounceGuestAddress()
        {
            IEthernetGuestAddresses? addresses = _backend as IEthernetGuestAddresses;
            if (addresses == null)
            {
                return;
            }
            if (!ReferenceEquals(_announcedTo, _backend))
            {
                // A new backend knows no card yet.
                _announcedTo = _backend;
                Array.Clear(_announced);
            }

            Span<byte> now = stackalloc byte[6];
            IEthernetStationAddress? station = _controller as IEthernetStationAddress;
            if (station == null || !station.TryGetStationAddress(now))
            {
                now.Clear();
            }
            if (now.SequenceEqual(_announced))
            {
                return;
            }
            if (!IsZeroAddress(_announced))
            {
                addresses.RemoveGuestAddress(_announced);
            }
            if (!IsZeroAddress(now))
            {
                addresses.AddGuestAddress(now);
            }
            now.CopyTo(_announced);
        }

        /// <summary>True when all six bytes are zero (no address).</summary>
        private static bool IsZeroAddress(ReadOnlySpan<byte> address)
        {
            for (int i = 0; i < 6; i++)
            {
                if (address[i] != 0)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Routes the card's transmitted frame onto the wire.</summary>
        private void OnControllerTransmit(byte[] frame, int offset, int length)
        {
            TxFrames++;
            _backend?.Send(frame, offset, length);
        }

        /// <summary>Delivers a frame received from the wire to the card.</summary>
        private void OnBackendReceived(byte[] frame, int offset, int length)
        {
            RxFrames++;

            // A real Ethernet segment never delivers a frame shorter than 60 bytes plus FCS: the
            // sending card pads it. Software adapters do not. Measured 2026-09-27 on the legacy
            // ND-100 Ethernet card (Emulated.HW/ND/CPU/NDBUS/NDBusEthernetII.cs, AttachNetwork)
            // bridged to a Microsoft KM-TEST Loopback Adapter: the host's ARP replies arrived as
            // 42-byte frames, the LANCE model accepted them, and the TCP/IP firmware ignored every
            // one - the ND re-sent "who has 192.168.199.1" after each ping and never learned the
            // host's MAC. Every frame it did act on was 60 bytes or longer. Pad to the minimum
            // here, the way the wire would have, for every card and every backend. Frames of 60
            // bytes or more pass through untouched; anything shorter than an Ethernet header is
            // not a frame a wire could carry at all and is passed on as it is, as before.
            if (length >= 14 && length < EthernetManager.MinEthernetFrameBytes && offset >= 0 && offset + length <= frame.Length)
            {
                Array.Copy(frame, offset, _runtPad, 0, length);
                Array.Clear(_runtPad, length, EthernetManager.MinEthernetFrameBytes - length);
                RuntFramesPadded++;
                _controller?.DeliverFrame(_runtPad, 0, EthernetManager.MinEthernetFrameBytes);
                return;
            }

            _controller?.DeliverFrame(frame, offset, length);
        }
    }
}
