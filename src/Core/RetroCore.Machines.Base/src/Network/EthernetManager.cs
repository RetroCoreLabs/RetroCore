//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Network;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Base.Scheduler;
using RetroIO.Network.Ethernet;

namespace RetroCore.Machines.Base.Network
{
    /// <summary>
    /// The single place a machine's Ethernet traffic is routed. Emulated NIC
    /// controllers register here (<see cref="Register"/>); the manager forwards every
    /// transmit to the configured host <see cref="IEthernetBackend"/> and delivers
    /// every received frame back to the controllers. The host picks the backend
    /// (drop / loopback / pcap) once via <see cref="SetBackend"/> — no machine or chip
    /// change is needed to go from "no networking" to a real wire.
    /// </summary>
    /// <remarks>
    /// Symmetric to the block <c>StorageManager</c> and the byte-stream
    /// <c>CharacterDeviceManager</c> on <see cref="MachineBase"/>: a machine-agnostic
    /// router that owns the host-side endpoint and the registered devices. Always
    /// present (empty until a controller registers); the default backend is "none",
    /// which simply drops transmits and never receives, so a machine with a NIC runs
    /// cleanly with no host networking attached.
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

        /// <summary>The registered NIC controllers, in registration order.</summary>
        private readonly List<IEthernetController> _controllers = new List<IEthernetController>();

        /// <summary>The current host backend, or <c>null</c> when none is attached (transmits are dropped).</summary>
        private IEthernetBackend? _backend;

        /// <summary>
        /// For each entry of <see cref="_controllers"/>, the station address the backend was last
        /// told (RetroIO <see cref="IEthernetGuestAddresses"/>); all zeros for none.
        /// </summary>
        private readonly List<byte[]> _announced = new List<byte[]>();

        /// <summary>Addresses of removed cards still to be taken off the backend on the next poll.</summary>
        private readonly List<byte[]> _pendingRemovals = new List<byte[]>();

        /// <summary>The backend <see cref="_announced"/> refers to; a new backend is told everything again.</summary>
        private IEthernetBackend? _announcedTo;

        /// <summary>
        /// Scratch buffer for a padded copy of a short received frame. Received frames are
        /// delivered on the emulation thread one at a time and every card copies the bytes out
        /// before returning (the <see cref="IEthernetController.DeliverFrame"/> contract), so one
        /// buffer is enough.
        /// </summary>
        private readonly byte[] _runtPad = new byte[MinEthernetFrameBytes];

        /// <summary>
        /// The emulated dial-up ISP a modem on this machine is calling, or <c>null</c>: it uses
        /// the network too, and is polled with the backend (Nuget/TODO.md item 18).
        /// </summary>
        private RetroCore.Machines.Base.Console.IDialUpService? _dialUp;

        /// <summary>The machine's scheduler, or <c>null</c> before it has one.</summary>
        private DeviceScheduler? _scheduler;

        /// <summary>The device that polls the backend, once it is registered with <see cref="_scheduler"/>.</summary>
        private HostPoller? _poller;

        // ── Properties ──

        /// <summary>
        /// Gets the host backend currently carrying traffic, or <c>null</c> when none is attached.
        /// </summary>
        /// <value>
        /// The active <see cref="IEthernetBackend"/>, or <c>null</c>.
        /// </value>
        public IEthernetBackend? Backend => _backend;

        /// <summary>
        /// Gets the registered NIC controllers.
        /// </summary>
        /// <value>
        /// The controllers, in registration order.
        /// </value>
        public IReadOnlyList<IEthernetController> Controllers => _controllers;

        /// <summary>Gets the number of frames a NIC has TRANSMITTED toward the wire since attach.</summary>
        public long TxFrames { get; private set; }

        /// <summary>Gets the number of frames DELIVERED from the wire to the NIC(s) since attach.</summary>
        public long RxFrames { get; private set; }

        /// <summary>
        /// Gets the number of received frames padded up to <see cref="MinEthernetFrameBytes"/>.
        /// Shown by <c>net.status</c>; a non-zero count means the segment is a software adapter.
        /// </summary>
        public long RuntFramesPadded { get; private set; }

        // ── Public methods ──

        /// <summary>
        /// Registers a NIC controller so its traffic is routed over the manager's backend.
        /// </summary>
        /// <remarks>
        /// Idempotent — registering the same controller twice is a no-op. Wires the
        /// controller's <see cref="IEthernetController.FrameTransmitted"/> to the backend;
        /// received frames are delivered to every registered controller (each chip filters
        /// by its own MAC).
        /// </remarks>
        /// <param name="controller">The controller to register.</param>
        public void Register(IEthernetController controller)
        {
            if (controller == null)
            {
                return;
            }

            for (int i = 0; i < _controllers.Count; i++)
            {
                if (ReferenceEquals(_controllers[i], controller))
                {
                    return;
                }
            }

            _controllers.Add(controller);
            _announced.Add(new byte[6]);
            controller.FrameTransmitted += OnControllerTransmit;
            StartPolling();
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
        /// A controller that is not registered is ignored.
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

            for (int i = 0; i < _controllers.Count; i++)
            {
                if (ReferenceEquals(_controllers[i], controller))
                {
                    _controllers.RemoveAt(i);
                    if (!IsZeroAddress(_announced[i]))
                    {
                        // Told to the backend on the next Poll, the thread that calls Send.
                        _pendingRemovals.Add(_announced[i]);
                    }
                    _announced.RemoveAt(i);
                    controller.FrameTransmitted -= OnControllerTransmit;
                    return;
                }
            }
        }

