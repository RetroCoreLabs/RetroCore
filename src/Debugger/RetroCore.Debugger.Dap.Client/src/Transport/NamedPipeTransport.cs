//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO.Pipes;
using System.Threading;
using RetroCore.Debugger.Dap.Protocol.Framing;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Transport;

namespace RetroCore.Debugger.Dap.Client.Transport
{
    /// <summary>
    /// Named-pipe client transport — connects to a
    /// <c>NamedPipeServerTransport</c> in the Server package. Cross-platform
    /// via <c>NamedPipeClientStream</c>.
    /// </summary>
    public sealed class NamedPipeTransport : IDapTransport
    {
        private readonly string _serverName;
        private readonly string _pipeName;
        private NamedPipeClientStream? _pipe;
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

        /// <summary>Connect to <paramref name="pipeName"/> on <paramref name="serverName"/> (<c>"."</c> = local).</summary>
        public NamedPipeTransport(string pipeName, string serverName = ".")
        {
            _pipeName = pipeName ?? throw new ArgumentNullException(nameof(pipeName));
            _serverName = serverName;
        }

        /// <inheritdoc/>
        public void Open()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(NamedPipeTransport));
            if (_running) return;
            _pipe = new NamedPipeClientStream(_serverName, _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            _pipe.Connect(timeout: 5000);
            _running = true;
            _pump = new Thread(PumpLoop) { IsBackground = true, Name = "DapNamedPipeTransport.ReadPump" };
            _pump.Start();
        }

        /// <inheritdoc/>
        public void Close()
        {
            if (!_running) return;
            _running = false;
            try { _pipe?.Close(); } catch { /* swallow */ }
            Closed?.Invoke("explicit close");
        }

        /// <inheritdoc/>
        public void Send(DapMessage message)
        {
            if (_disposed || _pipe == null || !_running) throw new InvalidOperationException("Transport is not open.");
            byte[] body = DapMessageParser.Serialize(message);
            lock (_sendLock)
            {
                ContentLengthWriter.Write(_pipe, body);
                _pipe.Flush();
            }
        }

        private void PumpLoop()
        {
            try
            {
                while (_running && _pipe != null)
                {
                    byte[] body = ContentLengthReader.Read(_pipe);
                    DapMessage m = DapMessageParser.Parse(body);
                    MessageReceived?.Invoke(m);
                }
            }
            catch { /* peer closed / error */ }
            if (_running) { _running = false; Closed?.Invoke("peer disconnected"); }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Close();
            _pipe?.Dispose();
        }
    }
}
