//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Transport;
using RetroCore.Debugger.Dap.Server.Monitoring;

namespace RetroCore.Debugger.Dap.Server.Transport
{
    /// <summary>
    /// TCP server transport. Binds to a port, accepts any number of concurrent
    /// DAP clients (per-client connection encapsulated in
    /// <see cref="TcpServerConnection"/>), and broadcasts
    /// <see cref="IDapServerTransport.Broadcast"/> events to every connected
    /// client.
    /// </summary>
    public sealed class TcpServerTransport : IDapServerTransport, ITellsOfGoneClients
    {
        private readonly IPAddress _bindAddress;
        private readonly int _requestedPort;
        private readonly List<TcpServerConnection> _connections = new List<TcpServerConnection>();
        private readonly object _connectionsLock = new object();
        private TcpListener? _listener;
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

        /// <summary>Raised when a client has connected, on the thread that took the connection.</summary>
        public event DapClientConnectedHandler? ClientConnected;

        /// <summary>Raised once when a client has gone, whether it left or the server closed.</summary>
        public event DapClientDisconnectedHandler? ClientDisconnected;

        /// <summary>Raised for each message that has gone over any client connection, with its size.</summary>
        public event DapMessageTransferredHandler? MessageTransferred;

        /// <summary>Port the listener bound to. Zero means "not yet started"; set after <see cref="Start"/>.</summary>
        public int ActualPort { get; private set; }

        /// <summary>Construct a transport targeting <paramref name="bindAddress"/>:<paramref name="port"/>.</summary>
        /// <param name="bindAddress">Bind address (defaults to loopback).</param>
        /// <param name="port">TCP port, or 0 for OS-assigned.</param>
        public TcpServerTransport(IPAddress? bindAddress = null, int port = 0)
        {
            _bindAddress = bindAddress ?? IPAddress.Loopback;
            _requestedPort = port;
        }

        /// <inheritdoc/>
        public void Start(DapServerRequestHandler onRequest)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(TcpServerTransport));
            if (_running) return;
            if (onRequest == null) throw new ArgumentNullException(nameof(onRequest));

            _listener = new TcpListener(_bindAddress, _requestedPort);
            _listener.Start();
            ActualPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _running = true;

            DapServerRequestHandler handler = onRequest;
            _acceptLoop = new Thread(() => AcceptLoop(handler))
            {
                IsBackground = true,
                Name = "DapTcpServerTransport.AcceptLoop"
            };
            _acceptLoop.Start();
        }

        /// <inheritdoc/>
        public void Stop()
        {
            if (!_running) return;
            _running = false;
            try { _listener?.Stop(); } catch { /* swallow */ }

            TcpServerConnection[] snapshot;
            lock (_connectionsLock)
            {
                snapshot = _connections.ToArray();
                _connections.Clear();
            }
            for (int i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].Dispose();
                NoteGone(snapshot[i], "server stopped");
            }
        }

        // Tells that a client has gone - once for each connection, whichever way it ended.
        private void NoteGone(TcpServerConnection conn, string reason)
        {
            if (conn.Info.NoteDisconnected())
            {
                ClientGone?.Invoke(conn);
                ClientDisconnected?.Invoke(conn.Info, reason);
            }
        }

        /// <inheritdoc/>
        public void Broadcast(DapEvent evt)
        {
            if (!_running) return;
            TcpServerConnection[] snapshot;
            lock (_connectionsLock)
            {
                snapshot = _connections.ToArray();
            }
            for (int i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].Send(evt);
            }
        }

        private void AcceptLoop(DapServerRequestHandler onRequest)
        {
            try
            {
                while (_running && _listener != null)
                {
                    TcpClient accepted = _listener.AcceptTcpClient();
                    // Not reading yet: first the close hook and the word to the listeners, so
                    // nobody hears of a request before the client that sent it.
                    TcpServerConnection conn = new TcpServerConnection(accepted, onRequest, startReading: false);
                    TcpServerConnection pinned = conn;
                    pinned.Closed += reason => RemoveConnection(pinned, reason);
                    pinned.MessageTransferred += message => MessageTransferred?.Invoke(message);
                    lock (_connectionsLock)
                    {
                        _connections.Add(conn);
                    }
                    ClientConnected?.Invoke(conn.Info);
                    conn.StartReading();
                }
            }
            catch (SocketException) { /* listener stopped */ }
            catch (ObjectDisposedException) { /* listener disposed */ }
            // Stop() can run between the _running test above and AcceptTcpClient (a Start
            // followed at once by a Stop, as several transport tests do). The listener is then
            // stopped and AcceptTcpClient throws InvalidOperationException "Not listening"
            // instead of a SocketException. It is the same "listener stopped" case; uncaught on
            // this background thread it took the whole process down (seen 2026-11-22: the DAP
            // server test host crashed in two of three runs). Anything else is still thrown.
            catch (InvalidOperationException) when (!_running) { /* listener stopped before the accept */ }
        }

        private void RemoveConnection(TcpServerConnection conn, string reason)
        {
            lock (_connectionsLock)
            {
                _connections.Remove(conn);
            }
            conn.Dispose();
            NoteGone(conn, reason);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }
    }
}
