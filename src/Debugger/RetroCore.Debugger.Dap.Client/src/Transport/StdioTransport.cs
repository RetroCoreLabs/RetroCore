//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Threading;
using RetroCore.Debugger.Dap.Protocol.Framing;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Transport;

namespace RetroCore.Debugger.Dap.Client.Transport
{
    /// <summary>
    /// Stdio client transport — speaks DAP with a child-process adapter over its
    /// standard streams. Mirrors the Server package's <c>StdioServerTransport</c>.
    /// Supply the adapter process's stdout as <c>input</c> (bytes from server to
    /// client) and its stdin as <c>output</c> (bytes from client to server).
    /// </summary>
    public sealed class StdioTransport : IDapTransport
    {
        private readonly Stream _input;
        private readonly Stream _output;
        private readonly object _sendLock = new object();
        private Thread? _pump;
        private volatile bool _running;
        private bool _disposed;

        /// <inheritdoc/>
        public bool IsOpen => _running;

        /// <inheritdoc/>
        public event DapTransportMessageHandler? MessageReceived;

        /// <inheritdoc/>
        public event DapTransportClosedHandler? Closed;

        /// <summary>Default — talk over this process's standard streams.</summary>
        public StdioTransport() : this(Console.OpenStandardInput(), Console.OpenStandardOutput()) { }

        /// <summary>Overload accepting arbitrary streams (useful for child-process adapters and tests).</summary>
        public StdioTransport(Stream input, Stream output)
        {
            _input = input ?? throw new ArgumentNullException(nameof(input));
            _output = output ?? throw new ArgumentNullException(nameof(output));
        }

        /// <inheritdoc/>
        public void Open()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(StdioTransport));
            if (_running) return;
            _running = true;
            _pump = new Thread(PumpLoop) { IsBackground = true, Name = "DapStdioTransport.ReadPump" };
            _pump.Start();
        }

        /// <inheritdoc/>
        public void Close()
        {
            if (!_running) return;
            _running = false;
            // The adapter reads the end of its input here, and stops: that also ends our own read.
            try { _output.Close(); } catch (IOException) { /* the adapter is gone already */ }
            StreamCloser.CloseWithoutWaiting(_input);
            Closed?.Invoke("explicit close");
        }

        /// <inheritdoc/>
        public void Send(DapMessage message)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(StdioTransport));
            byte[] body = DapMessageParser.Serialize(message);
            lock (_sendLock)
            {
                ContentLengthWriter.Write(_output, body);
                _output.Flush();
            }
        }

        private void PumpLoop()
        {
            try
            {
                while (_running)
                {
                    byte[] body = ContentLengthReader.Read(_input);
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
        }
    }
}
