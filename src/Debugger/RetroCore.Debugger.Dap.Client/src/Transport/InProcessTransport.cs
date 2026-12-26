//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Transport;

namespace RetroCore.Debugger.Dap.Client.Transport
{
    /// <summary>
    /// In-process transport — calls the server's <see cref="IDapRequestSink"/>
    /// directly. No JSON, no sockets, no threads beyond whichever thread the
    /// caller uses. Ideal for same-binary deployments (Avalonia UI debugger,
    /// CLI console debugger, end-to-end smoke tests).
    /// </summary>
    public sealed class InProcessTransport : IDapTransport
    {
        private readonly IDapRequestSink _sink;
        private bool _isOpen;
        private bool _disposed;

        /// <inheritdoc/>
        public bool IsOpen => _isOpen;

        /// <inheritdoc/>
        public event DapTransportMessageHandler? MessageReceived;

        /// <inheritdoc/>
        public event DapTransportClosedHandler? Closed;

        /// <summary>Wrap the server-side <paramref name="sink"/>.</summary>
        public InProcessTransport(IDapRequestSink sink)
        {
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        }

        /// <inheritdoc/>
        public void Open()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(InProcessTransport));
            if (_isOpen) return;
            _sink.EventEmitted += OnServerEvent;
            _sink.ReverseRequestEmitted += OnServerReverseRequest;
            _isOpen = true;
        }

        /// <inheritdoc/>
        public void Close()
        {
            if (!_isOpen) return;
            _sink.EventEmitted -= OnServerEvent;
            _sink.ReverseRequestEmitted -= OnServerReverseRequest;
            _isOpen = false;
            Closed?.Invoke("explicit close");
        }

        /// <inheritdoc/>
        public void Send(DapMessage message)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(InProcessTransport));
            if (!_isOpen) throw new InvalidOperationException("Transport is not open.");

            if (message is DapRequest req)
            {
                DapResponse resp = _sink.SendRequest(req);
                MessageReceived?.Invoke(resp);
                return;
            }

            if (message is DapResponse reverseReply)
            {
                // Reverse-request reply: hand back to the server sink.
                _sink.DeliverReverseResponse(reverseReply);
                return;
            }
            // Events from the client side aren't meaningful — silently ignore to match
            // the TCP transport's fire-and-forget semantics.
        }

        private void OnServerEvent(DapEvent evt)
        {
            MessageReceived?.Invoke(evt);
        }

        private void OnServerReverseRequest(DapRequest req)
        {
            MessageReceived?.Invoke(req);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed) return;
            Close();
            _disposed = true;
        }
    }
}
