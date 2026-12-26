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
    /// TCP transport — connects to a listening DAP server and uses
    /// Content-Length framing. Owns a dedicated read thread that pumps
    /// incoming bytes into <see cref="DapMessageParser"/> and fires
    /// <see cref="MessageReceived"/>.
    /// </summary>
    public sealed class TcpTransport : IDapTransport
    {
        private readonly string _host;
        private readonly int _port;
        private TcpClient? _tcp;
        private NetworkStream? _stream;
        private Thread? _readPump;
        private readonly object _sendLock = new object();
        private volatile bool _running;
        private bool _disposed;

        /// <inheritdoc/>
        public bool IsOpen => _running;

        /// <inheritdoc/>
        public event DapTransportMessageHandler? MessageReceived;

        /// <inheritdoc/>
        public event DapTransportClosedHandler? Closed;

        /// <summary>Construct a transport targeting <paramref name="host"/>:<paramref name="port"/>.</summary>
        public TcpTransport(string host, int port)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _port = port;
        }

        /// <inheritdoc/>
        public void Open()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(TcpTransport));
            if (_running) return;

            _tcp = new TcpClient();
            _tcp.Connect(_host, _port);
            _stream = _tcp.GetStream();
            _running = true;

            _readPump = new Thread(ReadPumpLoop)
            {
                IsBackground = true,
                Name = "DapTcpTransport.ReadPump"
            };
            _readPump.Start();
        }

        /// <inheritdoc/>
        public void Close()
        {
            if (!_running) return;
            _running = false;
            try { _stream?.Close(); } catch { /* swallow — best-effort close */ }
            try { _tcp?.Close(); } catch { /* swallow */ }
            Closed?.Invoke("explicit close");
        }

        /// <inheritdoc/>
        public void Send(DapMessage message)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(TcpTransport));
            NetworkStream? s = _stream;
            if (s == null || !_running) throw new InvalidOperationException("Transport is not open.");

            byte[] body = DapMessageParser.Serialize(message);
            lock (_sendLock)
            {
                ContentLengthWriter.Write(s, body);
                s.Flush();
            }
        }

        private void ReadPumpLoop()
        {
            try
            {
                NetworkStream? s = _stream;
                while (_running && s != null)
                {
                    byte[] body = ContentLengthReader.Read(s);
                    DapMessage msg = DapMessageParser.Parse(body);
                    MessageReceived?.Invoke(msg);
                }
            }
            catch (IOException)
            {
                // Typical path on remote close — swallow and let Closed fire below.
            }
            catch (ObjectDisposedException)
            {
                // Stream closed during Close() — expected.
            }
            catch (Exception ex)
            {
                _running = false;
                Closed?.Invoke("read pump error: " + ex.Message);
                return;
            }

            if (_running)
            {
                _running = false;
                Closed?.Invoke("peer disconnected");
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed) return;
            Close();
            _stream?.Dispose();
            _tcp?.Dispose();
            _disposed = true;
        }
    }
}
