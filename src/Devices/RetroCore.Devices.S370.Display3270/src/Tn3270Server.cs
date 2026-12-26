//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetroCore.Abstractions.Network;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// The TCP side of one 3270 display station: listens on the configured address and port,
    /// takes one TN3270 client at a time (a display station has one operator), runs a
    /// <see cref="Tn3270ServerSession"/> for it, and connects it to the
    /// <see cref="Ibm3270Display"/> once it is in 3270 mode.
    /// </summary>
    /// <remarks>
    /// A second client while one is attached is closed at once. The socket threads never touch
    /// the device's state: they hand records to the device's thread-safe station methods, and the
    /// device handles them on the machine thread. Records from the device are queued and written
    /// by a sender thread, so the machine thread never waits on the network.
    /// </remarks>
    public sealed class Tn3270Server : IDisposable
    {
        private readonly Ibm3270Display _device;
        private readonly Ibm3270Settings _settings;
        private readonly object _gate = new object();
        private readonly List<TcpListener> _listeners = new List<TcpListener>();
        private readonly List<Thread> _acceptThreads = new List<Thread>();
        private Connection? _current;
        private bool _disposed;

        /// <summary>
        /// Create the server for a device. Nothing listens until <see cref="Start"/>.
        /// </summary>
        /// <param name="device">The display station.</param>
        /// <param name="settings">Its settings (address, port, model).</param>
        public Tn3270Server(Ibm3270Display device, Ibm3270Settings settings)
        {
            ArgumentNullException.ThrowIfNull(device);
            ArgumentNullException.ThrowIfNull(settings);
            settings.Validate();
            _device = device;
            _settings = settings;
        }

        /// <summary>Raised for a session failure or an ignored telnet item; any thread.</summary>
        public event Tn3270NoticeHandler? Notice;

        /// <summary>Gets the port actually listened on (useful when the setting is 0).</summary>
        public int LocalPort { get; private set; }

        /// <summary>Gets a value indicating whether a client is connected (in 3270 mode or still negotiating).</summary>
        public bool ClientConnected
        {
            get
            {
                lock (_gate)
                {
                    return _current != null;
                }
            }
        }

        /// <summary>
        /// Start listening. A port that is taken fails here with the socket error; no other port
        /// is tried.
        /// </summary>
        /// <exception cref="SocketException">The address or port cannot be listened on.</exception>
        public void Start()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_listeners.Count != 0)
            {
                throw new InvalidOperationException("The TN3270 server is already started.");
            }

            // all, local, a network card's name (its IPv4 addresses) or an IPv4 address.
            if (!HostListenAddresses.TryResolve(_settings.ListenAddress, out IPAddress[] addresses, out string error))
            {
                throw new FormatException("The TN3270 listen address: " + error);
            }

            // One listener per address, all on the same port: port 0 (the tests) takes the port the
            // system gave the first one for the rest.
            int port = _settings.Port;
            try
            {
                for (int i = 0; i < addresses.Length; i++)
                {
                    TcpListener listener = new TcpListener(addresses[i], port);
                    listener.Start();
                    _listeners.Add(listener);
                    port = ((IPEndPoint)listener.LocalEndpoint).Port;
                }
            }
            catch (SocketException)
            {
                for (int i = 0; i < _listeners.Count; i++) _listeners[i].Stop();
                _listeners.Clear();
                throw;
            }

            LocalPort = port;
            for (int i = 0; i < _listeners.Count; i++)
            {
                Thread accept = new Thread(AcceptLoop) { IsBackground = true, Name = "TN3270 accept " + _listeners[i].LocalEndpoint };
                _acceptThreads.Add(accept);
                accept.Start(_listeners[i]);
            }
        }

        /// <summary>Stop listening, close the client and wait for the threads to end.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            for (int i = 0; i < _listeners.Count; i++) _listeners[i].Stop();
            Connection? current;
            lock (_gate)
            {
                current = _current;
            }

            current?.Close();
            for (int i = 0; i < _acceptThreads.Count; i++) _acceptThreads[i].Join();
            current?.Join();
        }

        /// <summary>Take clients until the listener stops.</summary>
        private void AcceptLoop(object? state)
        {
            TcpListener listener = (TcpListener)state!;
            while (true)
            {
                TcpClient client;
                try
                {
                    client = listener.AcceptTcpClient();
                }
                catch (SocketException)
                {
                    // Stop() ends AcceptTcpClient with a socket error; that is the way out.
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (InvalidOperationException) when (_disposed)
                {
                    // Dispose stopped the listener between two accepts: AcceptTcpClient then
                    // reports "Not listening". That is also the way out, but only while disposing;
                    // at any other time the error is real and goes on up.
                    return;
                }

                lock (_gate)
                {
                    if (_current != null || _disposed)
                    {
                        // One operator per display station.
                        Notice?.Invoke("A second TN3270 client was refused: the display station already has one.");
                        client.Close();
                        continue;
                    }

                    _current = new Connection(this, client);
                }

                _current.Begin();
            }
        }

        /// <summary>A connection ended: the device is told, and the next client may come.</summary>
        /// <param name="connection">The connection.</param>
        private void Ended(Connection connection)
        {
            lock (_gate)
            {
                if (ReferenceEquals(_current, connection))
                {
                    _current = null;
                }
            }

            if (connection.Attached)
            {
                _device.StationDisconnected(connection);
            }
        }

        /// <summary>One client: its session, its reader thread and its sender thread.</summary>
        private sealed class Connection : IDisplayStationLink, IDisplayStationPeer
        {
            private readonly Tn3270Server _server;
            private readonly TcpClient _client;
            private readonly NetworkStream _stream;
            private readonly Tn3270ServerSession _session;
            private readonly BlockingCollection<byte[]> _sendQueue = new BlockingCollection<byte[]>();
            private readonly Thread _reader;
            private readonly Thread _sender;
            private int _closed;

            /// <summary>Create the connection for an accepted client.</summary>
            /// <param name="server">The server.</param>
            /// <param name="client">The client.</param>
            public Connection(Tn3270Server server, TcpClient client)
            {
                _server = server;
                _client = client;
                _client.NoDelay = true;
                _stream = client.GetStream();

                // Kept now: the socket's addresses cannot be asked once it is closed.
                ServerEndPoint = client.Client.LocalEndPoint?.ToString() ?? string.Empty;
                ClientEndPoint = client.Client.RemoteEndPoint?.ToString() ?? string.Empty;
                Ibm3270Settings settings = server._settings;
                Tn3270SessionOptions options = new Tn3270SessionOptions
                {
                    OfferTn3270E = settings.Tn3270E,
                    DeviceName = settings.DeviceName,
                    ResourceName = settings.Group,

                    // As a local 3270 on the reference mainframe emulator: the display runs at the
                    // model the client names.
                    TakeClientModel = true,
                };
                _session = new Tn3270ServerSession(settings.Model, Enqueue, options);
                _session.ResponseReceived += OnResponse;
                _session.ErrorConditionCleared += OnErrorCleared;
                _session.Ready += OnReady;
                _session.RecordReceived += OnRecord;
                _session.Failed += OnFailed;
                _session.Notice += OnNotice;
                _reader = new Thread(ReadLoop) { IsBackground = true, Name = "TN3270 reader" };
                _sender = new Thread(SendLoop) { IsBackground = true, Name = "TN3270 sender" };
            }

            /// <summary>Gets a value indicating whether the device was given this connection.</summary>
            public bool Attached { get; private set; }

            /// <inheritdoc/>
            public string ServerEndPoint { get; }

            /// <inheritdoc/>
            public string ClientEndPoint { get; }

            /// <inheritdoc/>
            public string TerminalType => _session.TerminalType ?? string.Empty;

            /// <inheritdoc/>
            public int Model => _session.Model;

            /// <summary>Start the threads and the negotiation.</summary>
            public void Begin()
            {
                _sender.Start();
                lock (_session)
                {
                    _session.Start();
                }

                _reader.Start();
            }

            /// <inheritdoc/>
            public void SendRecord(ReadOnlySpan<byte> record)
            {
                lock (_session)
                {
                    if (_session.In3270Mode)
                    {
                        _session.SendRecord(record);
                    }
                }
            }

            /// <summary>Close the socket; the threads end on their own.</summary>
            public void Close()
            {
                if (Interlocked.Exchange(ref _closed, 1) != 0)
                {
                    return;
                }

                _sendQueue.CompleteAdding();
                _client.Close();
            }

            /// <summary>Wait for both threads, unless called from one of them.</summary>
            public void Join()
            {
                if (Thread.CurrentThread != _reader && _reader.IsAlive)
                {
                    _reader.Join();
                }

                if (Thread.CurrentThread != _sender && _sender.IsAlive)
                {
                    _sender.Join();
                }
            }

            /// <summary>Bytes from the session for the client: queued for the sender.</summary>
            /// <param name="bytes">The bytes.</param>
            private void Enqueue(ReadOnlySpan<byte> bytes)
            {
                if (_sendQueue.IsAddingCompleted)
                {
                    return;
                }

                try
                {
                    _sendQueue.Add(bytes.ToArray());
                }
                catch (InvalidOperationException)
                {
                    // CompleteAdding raced the check above: the connection is closing and the
                    // bytes have nowhere to go.
                }
            }

            /// <summary>Write queued bytes until the connection closes.</summary>
            private void SendLoop()
            {
                try
                {
                    while (_sendQueue.TryTake(out byte[]? bytes, Timeout.Infinite))
                    {
                        _stream.Write(bytes, 0, bytes.Length);
                    }
                }
                catch (IOException)
                {
                    Close();
                }
                catch (ObjectDisposedException)
                {
                    Close();
                }
                catch (InvalidOperationException)
                {
                    // TryTake after CompleteAdding on an empty queue: closing.
                }
            }

            /// <summary>Read from the client until it goes, then tell the server.</summary>
            private void ReadLoop()
            {
                byte[] buffer = new byte[4096];
                try
                {
                    while (true)
                    {
                        int n = _stream.Read(buffer, 0, buffer.Length);
                        if (n <= 0)
                        {
                            break;
                        }

                        lock (_session)
                        {
                            _session.Feed(buffer.AsSpan(0, n));
                        }
                    }
                }
                catch (IOException)
                {
                    // The connection broke; same as the client going.
                }
                catch (ObjectDisposedException)
                {
                    // Closed by Close().
                }

                Close();
                _server.Ended(this);
            }

            /// <summary>The session reached 3270 mode: give the device this connection.</summary>
            /// <param name="terminalType">The client's terminal type.</param>
            private void OnReady(string terminalType)
            {
                Attached = true;
                _server._device.StationConnected(this);
            }

            /// <summary>A record from the client: to the device's queue.</summary>
            /// <param name="record">The record.</param>
            private void OnRecord(ReadOnlySpan<byte> record) => _server._device.StationRecord(record);

            /// <summary>A TN3270E RESPONSE from the client: to the device.</summary>
            /// <param name="positive">Positive or negative.</param>
            /// <param name="status">The status byte.</param>
            /// <param name="sequence">The sequence number answered.</param>
            private void OnResponse(bool positive, byte status, ushort sequence) => _server._device.StationResponse(positive, status);

            /// <summary>A TN3270E ERR-COND-CLEARED from the client: to the device.</summary>
            private void OnErrorCleared() => _server._device.StationErrorCleared();

            /// <summary>The session failed: say why and close.</summary>
            /// <param name="reason">Why.</param>
            private void OnFailed(string reason)
            {
                _server.Notice?.Invoke(reason);
                Close();
            }

            /// <summary>Pass a notice on.</summary>
            /// <param name="message">The notice.</param>
            private void OnNotice(string message) => _server.Notice?.Invoke(message);
        }
    }
}
