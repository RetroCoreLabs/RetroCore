//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — excluded from the net10.0-browser build (the server listens on a raw TCP port;
// browsers connect OUT via the WebSocket-gateway transport instead).
#if !BROWSER
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Network;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// The telnet side of a machine's shared serial server (design
    /// <c>serial-port-shared-server-design.md</c>): ONE TCP port for all of the machine's shared
    /// serial ports. A client connects, sees the shared ports with free or busy, picks one, and is
    /// on that port's line until it leaves or brings the menu back with the menu key.
    /// </summary>
    /// <remarks>
    /// <para>Only ports set to <c>shared</c> are offered (<see cref="ICharacterDeviceRegistry.IsShared"/>).
    /// Busy ports are listed as busy, with who holds them, and cannot be picked. Enter takes the
    /// first free port. When no port is free the client is told so and disconnected.</para>
    /// <para>The menu key (<see cref="SharedSerialServerOptions.MenuKey"/>, default Ctrl+^) then M
    /// brings the menu back without dropping the connection; leaving a port, either way, frees it,
    /// and a machine whose port carrier follows the client (the PC's <c>shared</c> choice) sees
    /// carrier lost.</para>
    /// <para>By default only this computer and the local network may connect
    /// (<see cref="SharedSerialServerOptions.LocalNetworkOnly"/>); anyone else is told so and
    /// disconnected.</para>
    /// <para>Threads: one accept thread, one thread per client. What a client sees after the
    /// telnet greeting is <see cref="SharedPortClient"/>, the same as for an SSH client
    /// (<see cref="SshPortSelectorServer"/>).</para>
    /// <para>3270 terminals (2026-12-02, serial-port-shared-server-design.md "3270 terminals"): while
    /// 3270 mode is on (<see cref="SharedSerialServerOptions.Block3270Mode"/>; by default whenever the
    /// machine offers a 3270 display station), each client is first asked for its terminal type
    /// (<see cref="TerminalTypeProbe"/>). A TN3270 client is handed to a display station
    /// (<see cref="SharedBlockTerminalClient"/>) and never sees the menu; any other client gets the
    /// greeting and the menu as before. With 3270 mode off nothing is asked and a client sees
    /// exactly what it saw before 3270 mode existed.</para>
    /// </remarks>
    public sealed class TelnetPortSelectorServer
    {
        // Telnet greeting: server echoes (WILL ECHO), character-at-a-time (WILL SGA), no linemode.
        private static readonly byte[] Greeting =
        {
            255, 251, 1,    // IAC WILL ECHO
            255, 251, 3,    // IAC WILL SGA (suppress go-ahead)
            255, 254, 34,   // IAC DONT LINEMODE
        };

        private readonly ICharacterDeviceRegistry _registry;
        private readonly int _port;
        private readonly bool _stripIac;
        private readonly SharedSerialServerOptions _options;
        private readonly SharedPortTable _table;

        private readonly object _lock = new object();
        private readonly List<SharedPortClient> _sessions = new List<SharedPortClient>();
        private readonly List<SharedBlockTerminalClient> _blockSessions = new List<SharedBlockTerminalClient>();

        // One listener per address of the listen setting (a card can have several IPv4 addresses).
        private readonly List<TcpListener> _listeners = new List<TcpListener>();
        private string _startProblem = string.Empty;
        private volatile bool _shutdown;

        /// <summary>Create a server with the default settings.</summary>
        /// <param name="registry">The machine's character-device registry.</param>
        /// <param name="port">TCP port to listen on (0 picks a free one).</param>
        /// <param name="stripIac">Strip RFC 854 IAC from what clients type (default true). Use false for binary 8-bit guests.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="registry"/> is null.</exception>
        public TelnetPortSelectorServer(ICharacterDeviceRegistry registry, int port, bool stripIac = true)
            : this(registry, port, new SharedSerialServerOptions(), stripIac)
        {
        }

        /// <summary>Create a server.</summary>
        /// <param name="registry">The machine's character-device registry.</param>
        /// <param name="port">TCP port to listen on (0 picks a free one).</param>
        /// <param name="options">Who may connect, the menu key and the menu's top line.</param>
        /// <param name="stripIac">Strip RFC 854 IAC from what clients type (default true).</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="registry"/> or <paramref name="options"/> is null.</exception>
        public TelnetPortSelectorServer(ICharacterDeviceRegistry registry, int port, SharedSerialServerOptions options, bool stripIac = true)
            : this(registry, port, options, new SharedPortTable(), stripIac)
        {
        }

        /// <summary>Create a server that shares its list of who holds which port with another server of the same machine.</summary>
        /// <param name="registry">The machine's character-device registry.</param>
        /// <param name="port">TCP port to listen on (0 picks a free one).</param>
        /// <param name="options">Who may connect, the menu key and the menu's top line.</param>
        /// <param name="table">Who holds which shared port; give the telnet and the SSH server of one machine the same table, so each shows who holds a port taken through the other.</param>
        /// <param name="stripIac">Strip RFC 854 IAC from what clients type (default true).</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="registry"/>, <paramref name="options"/> or <paramref name="table"/> is null.</exception>
        public TelnetPortSelectorServer(ICharacterDeviceRegistry registry, int port, SharedSerialServerOptions options, SharedPortTable table, bool stripIac = true)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _table = table ?? throw new ArgumentNullException(nameof(table));
            _port = port;
            _stripIac = stripIac;
        }

        /// <summary>The port the server listens on (the actual bound port after <see cref="Start"/> when 0 was requested).</summary>
        public int Port => _listeners.Count > 0 && _listeners[0].LocalEndpoint is IPEndPoint ep ? ep.Port : _port;

        /// <summary>Gets why the last <see cref="Start"/> failed, in plain words; empty when it did not.</summary>
        public string StartProblem => _startProblem;

        /// <summary>Number of shared ports a client is on now (of this server, and of any server sharing its table).</summary>
        public int ActiveBindingCount => _table.Count;

        /// <summary>Gets the settings the server runs with.</summary>
        public SharedSerialServerOptions Options => _options;

        /// <summary>
        /// The machine's shared ports now, each with free or busy and who holds it: what a client
        /// sees, and what <c>console.mux status</c> shows.
        /// </summary>
        /// <returns>The list.</returns>
        public List<SharedPortEntry> SnapshotPorts()
        {
            return SharedPortMenu.List(_registry, _table);
        }

        /// <summary>
        /// Gets a value indicating whether 3270 mode is on now: clients are asked for their terminal
        /// type, and TN3270 clients are given display stations, TN3270 printer clients 3287 printers
        /// (<see cref="SharedSerialServerOptions.Block3270Mode"/>). Auto is on when the machine offers
        /// a 3270 display station or a 3287 printer.
        /// </summary>
        public bool Is3270ModeOn
        {
            get
            {
                if (_options.Block3270Mode == SharedServer3270Mode.Off) return false;
                if (_options.Block3270Mode == SharedServer3270Mode.On) return true;
                if (_registry is not IBlockTerminalRegistry blocks) return false;
                IReadOnlyList<IBlockTerminalEndpoint> all = blocks.BlockTerminals;
                for (int i = 0; i < all.Count; i++)
                {
                    // A 3287 printer counts too: a printer client must also be asked for its type.
                    if (string.Equals(all[i].Kind, Tn3270TerminalType.KindDisplay, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(all[i].Kind, Tn3270TerminalType.KindPrinter, StringComparison.OrdinalIgnoreCase)) return true;
                }
                return false;
            }
        }

        /// <summary>
        /// The machine's 3270 display stations offered through this server, each with who holds it:
        /// what <c>console.mux status</c> can show next to the serial ports.
        /// </summary>
        /// <returns>The stations, possibly none.</returns>
        public IReadOnlyList<IBlockTerminalEndpoint> SnapshotBlockTerminals()
        {
            return _registry is IBlockTerminalRegistry blocks ? blocks.BlockTerminals : Array.Empty<IBlockTerminalEndpoint>();
        }

        /// <summary>Start listening + accepting. Returns false when the port can't be bound.</summary>
        /// <returns><c>true</c> when the listener started.</returns>
        public bool Start()
        {
            _startProblem = string.Empty;
            if (!HostListenAddresses.TryResolve(_options.ListenAddress, out IPAddress[] addresses, out string error))
            {
                _startProblem = "listen setting: " + error;
                return false;
            }
            int port = _port;
            try
            {
                for (int i = 0; i < addresses.Length; i++)
                {
                    TcpListener listener = new TcpListener(addresses[i], port);
                    listener.Start();
                    _listeners.Add(listener);
                    // Port 0 picks a free port on the first address; the others take the same one.
                    if (port == 0 && listener.LocalEndpoint is IPEndPoint picked) port = picked.Port;
                }
            }
            catch (SocketException ex)
            {
                _startProblem = "could not bind TCP port " + port + " (" + ex.Message + ").";
                for (int i = 0; i < _listeners.Count; i++) _listeners[i].Stop();
                _listeners.Clear();
                return false;
            }
            _shutdown = false;
            for (int i = 0; i < _listeners.Count; i++)
            {
                Thread accept = new Thread(AcceptLoop) { IsBackground = true, Name = "SharedSerialServer.Telnet.Accept " + _listeners[i].LocalEndpoint };
                accept.Start(_listeners[i]);
            }
            return true;
        }

        /// <summary>Stop accepting, disconnect every client and free every port they were on.</summary>
        public void Stop()
        {
            _shutdown = true;
            for (int i = 0; i < _listeners.Count; i++)
            {
                try { _listeners[i].Stop(); } catch (SocketException) { /* stopping must not throw */ }
            }
            _listeners.Clear();

            SharedPortClient[] snapshot;
            SharedBlockTerminalClient[] blocks;
            lock (_lock)
            {
                snapshot = _sessions.ToArray();
                _sessions.Clear();
                blocks = _blockSessions.ToArray();
                _blockSessions.Clear();
            }
            for (int i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].Close();
            }
            // A 3270 client's thread sees its socket close and frees its display station.
            for (int i = 0; i < blocks.Length; i++)
            {
                blocks[i].Close();
            }
        }

        private void AcceptLoop(object? state)
        {
            TcpListener listener = (TcpListener)state!;
            while (!_shutdown)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch (SocketException) { break; }            // listener stopped
                catch (ObjectDisposedException) { break; }

                IPAddress address = client.Client.RemoteEndPoint is IPEndPoint remote ? remote.Address : IPAddress.None;
                if (_options.LocalNetworkOnly && !SharedSerialServerOptions.IsLocalNetwork(address))
                {
                    Refuse(client, "This server takes telnet connections from this computer and the local network only.");
                    continue;
                }

                if (Is3270ModeOn)
                {
                    // Asking for the terminal type can take up to the wait setting: on the client's
                    // own thread, so the next client is accepted meanwhile.
                    TcpClient asked = client;
                    IPAddress from = address;
                    Thread probe = new Thread(() => ServeAfterProbe(asked, from)) { IsBackground = true, Name = "SharedSerialServer.Telnet.Client" };
                    probe.Start();
                    continue;
                }

                // 3270 mode off: exactly the path from before 3270 mode existed.
                StartMenuClient(client, address, null);
            }
        }

        // A client of 3270 mode: asks what it is, then gives it a display station or the menu.
        private void ServeAfterProbe(TcpClient client, IPAddress address)
        {
            TerminalTypeProbe probe = new TerminalTypeProbe();
            if (!probe.Run(client, _options.TerminalTypeWaitMilliseconds) || _shutdown)
            {
                client.Close();   // left while being asked, or the server stopped meanwhile
                return;
            }

            string? type = probe.TerminalTypeText;
            if (type != null && Tn3270TerminalType.Parse(type, _options.Default3270Model).Is3270)
            {
                TelnetClientLink raw;
                string serverEnd, clientEnd;
                try
                {
                    // Read while the socket is open: the 3270 station's greeting shows both.
                    serverEnd = client.Client.LocalEndPoint?.ToString() ?? string.Empty;
                    clientEnd = client.Client.RemoteEndPoint?.ToString() ?? string.Empty;
                    raw = new TelnetClientLink(client, address, false, "tn3270", null);
                }
                catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException || ex is InvalidOperationException)
                {
                    client.Close();
                    return;
                }
                SharedBlockTerminalClient block = new SharedBlockTerminalClient(_registry as IBlockTerminalRegistry, _options, raw,
                    type, probe.Sent, probe.Received, ForgetBlock, serverEnd, clientEnd);
                lock (_lock) { _blockSessions.Add(block); }
                block.Run();
                return;
            }

            // A plain telnet client: what it sent while being asked is read again by the menu.
            StartMenuClient(client, address, probe.Received).Run();
        }

        // The greeting and the serial port menu for a client. With 'alreadyRead' null the client
        // gets its own thread (the accept loop's path); otherwise the caller runs the returned
        // session on its thread.
        private SharedPortClientRunner StartMenuClient(TcpClient client, IPAddress address, byte[]? alreadyRead)
        {
            TelnetClientLink link;
            try
            {
                link = alreadyRead == null
                    ? new TelnetClientLink(client, address, _stripIac)
                    : new TelnetClientLink(client, address, _stripIac, "telnet", alreadyRead);
                link.Write(Greeting);
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is SocketException || ex is ObjectDisposedException || ex is InvalidOperationException)
            {
                client.Close();   // gone before the greeting
                return new SharedPortClientRunner(null);
            }
            SharedPortClient session = new SharedPortClient(_registry, _table, _options, link, "shared-telnet:" + Port, Forget);
            lock (_lock) { _sessions.Add(session); }
            if (alreadyRead != null) return new SharedPortClientRunner(session);
            Thread t = new Thread(session.Run) { IsBackground = true, Name = "SharedSerialServer.Telnet.Client" };
            t.Start();
            return new SharedPortClientRunner(null);
        }

        private void ForgetBlock(SharedBlockTerminalClient client)
        {
            lock (_lock) { _blockSessions.Remove(client); }
        }

        private void Forget(SharedPortClient client)
        {
            lock (_lock) { _sessions.Remove(client); }
        }

        private static void Refuse(TcpClient client, string text)
        {
            try
            {
                byte[] bytes = Encoding.ASCII.GetBytes(text + "\r\n");
                client.GetStream().Write(bytes, 0, bytes.Length);
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is SocketException || ex is ObjectDisposedException || ex is InvalidOperationException)
            {
                // The client is already gone; nothing to tell it.
            }
            client.Close();
        }

        /// <summary>A menu session for the caller to run on its own thread, or nothing to run.</summary>
        private readonly struct SharedPortClientRunner
        {
            private readonly SharedPortClient? _session;

            internal SharedPortClientRunner(SharedPortClient? session)
            {
                _session = session;
            }

            /// <summary>Runs the session on this thread, if there is one to run.</summary>
            internal void Run()
            {
                _session?.Run();
            }
        }
    }
}
#endif
