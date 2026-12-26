//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Common;

namespace RetroCore.Machines.Base.Console
{
    /// <summary>
    /// Central registry of a machine's CHARACTER devices and the host transports
    /// bridging them — the byte-stream counterpart to the block-oriented
    /// <see cref="Storage.MachineStorageManager"/>.
    /// </summary>
    /// <remarks>
    /// A character device is a byte stream (<see cref="IMachineConsole"/>): a serial
    /// line, a printer, a Hayes "WiFi" modem, or a cassette's tape-byte stream. The
    /// manager owns the set of devices and tracks which <see cref="IConsoleTransport"/>s
    /// (TCP client / TCP server / modem / file / serial) are attached to each — the
    /// state the host's <c>console.attach</c> / <c>console.detach</c> commands act on.
    ///
    /// Devices come from two places:
    ///  - a machine that implements <see cref="IConsoleHost"/> has its serial ports
    ///    auto-registered (see the populate step on machine attach), and
    ///  - dynamic devices (e.g. a mounted cassette) are added via <see cref="RegisterDevice"/>.
    ///
    /// The manager deals ONLY in the <see cref="IConsoleTransport"/> interface, never the
    /// concrete transport types — so it lives in this low layer with no dependency on the
    /// transport packages. The host builds a transport from a textual spec and hands it to
    /// <see cref="Attach(string, IConsoleTransport, string)"/>.
    ///
    /// Mutate from the machine/host thread (the byte data path itself is thread-safe inside each
    /// port + transport). A service on its own thread (the shared serial server's client threads)
    /// asks with <see cref="PostAttach"/> / <see cref="PostDetach"/>, which the machine's thread
    /// carries out in <see cref="ApplyPosted"/>; it may read <see cref="IsBusy"/> and
    /// <see cref="IsShared"/> at any time, which take a lock.
    /// </remarks>
    public sealed class CharacterDeviceManager : ICharacterDeviceRegistry, IBlockTerminalRegistry
    {
        /// <summary>
        /// The connection spec that marks a device as offered by the machine's shared serial
        /// server (the per-port choice <c>shared</c>). No transport is built for it: the server
        /// attaches one when a client picks the port, and detaches it when the client leaves.
        /// </summary>
        public const string SharedSpec = "shared";

        // Guards _attached and _connections: the shared server's client threads read them
        // (IsBusy, IsShared) while the machine thread changes them.
        private readonly object _lock = new object();

        // Attach and detach requests from other threads, carried out in order on the machine thread.
        private readonly System.Collections.Concurrent.ConcurrentQueue<PostedChange> _posted = new System.Collections.Concurrent.ConcurrentQueue<PostedChange>();

        // Registered character devices, by registration order (the order the user sees in
        // console.list). Keyed informally by IMachineConsole.Name (case-insensitive).
        private readonly List<IMachineConsole> _devices = new List<IMachineConsole>();

        // Transports currently attached to devices. One device may have several at once
        // (e.g. a VT100 renderer in the host window AND a TCP listen socket relaying the
        // same byte stream to a remote telnet client).
        private readonly List<AttachedTransport> _attached = new List<AttachedTransport>();

        // The connection each device is SET to (device name -> transport spec), as a machine
        // setting asked for it (a PC/AT "tty0=tcp-server:2323"). Kept even while it cannot be
        // made yet: no host has supplied a builder, or the device is not registered yet.
        private readonly Dictionary<string, string> _connections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // The transport made for each device's setting, so a new setting replaces exactly that one
        // and leaves alone a transport the user attached by hand (console.attach, the Serial ports window).
        private readonly Dictionary<string, IConsoleTransport> _connectionTransports = new Dictionary<string, IConsoleTransport>(StringComparer.OrdinalIgnoreCase);

        // Block terminals (3270 display stations) offered through the shared serial server
        // (2026-12-02). Read by the server's client threads, changed on the machine thread: guarded
        // by _lock.
        private readonly List<IBlockTerminalEndpoint> _blockTerminals = new List<IBlockTerminalEndpoint>();

