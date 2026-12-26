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
    /// Server-side transport contract. Implementations live in the Server package:
    /// <c>InProcessServerTransport</c>, <c>TcpServerTransport</c>,
    /// <c>UnixSocketServerTransport</c>, <c>NamedPipeServerTransport</c>,
    /// <c>StdioServerTransport</c>. All share the same entry point (a
    /// <see cref="DapServerRequestHandler"/>) so the server's request dispatch
    /// logic is transport-agnostic.
    /// </summary>
    public interface IDapServerTransport : IDisposable
    {
        /// <summary>True between <see cref="Start"/> and <see cref="Stop"/>.</summary>
        bool IsRunning { get; }

        /// <summary>
        /// Start accepting incoming connections and routing every request to
        /// <paramref name="onRequest"/>. Idempotent if already running.
        /// </summary>
        void Start(DapServerRequestHandler onRequest);

        /// <summary>Stop accepting connections and close any open ones. Idempotent.</summary>
        void Stop();

        /// <summary>Send <paramref name="evt"/> to every currently-connected client.</summary>
        void Broadcast(DapEvent evt);
    }
}
