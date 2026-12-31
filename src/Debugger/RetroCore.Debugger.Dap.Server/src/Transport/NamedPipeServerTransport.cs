//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using RetroCore.Debugger.Dap.Protocol.Framing;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Transport;

namespace RetroCore.Debugger.Dap.Server.Transport
{
    /// <summary>
    /// Windows-oriented named-pipe DAP server transport. Accepts one connection
    /// at a time on a given pipe name; when the client disconnects the accept
    /// loop spawns a fresh pipe instance ready for the next connection. Cross-
    /// platform via <c>NamedPipeServerStream</c> (works on Linux/macOS too for
    /// pipe-like IPC though the POSIX variant ships as Unix-socket).
    /// </summary>
    public sealed class NamedPipeServerTransport : IDapServerTransport, ITellsOfGoneClients
    {
        private readonly string _pipeName;
        private readonly object _lock = new object();
        private PipeConnection? _current;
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

        /// <summary>Create a transport that listens on <paramref name="pipeName"/>.</summary>
        public NamedPipeServerTransport(string pipeName)
        {
            _pipeName = pipeName ?? throw new ArgumentNullException(nameof(pipeName));
        }

        /// <inheritdoc/>
        public void Start(DapServerRequestHandler onRequest)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(NamedPipeServerTransport));
            if (_running) return;
            if (onRequest == null) throw new ArgumentNullException(nameof(onRequest));
            _running = true;
            DapServerRequestHandler handler = onRequest;
            _acceptLoop = new Thread(() => AcceptLoop(handler))
            {
                IsBackground = true,
                Name = "DapNamedPipeServerTransport.AcceptLoop",
            };
            _acceptLoop.Start();
        }

        /// <inheritdoc/>
        public void Stop()
        {
            if (!_running) return;
            _running = false;
            PipeConnection? c;
            lock (_lock) { c = _current; _current = null; }
            c?.Dispose();
        }

        /// <inheritdoc/>
        public void Broadcast(DapEvent evt)
        {
            PipeConnection? c;
            lock (_lock) { c = _current; }
            c?.Send(evt);
        }

        private void AcceptLoop(DapServerRequestHandler onRequest)
        {
            while (_running)
            {
                NamedPipeServerStream? pipe = null;
                try
                {
                    pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    pipe.WaitForConnection();
                    PipeConnection conn = new PipeConnection(pipe, onRequest);
                    lock (_lock) { _current = conn; }
                    conn.WaitForClose();
                    lock (_lock) { if (_current == conn) _current = null; }
                    conn.Dispose();
                    ClientGone?.Invoke(conn);
                }
                catch (IOException) { pipe?.Dispose(); }
                catch (ObjectDisposedException) { break; }
                catch { pipe?.Dispose(); }
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }

        private sealed class PipeConnection : IDapResponseWriter
        {
            private readonly NamedPipeServerStream _pipe;
            private readonly DapServerRequestHandler _handler;
            private readonly DapOutgoingQueue _outgoing;
            private readonly ManualResetEventSlim _closed = new ManualResetEventSlim(false);
            private readonly Thread _pump;
            private volatile bool _running;

            public PipeConnection(NamedPipeServerStream pipe, DapServerRequestHandler handler)
            {
                _pipe = pipe;
                _handler = handler;
                _running = true;
                _outgoing = new DapOutgoingQueue(SendNow, "DapNamedPipe.Writer");
                _pump = new Thread(PumpLoop) { IsBackground = true, Name = "DapNamedPipe.ReadPump" };
                _pump.Start();
            }

            public void Send(DapMessage msg)
            {
                if (!_running) return;
                _outgoing.Add(msg);
            }

            // On the queue's thread.
            private void SendNow(DapMessage message)
            {
                ContentLengthWriter.Write(_pipe, DapMessageParser.Serialize(message));
                _pipe.Flush();
            }

            public void Write(DapResponse response) => Send(response);

            public void WaitForClose() => _closed.Wait();

            private void PumpLoop()
            {
                try
                {
                    while (_running && _pipe.IsConnected)
                    {
                        byte[] body = ContentLengthReader.Read(_pipe);
                        DapMessage m = DapMessageParser.Parse(body);
                        if (m is DapRequest r) _handler(r, this);
                    }
                }
                catch { /* swallow */ }
                finally
                {
                    _running = false;
                    _closed.Set();
                }
            }

            public void Dispose()
            {
                _running = false;
                _outgoing.Close();
                try { if (_pipe.IsConnected) _pipe.Disconnect(); } catch { /* swallow */ }
                try { _pipe.Dispose(); } catch { /* swallow */ }
                _closed.Set();
            }
        }
    }
}