        // Builds a transport from a spec; supplied by the host, which owns the transport packages.
        private ConsoleTransportBuilder? _transportBuilder;

        /// <summary>
        /// A transport was attached to, or detached from, a character device.
        /// </summary>
        /// <param name="device">
        /// The character device.
        /// </param>
        /// <param name="transport">
        /// The transport.
        /// </param>
        public delegate void CharacterDeviceTransportChanged(IMachineConsole device, IConsoleTransport transport);

        /// <summary>
        /// Builds a host transport from a textual spec such as <c>tcp:server:2323</c>,
        /// <c>tcp:client:host:23</c> or <c>modem</c>.
        /// </summary>
        /// <param name="spec">
        /// The transport spec.
        /// </param>
        /// <returns>
        /// The new transport, not yet attached.
        /// </returns>
        public delegate IConsoleTransport ConsoleTransportBuilder(string spec);

        /// <summary>
        /// Raised just before a transport is attached to a device, so a subscriber can hook the
        /// transport's <see cref="IConsoleTransport.OnStateChanged"/> before it opens (a serial
        /// port opens synchronously inside <see cref="IConsoleTransport.Attach"/>).
        /// </summary>
        public event CharacterDeviceTransportChanged? OnTransportAttached;

        /// <summary>
        /// Raised after a transport was detached from a device.
        /// </summary>
        public event CharacterDeviceTransportChanged? OnTransportDetached;

        /// <summary>Every registered character device, in registration order.</summary>
        public IReadOnlyList<IMachineConsole> Devices => _devices;

        /// <summary>Every transport currently attached across all devices, as a copy taken now.</summary>
        /// <remarks>A copy, so a window can walk it while the machine thread attaches or detaches.</remarks>
        public IReadOnlyList<AttachedTransport> AttachedTransports
        {
            get
            {
                lock (_lock)
                {
                    return _attached.ToArray();
                }
            }
        }

        /// <summary>
        /// Gets the block terminals (3270 display stations) the machine offers through its shared
        /// serial server, as a copy taken now (<see cref="IBlockTerminalRegistry"/>).
        /// </summary>
        public IReadOnlyList<IBlockTerminalEndpoint> BlockTerminals
        {
            get
            {
                lock (_lock)
                {
                    return _blockTerminals.ToArray();
                }
            }
        }

        /// <summary>
        /// Gets the machine's modem phone book (the <c>modem-phonebook</c> setting): every modem of
        /// the machine looks a dialled number up here, the modems the machine builds on its serial
        /// lines and a host's <c>modem</c> console transport alike. One book per machine, for the
        /// machine's life; empty until a setting fills it.
        /// </summary>
        public ModemPhoneBook ModemPhoneBook { get; } = new ModemPhoneBook();

        /// <summary>
        /// Gets or sets the host's transport builder. The manager lives below the transport
        /// packages, so a connection a machine setting asks for can only be made once a host has
        /// supplied this; setting it makes every connection that was waiting for it.
        /// </summary>
        public ConsoleTransportBuilder? TransportBuilder
        {
            get { return _transportBuilder; }
            set
            {
                _transportBuilder = value;
                ApplyAllConnections();
            }
        }

