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

namespace RetroCore.Debugger.Dap.Server.Transport
{
    /// <summary>
    /// Stdio-based server transport. Reads Content-Length-framed requests from
    /// <c>Console.OpenStandardInput()</c>, writes responses and events to
    /// <c>Console.OpenStandardOutput()</c>. The classic "adapter spawned as
    /// a child process" transport used by VS Code's default <c>type</c> mode.
    /// </summary>
    /// <remarks>
    /// Single connection at a time — the adapter speaks to exactly the host
    /// process that spawned it. Stopping closes stdin, which the read pump
    /// detects on its next attempted read.
    /// </remarks>
    public sealed class StdioServerTransport : IDapServerTransport, IDapResponseWriter
    {
        private readonly Stream _input;
        private readonly Stream _output;
        private readonly object _sendLock = new object();
        private Thread? _readPump;
        private volatile bool _running;
        private bool _disposed;

        /// <inheritdoc/>
        public bool IsRunning => _running;

        /// <summary>Open against the process's standard streams.</summary>
        public StdioServerTransport() : this(Console.OpenStandardInput(), Console.OpenStandardOutput()) { }

        /// <summary>Overload for tests — accepts arbitrary read/write streams.</summary>
        public StdioServerTransport(Stream input, Stream output)
        {
            _input = input ?? throw new ArgumentNullException(nameof(input));
            _output = output ?? throw new ArgumentNullException(nameof(output));
        }

        /// <inheritdoc/>
        public void Start(DapServerRequestHandler onRequest)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(StdioServerTransport));
            if (_running) return;
            if (onRequest == null) throw new ArgumentNullException(nameof(onRequest));
            _running = true;
            DapServerRequestHandler handler = onRequest;
            _readPump = new Thread(() => ReadPumpLoop(handler))
            {
                IsBackground = true,
                Name = "DapStdioServerTransport.ReadPump",
            };
            _readPump.Start();
        }

        /// <inheritdoc/>
        public void Stop()
        {
            if (!_running) return;
            _running = false;
            // Stdin close is not always supported on every host; best-effort.
            try { _input.Close(); } catch { /* swallow */ }
        }

        /// <inheritdoc/>
        public void Broadcast(DapEvent evt)
        {
            if (!_running) return;
            Send(evt);
        }

        /// <inheritdoc/>
        public void Write(DapResponse response) => Send(response);

        private void Send(DapMessage message)
        {
            if (!_running) return;
            byte[] body = DapMessageParser.Serialize(message);
            lock (_sendLock)
            {
                try
                {
                    ContentLengthWriter.Write(_output, body);
                    _output.Flush();
                }
                catch { /* swallow */ }
            }
        }

        private void ReadPumpLoop(DapServerRequestHandler onRequest)
        {
            try
            {
                while (_running)
                {
                    byte[] body = ContentLengthReader.Read(_input);
                    DapMessage msg = DapMessageParser.Parse(body);
                    if (msg is DapRequest req) onRequest(req, this);
                }
            }
            catch (IOException) { /* stdin closed */ }
            catch (ObjectDisposedException) { /* stream disposed */ }
            catch { _running = false; }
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
