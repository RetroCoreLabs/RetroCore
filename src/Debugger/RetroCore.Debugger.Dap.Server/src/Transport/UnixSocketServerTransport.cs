//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using RetroCore.Debugger.Dap.Protocol.Framing;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Transport;

namespace RetroCore.Debugger.Dap.Server.Transport
{
    /// <summary>
    /// Unix-domain-socket DAP server transport. Mirrors <c>libdap</c>'s
    /// <c>DAP_TRANSPORT_UNIX</c>. Supported on Linux/macOS and on Windows 10+
    /// (which also implements <c>AF_UNIX</c>).
    /// </summary>
    public sealed class UnixSocketServerTransport : IDapServerTransport, ITellsOfGoneClients
    {
        private readonly string _socketPath;
        private readonly List<UnixConnection> _connections = new List<UnixConnection>();
        private readonly object _connectionsLock = new object();
        private Socket? _listener;
        private Thread? _acceptLoop;
        private volatile bool _running;
        private bool _disposed;

        // Raised for each client whose connection has ended.
        private event DapClientGoneHandler? ClientGone;

        event DapClientGoneHandler? ITellsOfGoneClients.ClientGone
        {
            add => ClientGone += value;
            remove => ClientGone -= value;
        }

        /// <inheritdoc/>
        public bool IsRunning => _running;

        /// <summary>Create a transport that listens on <paramref name="socketPath"/>.</summary>
        public UnixSocketServerTransport(string socketPath)
        {
            _socketPath = socketPath ?? throw new ArgumentNullException(nameof(socketPath));
        }

        /// <inheritdoc/>
        public void Start(DapServerRequestHandler onRequest)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UnixSocketServerTransport));
            if (_running) return;
            if (onRequest == null) throw new ArgumentNullException(nameof(onRequest));

            if (File.Exists(_socketPath)) File.Delete(_socketPath);
            _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            _listener.Bind(new UnixDomainSocketEndPoint(_socketPath));
            _listener.Listen(16);
            _running = true;

            DapServerRequestHandler handler = onRequest;
            _acceptLoop = new Thread(() => AcceptLoop(handler))
            {
                IsBackground = true,
                Name = "DapUnixSocketServerTransport.AcceptLoop",
            };
            _acceptLoop.Start();
        }

        /// <inheritdoc/>
        public void Stop()
        {
            if (!_running) return;
            _running = false;
            try { _listener?.Close(); } catch { /* swallow */ }

            UnixConnection[] snap;
            lock (_connectionsLock) { snap = _connections.ToArray(); _connections.Clear(); }
            for (int i = 0; i < snap.Length; i++) snap[i].Dispose();

            try { if (File.Exists(_socketPath)) File.Delete(_socketPath); } catch { /* swallow */ }
        }

        /// <inheritdoc/>
        public void Broadcast(DapEvent evt)
        {
            UnixConnection[] snap;
            lock (_connectionsLock) { snap = _connections.ToArray(); }
            for (int i = 0; i < snap.Length; i++) snap[i].Send(evt);
        }

        private void AcceptLoop(DapServerRequestHandler onRequest)
        {
            try
            {
                while (_running && _listener != null)
                {
                    Socket accepted = _listener.Accept();
                    // Not reading yet: first the close hook, or a client that goes at once goes unnoticed
                    // and what it left behind, such as a step under way, stops the machine for good.
                    UnixConnection c = new UnixConnection(accepted, onRequest);
                    UnixConnection pinned = c;
                    pinned.Closed += () =>
                    {
                        lock (_connectionsLock) { _connections.Remove(pinned); }
                        pinned.Dispose();
                        ClientGone?.Invoke(pinned);
                    };
                    lock (_connectionsLock) { _connections.Add(c); }
                    c.StartReading();
                }
            }
            catch { /* shutdown */ }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }

        private sealed class UnixConnection : IDapResponseWriter
        {
            private readonly Socket _socket;
            private readonly NetworkStream _stream;
            private readonly DapServerRequestHandler _handler;
            private readonly DapOutgoingQueue _outgoing;
            private readonly Thread _pump;
            private volatile bool _running;

            public event Action? Closed;

            public UnixConnection(Socket socket, DapServerRequestHandler handler)
            {
                _socket = socket;
                _stream = new NetworkStream(socket, ownsSocket: false);
                _handler = handler;
                _running = true;
                _outgoing = new DapOutgoingQueue(SendNow, "DapUnixSocket.Writer");
                _pump = new Thread(PumpLoop) { IsBackground = true, Name = "DapUnixSocket.ReadPump" };
            }

            // Once, when the owner has hooked Closed.
            public void StartReading() => _pump.Start();

            public void Send(DapMessage m)
            {
                if (!_running) return;
                _outgoing.Add(m);
            }

            // On the queue's thread.
            private void SendNow(DapMessage message)
            {
                ContentLengthWriter.Write(_stream, DapMessageParser.Serialize(message));
                _stream.Flush();
            }

            public void Write(DapResponse response) => Send(response);

            private void PumpLoop()
            {
                try
                {
                    while (_running)
                    {
                        byte[] body = ContentLengthReader.Read(_stream);
                        DapMessage m = DapMessageParser.Parse(body);
                        if (m is DapRequest r) _handler(r, this);
                    }
                }
                catch { /* swallow */ }
                finally
                {
                    _running = false;
                    Closed?.Invoke();
                }
            }

            public void Dispose()
            {
                _running = false;
                _outgoing.Close();
                try { _stream.Dispose(); } catch { /* swallow */ }
                try { _socket.Dispose(); } catch { /* swallow */ }
            }
        }
    }
}
