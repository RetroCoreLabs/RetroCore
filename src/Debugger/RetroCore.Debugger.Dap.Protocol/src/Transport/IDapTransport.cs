//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Debugger.Dap.Protocol.Messages;

namespace RetroCore.Debugger.Dap.Protocol.Transport
{
    /// <summary>
    /// Client-side transport contract. Implementations live in the Client package:
    /// <c>InProcessTransport</c> (same-binary direct dispatch), <c>TcpTransport</c>,
    /// <c>UnixSocketTransport</c>, <c>NamedPipeTransport</c>, <c>StdioTransport</c>.
    /// </summary>
    /// <remarks>
    /// The transport is not responsible for request/response correlation — that's
    /// the <c>DapClient</c>'s job, because the same correlation logic applies to
    /// every transport flavour. Transport is the dumb byte-plumbing layer.
    /// </remarks>
    public interface IDapTransport : IDisposable
    {
        /// <summary>True between a successful <see cref="Open"/> and the next <see cref="Close"/>.</summary>
        bool IsOpen { get; }

        /// <summary>Open the transport (connect the socket, attach to the in-proc sink, etc.).</summary>
        void Open();

        /// <summary>Close the transport. Idempotent.</summary>
        void Close();

        /// <summary>Send <paramref name="message"/> to the peer. Fire-and-forget at this layer.</summary>
        void Send(DapMessage message);

        /// <summary>Fires for every message received from the peer.</summary>
        event DapTransportMessageHandler? MessageReceived;

        /// <summary>Fires exactly once when the transport closes (peer disconnect, explicit Close, fatal error).</summary>
        event DapTransportClosedHandler? Closed;
    }
}
