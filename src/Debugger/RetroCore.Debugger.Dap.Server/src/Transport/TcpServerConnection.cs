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
using RetroCore.Debugger.Dap.Server.Monitoring;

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
        private readonly DapOutgoingQueue _outgoing;
        private volatile bool _running;
        private bool _disposed;
        private int _readingStarted;

        /// <summary>Fires exactly once when the connection closes.</summary>
        public event DapTransportClosedHandler? Closed;

        /// <summary>Raised for each request that has come in and each answer and event that has gone out, with its size.</summary>
        public event DapMessageTransferredHandler? MessageTransferred;

        /// <summary>Who the client is, when it came, and what has gone each way.</summary>
        public DapClientConnectionInfo Info { get; }

        /// <summary>Start the read pump against an accepted TCP client.</summary>
        public TcpServerConnection(TcpClient tcp, DapServerRequestHandler onRequest)
            : this(tcp, onRequest, startReading: true)
        {
        }

        /// <summary>
        /// Wraps an accepted TCP client. With <paramref name="startReading"/> false nothing is
        /// read until <see cref="StartReading"/>, so the owner can hook <see cref="Closed"/> and
        /// tell others about the client before its first request is handled.
        /// </summary>
        /// <param name="tcp">The accepted client.</param>
        /// <param name="onRequest">Called for each request that comes in.</param>
        /// <param name="startReading">True to start reading at once.</param>
        internal TcpServerConnection(TcpClient tcp, DapServerRequestHandler onRequest, bool startReading)
        {
            _tcp = tcp ?? throw new ArgumentNullException(nameof(tcp));
            _stream = tcp.GetStream();
            _onRequest = onRequest ?? throw new ArgumentNullException(nameof(onRequest));
            System.Net.IPEndPoint? remote = tcp.Client.RemoteEndPoint as System.Net.IPEndPoint;
            Info = new DapClientConnectionInfo(remote?.Address.ToString() ?? string.Empty, remote?.Port ?? 0);
            _running = true;
            _outgoing = new DapOutgoingQueue(SendNow, "DapTcpServerConnection.Writer");
            _readPump = new Thread(ReadPumpLoop)
            {
                IsBackground = true,
                Name = "DapTcpServerConnection.ReadPump"
            };
            if (startReading) StartReading();
        }

        /// <summary>Starts reading requests, when the constructor was told not to. Only the first call counts.</summary>
        internal void StartReading()
        {
            if (System.Threading.Interlocked.Exchange(ref _readingStarted, 1) != 0) return;
            _readPump.Start();
        }

        /// <summary>Send an arbitrary <see cref="DapMessage"/> — event, response, reverse request.</summary>
        public void Send(DapMessage message)
        {
            if (_disposed || !_running) return;
            _outgoing.Add(message);
        }

        // On the queue's thread. An exception means the peer has gone: the queue then stops, and the
        // read pump detects it and fires Closed.
        private void SendNow(DapMessage message)
        {
            byte[] body = DapMessageParser.Serialize(message);
            // Counted by what it is, before it goes out: a client that has the answer
            // in hand then finds it counted. If the write fails the client is gone and
            // its connection is closed by the reader.
            if (message is DapResponse response)
            {
                Info.NoteResponseSent(body.Length);
                MessageTransferred?.Invoke(new DapCommunicationEvent(DapMessageDirection.Sent, DapServerHistoryKind.Response, response.Command, body.Length, response.Success));
            }
            else if (message is DapEvent evt)
            {
                Info.NoteEventSent(body.Length);
                MessageTransferred?.Invoke(new DapCommunicationEvent(DapMessageDirection.Sent, DapServerHistoryKind.Event, evt.Event, body.Length, true));
            }
            else Info.NoteOtherSent(body.Length);
            ContentLengthWriter.Write(_stream, body);
            _stream.Flush();
        }

        /// <inheritdoc/>
        public void Write(DapResponse response) => Send(response);

        /// <summary>Close the socket and unblock the read pump.</summary>
        public void Close()
        {
            if (!_running) return;
            _running = false;
            _outgoing.Close();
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
                    Info.NoteReceived(body.Length, msg is DapRequest);
                    if (msg is DapRequest req)
                    {
                        MessageTransferred?.Invoke(new DapCommunicationEvent(DapMessageDirection.Received, DapServerHistoryKind.Request, req.Command, body.Length, true));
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
            // Close did nothing if the peer had gone already; the writing thread ends here too.
            _outgoing.Close();
            _stream.Dispose();
            _tcp.Dispose();
        }
    }
}
