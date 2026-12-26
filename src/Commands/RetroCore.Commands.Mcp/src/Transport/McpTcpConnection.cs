//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace RetroCore.Commands.Mcp.Transport
{
    /// <summary>
    /// Fires when a connection closes, carrying a short human-readable reason.
    /// </summary>
    /// <param name="reason">Why the connection closed (peer disconnect, error, …).</param>
    public delegate void McpConnectionClosedHandler(string reason);

    /// <summary>
    /// Per-connection pump for <see cref="McpTcpServerTransport"/>. Owns one
    /// socket and runs a dedicated read thread that decodes newline-delimited
    /// JSON-RPC lines, hands each to the server's <see cref="McpMessageHandler"/>,
    /// and writes the returned response line back. Mirrors the DAP server's
    /// synchronous connection model — no async, one thread per socket.
    /// </summary>
    public sealed class McpTcpConnection : IDisposable
    {
        private readonly TcpClient _tcp;
        private readonly NetworkStream _stream;
        private readonly McpMessageHandler _onMessage;
        private readonly Thread _readPump;
        private readonly object _sendLock = new object();
        private volatile bool _running;
        private bool _disposed;

        /// <summary>Fires exactly once when the connection closes.</summary>
        public event McpConnectionClosedHandler? Closed;

        /// <summary>Start the read pump against an accepted TCP client.</summary>
        /// <param name="tcp">The accepted client socket.</param>
        /// <param name="onMessage">Server message handler.</param>
        public McpTcpConnection(TcpClient tcp, McpMessageHandler onMessage)
        {
            _tcp = tcp ?? throw new ArgumentNullException(nameof(tcp));
            _stream = tcp.GetStream();
            _onMessage = onMessage ?? throw new ArgumentNullException(nameof(onMessage));
            _running = true;
            _readPump = new Thread(ReadPumpLoop)
            {
                IsBackground = true,
                Name = "McpTcpConnection.ReadPump"
            };
            _readPump.Start();
        }

        /// <summary>Write one JSON line back to the peer (newline-framed, UTF-8).</summary>
        /// <param name="json">The response JSON (no trailing newline).</param>
        public void SendLine(string json)
        {
            if (_disposed || !_running || string.IsNullOrEmpty(json)) return;
            // One UTF-8 buffer including the framing newline. Single Write so
            // the line cannot interleave with another thread's line mid-bytes.
            byte[] payload = Encoding.UTF8.GetBytes(json + "\n");
            lock (_sendLock)
            {
                try
                {
                    _stream.Write(payload, 0, payload.Length);
                    _stream.Flush();
                }
                catch
                {
                    // Peer disconnected mid-write — the read pump will detect and fire Closed.
                }
            }
        }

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
            // Newline-delimited JSON. We accumulate bytes into a growable buffer
            // and split on '\n'; a single TCP read may carry zero, one, or many
            // complete lines plus a partial trailing one.
            StringBuilder pending = new StringBuilder();
            byte[] buffer = new byte[8192];
            try
            {
                while (_running)
                {
                    int read = _stream.Read(buffer, 0, buffer.Length);
                    if (read <= 0) break;   // graceful peer close
                    pending.Append(Encoding.UTF8.GetString(buffer, 0, read));
                    DrainCompleteLines(pending);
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

        private void DrainCompleteLines(StringBuilder pending)
        {
            while (true)
            {
                string text = pending.ToString();
                int nl = text.IndexOf('\n');
                if (nl < 0) return;

                string line = text.Substring(0, nl);
                pending.Remove(0, nl + 1);

                // Tolerate CRLF framing — strip a trailing '\r'.
                if (line.Length > 0 && line[line.Length - 1] == '\r')
                    line = line.Substring(0, line.Length - 1);

                if (line.Length == 0) continue;   // blank keep-alive line

                string? response = _onMessage(line);
                if (response != null) SendLine(response);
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
