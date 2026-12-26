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

namespace RetroCore.Debugger.Dap.Server.Transport
{
    /// <summary>
    /// Per-connection pump for <see cref="TcpServerTransport"/>. Owns one socket
    /// and runs a dedicated read thread that decodes incoming DAP requests and
    /// calls the server's request handler. Thread-safe <see cref="Send"/> is
    /// used by <see cref="TcpServerTransport.Broadcast"/> for events.
    /// </summary>
    public sealed class TcpServerConnection : IDapResponseWriter, IDisposable
    {
        private readonly TcpClient _tcp;
        private readonly NetworkStream _stream;
        private readonly DapServerRequestHandler _onRequest;
        private readonly Thread _readPump;
        private readonly object _sendLock = new object();
        private volatile bool _running;
        private bool _disposed;

        /// <summary>Fires exactly once when the connection closes.</summary>
        public event DapTransportClosedHandler? Closed;

        /// <summary>Start the read pump against an accepted TCP client.</summary>
        public TcpServerConnection(TcpClient tcp, DapServerRequestHandler onRequest)
        {
            _tcp = tcp ?? throw new ArgumentNullException(nameof(tcp));
            _stream = tcp.GetStream();
            _onRequest = onRequest ?? throw new ArgumentNullException(nameof(onRequest));
            _running = true;
            _readPump = new Thread(ReadPumpLoop)
            {
                IsBackground = true,
                Name = "DapTcpServerConnection.ReadPump"
            };
            _readPump.Start();
        }

        /// <summary>Send an arbitrary <see cref="DapMessage"/> — event, response, reverse request.</summary>
        public void Send(DapMessage message)
        {
            if (_disposed || !_running) return;
            byte[] body = DapMessageParser.Serialize(message);
            lock (_sendLock)
            {
                try
                {
                    ContentLengthWriter.Write(_stream, body);
                    _stream.Flush();
                }
                catch
                {
                    // Peer disconnected mid-write — the read pump will detect and fire Closed.
                }
            }
        }

        /// <inheritdoc/>
        public void Write(DapResponse response) => Send(response);

        /// <summary>Close the socket and unblock the read pump.</summary>
        public void Close()
        {
            if (!_running) return;
            _running = false;
            try { _stream.Close(); } catch { /* swallow */ }
            try { _tcp.Close(); } catch { /* swallow */ }
        }

        private void ReadPumpLoop()
        {
            try
            {
                while (_running)
                {
                    byte[] body = ContentLengthReader.Read(_stream);
                    DapMessage msg = DapMessageParser.Parse(body);
                    if (msg is DapRequest req)
                    {
                        _onRequest(req, this);
                    }
                    // Client never sends events/responses from the client side under normal DAP flow;
                    // ignore gracefully for forward compatibility with reverse-request responses.
                }
            }
            catch (IOException) { /* typical peer close */ }
            catch (ObjectDisposedException) { /* Close() was called */ }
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
            _disposed = true;
            Close();
            _stream.Dispose();
            _tcp.Dispose();
        }
    }
}
