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

namespace RetroCore.Commands.Mcp.Transport
{
    /// <summary>
    /// TCP server transport for MCP. Binds to a port, accepts any number of
    /// concurrent clients (each pumped by an <see cref="McpTcpConnection"/>),
    /// and routes every inbound JSON-RPC line through a single
    /// <see cref="McpMessageHandler"/>. Synchronous throughout — one accept
    /// thread plus one read thread per connection, mirroring the DAP server.
    /// </summary>
    public sealed class McpTcpServerTransport : IDisposable
    {
        private readonly IPAddress _bindAddress;
        private readonly int _requestedPort;
        private readonly List<McpTcpConnection> _connections = new List<McpTcpConnection>();
        private readonly object _connectionsLock = new object();
        private TcpListener? _listener;
        private Thread? _acceptLoop;
        private volatile bool _running;
        private bool _disposed;

        /// <summary><see langword="true"/> once <see cref="Start"/> has bound the listener.</summary>
        public bool IsRunning => _running;

        /// <summary>Port the listener bound to. Zero means "not yet started".</summary>
        public int ActualPort { get; private set; }

        /// <summary>Construct a transport targeting <paramref name="bindAddress"/>:<paramref name="port"/>.</summary>
        /// <param name="bindAddress">Bind address (defaults to loopback — MCP is a local-trust channel).</param>
        /// <param name="port">TCP port, or 0 for an OS-assigned port.</param>
        public McpTcpServerTransport(IPAddress? bindAddress = null, int port = 0)
        {
            _bindAddress = bindAddress ?? IPAddress.Loopback;
            _requestedPort = port;
        }

        /// <summary>Bind the listener and begin accepting clients.</summary>
        /// <param name="onMessage">Handler invoked for every inbound JSON-RPC line.</param>
        /// <exception cref="ObjectDisposedException">When already disposed.</exception>
        /// <exception cref="ArgumentNullException">When <paramref name="onMessage"/> is null.</exception>
        public void Start(McpMessageHandler onMessage)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(McpTcpServerTransport));
            if (_running) return;
            if (onMessage == null) throw new ArgumentNullException(nameof(onMessage));

            _listener = new TcpListener(_bindAddress, _requestedPort);
            _listener.Start();
            ActualPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _running = true;

            McpMessageHandler handler = onMessage;
            _acceptLoop = new Thread(() => AcceptLoop(handler))
            {
                IsBackground = true,
                Name = "McpTcpServerTransport.AcceptLoop"
            };
            _acceptLoop.Start();
        }

        /// <summary>Stop accepting clients and close every open connection.</summary>
        public void Stop()
        {
            if (!_running) return;
            _running = false;
            try { _listener?.Stop(); } catch { /* swallow */ }

            McpTcpConnection[] snapshot;
            lock (_connectionsLock)
            {
                snapshot = _connections.ToArray();
                _connections.Clear();
            }
            for (int i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].Dispose();
            }
        }

        private void AcceptLoop(McpMessageHandler onMessage)
        {
            try
            {
                while (_running && _listener != null)
                {
                    TcpClient accepted = _listener.AcceptTcpClient();
                    McpTcpConnection conn = new McpTcpConnection(accepted, onMessage);
                    McpTcpConnection pinned = conn;
                    pinned.Closed += reason => RemoveConnection(pinned);
                    lock (_connectionsLock)
                    {
                        _connections.Add(conn);
                    }
                }
            }
            catch (SocketException) { /* listener stopped */ }
            catch (ObjectDisposedException) { /* listener disposed */ }
        }

        private void RemoveConnection(McpTcpConnection conn)
        {
            lock (_connectionsLock)
            {
                _connections.Remove(conn);
            }
            conn.Dispose();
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