        /// <summary>
        /// Register a character device. Idempotent by <see cref="IMachineConsole.Name"/>
        /// (case-insensitive) — re-registering the same name is a no-op.
        /// </summary>
        /// <param name="device">The byte-stream device to expose. Must not be null.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="device"/> is null.</exception>
        public void RegisterDevice(IMachineConsole device)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));
            if (FindDevice(device.Name) != null) return;
            _devices.Add(device);
            Logger.Log($"[CharDev] Registered '{device.Name}' ({device.Kind})", Logger.LogLevel.Device);
            ApplyConnection(device.Name);
        }

        /// <summary>
        /// Unregister a character device by name, detaching any transports bridged to it
        /// first. Returns <c>true</c> when the device existed and was removed.
        /// </summary>
        /// <param name="name">Device name (case-insensitive).</param>
        /// <returns><c>true</c> when a device was removed.</returns>
        public bool UnregisterDevice(string name)
        {
            IMachineConsole? device = FindDevice(name);
            if (device == null) return false;
            Detach(device.Name);
            _connectionTransports.Remove(device.Name);
            _devices.Remove(device);
            Logger.Log($"[CharDev] Unregistered '{device.Name}'", Logger.LogLevel.Device);
            return true;
        }

        /// <summary>
        /// Offers a block terminal (a 3270 display station) through the machine's shared serial
        /// server. Registering the same object again does nothing.
        /// </summary>
        /// <param name="endpoint">The terminal.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="endpoint"/> is null.</exception>
        public void RegisterBlockTerminal(IBlockTerminalEndpoint endpoint)
        {
            if (endpoint == null) throw new ArgumentNullException(nameof(endpoint));
            lock (_lock)
            {
                for (int i = 0; i < _blockTerminals.Count; i++)
                {
                    if (ReferenceEquals(_blockTerminals[i], endpoint)) return;
                }
                _blockTerminals.Add(endpoint);
            }
            Logger.Log($"[CharDev] Registered block terminal {endpoint.Kind} at {endpoint.Address}", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Stops offering a block terminal through the shared serial server. A client already on it
        /// is not disconnected here: the terminal's own device ends its connection when it goes.
        /// </summary>
        /// <param name="endpoint">The terminal.</param>
        /// <returns>True when it was registered.</returns>
        public bool UnregisterBlockTerminal(IBlockTerminalEndpoint endpoint)
        {
            if (endpoint == null) return false;
            lock (_lock)
            {
                for (int i = 0; i < _blockTerminals.Count; i++)
                {
                    if (!ReferenceEquals(_blockTerminals[i], endpoint)) continue;
                    _blockTerminals.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// True when the named device has at least one transport on it — i.e. it is in use and
        /// should not be offered to another client (see <see cref="ICharacterDeviceRegistry"/>).
        /// Requests still waiting for the machine thread count as done: a transport with a
        /// detach asked for (<see cref="PostDetach"/>) no longer counts, one with an attach asked
        /// for (<see cref="PostAttach"/>) already does.
        /// </summary>
        /// <param name="deviceName">Device name (case-insensitive).</param>
        /// <returns><c>true</c> when a transport is, or is about to be, attached to that device.</returns>
        /// <remarks>
        /// Why waiting requests count (2026-11-18): a shared-server client that leaves a port asks
        /// for the detach and shows its menu at once, before the machine thread has carried the
        /// detach out. Counting only what is attached showed the port it had just left as "busy -
        /// in use on this computer" and refused it when picked again.
        /// </remarks>
        public bool IsBusy(string deviceName)
        {
            if (string.IsNullOrEmpty(deviceName)) return false;
            PostedChange[] waiting = _posted.IsEmpty ? Array.Empty<PostedChange>() : _posted.ToArray();
            lock (_lock)
            {
                for (int i = 0; i < _attached.Count; i++)
                {
                    if (string.Equals(_attached[i].Device.Name, deviceName, StringComparison.OrdinalIgnoreCase)
                        && !DetachIsWaiting(waiting, 0, _attached[i].Transport))
                        return true;
                }
            }
            for (int i = 0; i < waiting.Length; i++)
            {
                if (waiting[i].Attach && string.Equals(waiting[i].DeviceName, deviceName, StringComparison.OrdinalIgnoreCase)
                    && !DetachIsWaiting(waiting, i + 1, waiting[i].Transport))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// True when the named device is set to be offered by the machine's shared serial server:
        /// its connection (<see cref="SetConnection"/>) is <see cref="SharedSpec"/>.
        /// </summary>
        /// <param name="deviceName">Device name (case-insensitive).</param>
        /// <returns><c>true</c> when the device is shared.</returns>
        public bool IsShared(string deviceName)
        {
            if (string.IsNullOrEmpty(deviceName)) return false;
            lock (_lock)
            {
                return _connections.TryGetValue(deviceName, out string? spec)
                    && string.Equals(spec, SharedSpec, StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>
        /// Asks, from any thread, for a transport to be attached to a device; carried out on the
        /// machine thread by <see cref="ApplyPosted"/>.
        /// </summary>
        /// <param name="deviceName">Target device name.</param>
        /// <param name="transport">The transport to attach.</param>
        /// <param name="spec">Origin label, for diagnostics.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="transport"/> is null.</exception>
        public void PostAttach(string deviceName, IConsoleTransport transport, string spec)
        {
            if (transport == null) throw new ArgumentNullException(nameof(transport));
            _posted.Enqueue(new PostedChange(deviceName ?? string.Empty, transport, spec ?? string.Empty, attach: true));
        }

        /// <summary>
        /// Asks, from any thread, for one transport to be detached; carried out on the machine
        /// thread by <see cref="ApplyPosted"/>, after every request asked before it.
        /// </summary>
        /// <param name="transport">The transport to detach.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="transport"/> is null.</exception>
        public void PostDetach(IConsoleTransport transport)
        {
            if (transport == null) throw new ArgumentNullException(nameof(transport));
            _posted.Enqueue(new PostedChange(string.Empty, transport, string.Empty, attach: false));
        }

        /// <summary>
        /// Carries out the attach and detach requests other threads made, in the order they were
        /// made. Call on the machine thread; <see cref="MachineBase.DrainConsoleInput"/> does.
        /// </summary>
        /// <returns>The number of requests carried out.</returns>
        public int ApplyPosted()
        {
            int done = 0;
            // Each request is carried out first and only then taken off the queue, so IsBusy,
            // asked from another thread, always finds it in one of the two places: still waiting,
            // or done. Taking it off first left a moment where a port being left was in neither
            // and counted as busy (found 2026-11-18 by tracing a shared-server test that failed
            // about one run in two). Only this thread takes requests off, so a peek is safe.
            while (_posted.TryPeek(out PostedChange? change))
            {
                try
                {
                    if (change.Attach)
                    {
                        try
                        {
                            if (!Attach(change.DeviceName, change.Transport, change.Spec))
                            {
                                Logger.Log($"[CharDev] '{change.DeviceName}': no such device for {change.Transport.Name}", Logger.LogLevel.Error);
                            }
                        }
                        catch (InvalidOperationException ex)
                        {
                            // The port already has a connection (one per port). Said in the log as
                            // an error, and the refused transport is closed so its client is let go.
                            Logger.Log($"[CharDev] {change.Transport.Name} refused: {ex.Message}", Logger.LogLevel.Error);
                            change.Transport.Detach();
                        }
                    }
                    else
                    {
                        DetachTransport(change.Transport);
                    }
                }
                finally
                {
                    // Off the queue even when the request threw, as before, so one bad request
                    // cannot be carried out again on every call.
                    _posted.TryDequeue(out _);
                }
                done++;
            }
            return done;
        }

        /// <summary>Find a registered device by name (case-insensitive), or null.</summary>
        /// <param name="name">Device name.</param>
        /// <returns>The device, or null when no device has that name.</returns>
        public IMachineConsole? FindDevice(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < _devices.Count; i++)
            {
                if (string.Equals(_devices[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return _devices[i];
            }
            return null;
        }

        /// <summary>
        /// Attach an already-built transport to a named device and start moving bytes.
        /// The host constructs the transport from its textual spec (the manager keeps no
        /// dependency on the concrete transport types) and passes the spec along as a label
        /// for diagnostics.
        /// </summary>
        /// <param name="deviceName">Target device name (from <see cref="Devices"/>).</param>
        /// <param name="transport">The transport to attach. Must not be null.</param>
        /// <param name="spec">The spec/label the transport was built from (diagnostics only).</param>
        /// <returns><c>true</c> when attached; <c>false</c> when no device has that name.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="transport"/> is null.</exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the device already has a transport; the message names it. Detach first.
        /// </exception>
        public bool Attach(string deviceName, IConsoleTransport transport, string spec)
        {
            if (transport == null) throw new ArgumentNullException(nameof(transport));
            IMachineConsole? device = FindDevice(deviceName);
            if (device == null) return false;

            // One transport per port. Two would send every byte the machine writes to both and
            // feed both hosts' bytes into one port, mixed: a TDV 2200 on nd100x showed every
            // character twice and lost 1231 bytes to a full input buffer (2026-12-11), after a
            // second console.attach landed on top of the one the saved port settings had made.
            lock (_lock)
            {
                for (int i = 0; i < _attached.Count; i++)
                {
                    if (ReferenceEquals(_attached[i].Device, device))
                    {
                        throw new InvalidOperationException(
                            "'" + device.Name + "' already has a connection (" + _attached[i].Spec
                            + "). Run console.detach " + device.Name + " first.");
                    }
                }
            }

            OnTransportAttached?.Invoke(device, transport);
            transport.Attach(device);
            lock (_lock)
            {
                _attached.Add(new AttachedTransport(device, transport, spec ?? string.Empty));
            }
            Logger.Log($"[CharDev] Attached {transport.Name} to '{device.Name}'", Logger.LogLevel.Machine);
            return true;
        }

        /// <summary>
        /// Detach every transport bridged to the named device, or every transport on every
        /// device when <paramref name="deviceName"/> is null.
        /// </summary>
        /// <param name="deviceName">Device name (case-insensitive), or null for all.</param>
        /// <returns>The number of transports detached.</returns>
        public int Detach(string? deviceName)
        {
            int detached = 0;
            for (int i = _attached.Count - 1; i >= 0; i--)
            {
                AttachedTransport entry = _attached[i];
                if (deviceName != null && !string.Equals(entry.Device.Name, deviceName, StringComparison.OrdinalIgnoreCase))
                    continue;
                try { entry.Transport.Detach(); } catch { /* tear-down must not throw out of detach-all */ }
                lock (_lock)
                {
                    _attached.RemoveAt(i);
                }
                OnTransportDetached?.Invoke(entry.Device, entry.Transport);
                detached++;
            }
            return detached;
        }

        /// <summary>
        /// Detaches one transport, whichever device it is on.
        /// </summary>
        /// <param name="transport">
        /// The transport to detach.
        /// </param>
        /// <returns>
        /// True when it was attached here.
        /// </returns>
        public bool DetachTransport(IConsoleTransport transport)
        {
            for (int i = _attached.Count - 1; i >= 0; i--)
            {
                AttachedTransport entry = _attached[i];
                if (!ReferenceEquals(entry.Transport, transport)) continue;
                try { entry.Transport.Detach(); } catch { /* tear-down must not throw */ }
                lock (_lock)
                {
                    _attached.RemoveAt(i);
                }
                OnTransportDetached?.Invoke(entry.Device, entry.Transport);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Sets what a device is connected to, as a machine setting asks: replaces the transport an
        /// earlier setting made for that device, and makes the new one at once when a host builder is
        /// present and the device is registered (otherwise as soon as both are).
        /// </summary>
        /// <param name="deviceName">
        /// Device name (case-insensitive).
        /// </param>
        /// <param name="transportSpec">
        /// The transport spec, or an empty string for no transport.
        /// </param>
        /// <remarks>
        /// A transport attached by hand (<c>console.attach</c>, the Serial ports window) is left alone.
        /// A transport that cannot be made (a TCP port already in use) is reported in the log as an
        /// error and the device stays without it; the setting itself is kept.
        /// </remarks>
        public void SetConnection(string deviceName, string transportSpec)
        {
            if (string.IsNullOrEmpty(deviceName)) throw new ArgumentException("A device name is required.", nameof(deviceName));
            lock (_lock)
            {
                _connections[deviceName] = transportSpec ?? string.Empty;
            }
            ApplyConnection(deviceName);
        }

        /// <summary>
        /// Gets the transport spec a device is set to, or an empty string when none.
        /// </summary>
        /// <param name="deviceName">
        /// Device name (case-insensitive).
        /// </param>
        /// <returns>
        /// The spec given to <see cref="SetConnection"/>, or an empty string.
        /// </returns>
        public string ConnectionOf(string deviceName)
        {
            lock (_lock)
            {
                return _connections.TryGetValue(deviceName, out string? spec) ? spec : string.Empty;
            }
        }

        // True when a detach of this transport is among the waiting requests from index 'from' on
        // (IsBusy: a request asked later undoes the attach before it).
        private static bool DetachIsWaiting(PostedChange[] waiting, int from, IConsoleTransport transport)
        {
            for (int i = from; i < waiting.Length; i++)
            {
                if (!waiting[i].Attach && ReferenceEquals(waiting[i].Transport, transport))
                    return true;
            }
            return false;
        }

        // Makes every set connection that can be made now.
        private void ApplyAllConnections()
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                ApplyConnection(_devices[i].Name);
            }
        }

        // Replaces the transport made for this device's setting with one built from the setting.
        private void ApplyConnection(string deviceName)
        {
            string? spec;
            lock (_lock)
            {
                if (!_connections.TryGetValue(deviceName, out spec)) return;
            }

            if (_connectionTransports.TryGetValue(deviceName, out IConsoleTransport? old))
            {
                DetachTransport(old);
                _connectionTransports.Remove(deviceName);
            }

            // "shared" builds nothing: the shared serial server attaches a transport when a client
            // picks the port, and detaches it when the client leaves.
            if (spec.Length == 0 || string.Equals(spec, SharedSpec, StringComparison.OrdinalIgnoreCase)) return;
            if (_transportBuilder == null || FindDevice(deviceName) == null) return;

            IConsoleTransport transport;
            try
            {
                transport = _transportBuilder(spec);
            }
            catch (ArgumentException ex)
            {
                Logger.Log($"[CharDev] '{deviceName}': cannot connect to '{spec}': {ex.Message}", Logger.LogLevel.Error);
                return;
            }

            try
            {
                Attach(deviceName, transport, spec);
            }
            catch (Exception ex) when (ex is System.Net.Sockets.SocketException || ex is InvalidOperationException || ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                // The host resource is not there (a TCP port in use, a COM port held by another
                // program). Said in the log as an error; the device is left without a transport.
                Logger.Log($"[CharDev] '{deviceName}': cannot connect to '{spec}': {ex.Message}", Logger.LogLevel.Error);
                DetachTransport(transport);
                return;
            }

            _connectionTransports[deviceName] = transport;
        }

        /// <summary>One attach or detach request from another thread.</summary>
        private sealed class PostedChange
        {
            internal PostedChange(string deviceName, IConsoleTransport transport, string spec, bool attach)
            {
                DeviceName = deviceName;
                Transport = transport;
                Spec = spec;
                Attach = attach;
            }

            /// <summary>The device to attach to; empty for a detach.</summary>
            internal string DeviceName { get; }

            /// <summary>The transport to attach or detach.</summary>
            internal IConsoleTransport Transport { get; }

            /// <summary>The origin label of an attach.</summary>
            internal string Spec { get; }

            /// <summary>True for an attach, false for a detach.</summary>
            internal bool Attach { get; }
        }

        /// <summary>One transport attached to one character device.</summary>
        public sealed class AttachedTransport
        {
            /// <summary>The character device the transport is bridging.</summary>
            public IMachineConsole Device { get; }

            /// <summary>The attached transport instance.</summary>
            public IConsoleTransport Transport { get; }

            /// <summary>The spec/label the transport was built from — diagnostics only.</summary>
            public string Spec { get; }

            /// <summary>Construct an entry pairing a device with an attached transport and its source spec.</summary>
            /// <param name="device">The bridged device.</param>
            /// <param name="transport">The attached transport.</param>
            /// <param name="spec">The source spec/label.</param>
            internal AttachedTransport(IMachineConsole device, IConsoleTransport transport, string spec)
            {
                Device = device;
                Transport = transport;
                Spec = spec;
            }
        }
    }
}
