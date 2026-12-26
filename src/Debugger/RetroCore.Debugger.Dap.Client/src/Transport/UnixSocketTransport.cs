//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using RetroCore.Debugger.Dap.Protocol.Framing;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Transport;

namespace RetroCore.Debugger.Dap.Client.Transport
{
    /// <summary>
    /// Unix-domain-socket client transport — connects to a
    /// <c>UnixSocketServerTransport</c> in the Server package.
    /// </summary>
    public sealed class UnixSocketTransport : IDapTransport
    {
        private readonly string _socketPath;
        private Socket? _socket;
        private NetworkStream? _stream;
        private Thread? _pump;
        private readonly object _sendLock = new object();
        private volatile bool _running;
        private bool _disposed;

        /// <inheritdoc/>
        public bool IsOpen => _running;

        /// <inheritdoc/>
        public event DapTransportMessageHandler? MessageReceived;

        /// <inheritdoc/>
        public event DapTransportClosedHandler? Closed;

        /// <summary>Construct a transport targeting <paramref name="socketPath"/>.</summary>
        public UnixSocketTransport(string socketPath)
        {
            _socketPath = socketPath ?? throw new ArgumentNullException(nameof(socketPath));
        }

        /// <inheritdoc/>
        public void Open()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UnixSocketTransport));
            if (_running) return;
            _socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            _socket.Connect(new UnixDomainSocketEndPoint(_socketPath));
            _stream = new NetworkStream(_socket, ownsSocket: false);
            _running = true;
            _pump = new Thread(PumpLoop) { IsBackground = true, Name = "DapUnixSocketTransport.ReadPump" };
            _pump.Start();
        }

        /// <inheritdoc/>
        public void Close()
        {
            if (!_running) return;
            _running = false;
            try { _stream?.Close(); } catch { /* swallow */ }
            try { _socket?.Close(); } catch { /* swallow */ }
            Closed?.Invoke("explicit close");
        }

        /// <inheritdoc/>
        public void Send(DapMessage message)
        {
            if (_disposed || _stream == null || !_running) throw new InvalidOperationException("Transport is not open.");
            byte[] body = DapMessageParser.Serialize(message);
            lock (_sendLock)
            {
                ContentLengthWriter.Write(_stream, body);
                _stream.Flush();
            }
        }

        private void PumpLoop()
        {
            try
            {
                while (_running && _stream != null)
                {
                    byte[] body = ContentLengthReader.Read(_stream);
                    DapMessage m = DapMessageParser.Parse(body);
                    MessageReceived?.Invoke(m);
                }
            }
            catch (IOException) { /* peer closed */ }
            catch (ObjectDisposedException) { /* close */ }
            catch (Exception ex) { _running = false; Closed?.Invoke("read pump error: " + ex.Message); return; }
            if (_running) { _running = false; Closed?.Invoke("peer disconnected"); }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Close();
            _stream?.Dispose();
            _socket?.Dispose();
        }
    }
}