        /// <summary>
        /// Attaches (or replaces) the host backend that carries the registered controllers' traffic.
        /// </summary>
        /// <remarks>
        /// Detaches the previous backend's receive wiring first, then attaches the new one.
        /// Passing <c>null</c> detaches networking entirely (transmits are then dropped).
        /// The caller decides when to <see cref="Start"/> the backend.
        /// </remarks>
        /// <param name="backend">The backend to attach, or <c>null</c> to detach.</param>
        public void SetBackend(IEthernetBackend? backend)
        {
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
        /// backend they name, or detaches networking for <c>none</c>. Every machine calls this
        /// one method, so every machine treats the same value the same way.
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
        /// an .ini file meant two different things.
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
                Stop();
                SetBackend(null);
                return;
            }

            bool link = HostNetworkOptions.IsLink(net);
            if (net != HostNetworkOptions.Pcap && net != HostNetworkOptions.Nat && !link)
            {
                throw new ArgumentException(
                    "Unknown net value '" + net + "'. Use one of: " + HostNetworkOptions.NetValues.Replace("|", ", ")
                    + ", or tcp:HOST:PORT.",
                    nameof(mode));
            }

            // The NAT and the links to other emulators have no adapter: net-device names a pcap adapter only.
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
            SetBackend(backend);
            if (backend != null)
            {
                Start();
            }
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
        /// Drains any received frames buffered by the backend, delivering them to the
        /// registered controllers on the CALLING thread, which is the emulation thread: the machine's
        /// scheduler calls this <see cref="HostPollHz"/> times a second, and the host once per picture
        /// (no-op when no backend is attached).
        /// </summary>
        public void Poll()
        {
            AnnounceGuestAddresses();
            _backend?.Poll();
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
            if (_scheduler == null || _poller != null || _controllers.Count == 0) return;
            _poller = new HostPoller(this);
            _scheduler.RegisterDeviceByFrequency(_poller, HostPollHz);
        }

        /// <summary>
        /// Gives a backend that filters by card address (<see cref="IEthernetGuestAddresses"/>)
        /// every card's current station address (<see cref="IEthernetStationAddress"/>): a new
        /// address is added, a changed one removed and the new one added, a removed card's taken
        /// off. Runs at the start of <see cref="Poll"/>, on the emulation thread, which is the
        /// thread that calls <see cref="IEthernetBackend.Send"/> as RetroIO asks. Reading the
        /// addresses on every poll follows a guest that reprograms its card without an event.
        /// </summary>
        private void AnnounceGuestAddresses()
        {
            IEthernetGuestAddresses? addresses = _backend as IEthernetGuestAddresses;
            if (addresses == null)
            {
                _pendingRemovals.Clear();
                return;
            }
            if (!ReferenceEquals(_announcedTo, _backend))
            {
                // A new backend knows no card yet.
                _announcedTo = _backend;
                _pendingRemovals.Clear();
                for (int i = 0; i < _announced.Count; i++)
                {
                    Array.Clear(_announced[i]);
                }
            }
            for (int i = 0; i < _pendingRemovals.Count; i++)
            {
                addresses.RemoveGuestAddress(_pendingRemovals[i]);
            }
            _pendingRemovals.Clear();

            Span<byte> now = stackalloc byte[6];
            for (int i = 0; i < _controllers.Count; i++)
            {
                IEthernetStationAddress? station = _controllers[i] as IEthernetStationAddress;
                if (station == null || !station.TryGetStationAddress(now))
                {
                    now.Clear();
                }
                byte[] told = _announced[i];
                if (now.SequenceEqual(told))
                {
                    continue;
                }
                if (!IsZeroAddress(told))
                {
                    addresses.RemoveGuestAddress(told);
                }
                if (!IsZeroAddress(now))
                {
                    addresses.AddGuestAddress(now);
                }
                now.CopyTo(told);
            }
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

        /// <summary>Routes a controller's transmitted frame onto the wire.</summary>
        private void OnControllerTransmit(byte[] frame, int offset, int length)
        {
            TxFrames++;
            _backend?.Send(frame, offset, length);
        }

        /// <summary>Delivers a frame received from the wire to every registered controller.</summary>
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
            if (length >= 14 && length < MinEthernetFrameBytes && offset >= 0 && offset + length <= frame.Length)
            {
                Array.Copy(frame, offset, _runtPad, 0, length);
                Array.Clear(_runtPad, length, MinEthernetFrameBytes - length);
                RuntFramesPadded++;
                for (int i = 0; i < _controllers.Count; i++)
                {
                    _controllers[i].DeliverFrame(_runtPad, 0, MinEthernetFrameBytes);
                }
                return;
            }

            for (int i = 0; i < _controllers.Count; i++)
            {
                _controllers[i].DeliverFrame(frame, offset, length);
            }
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
