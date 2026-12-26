//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Protocol.Messages;

namespace RetroCore.Debugger.Dap.Protocol.Transport
{
    /// <summary>
    /// Named delegate fired by <see cref="IDapRequestSink"/> when the in-process
    /// server pushes an event to subscribed clients. Used by the client's
    /// <c>InProcessTransport</c> to surface server-initiated events without
    /// going through the JSON/socket path.
    /// </summary>
    /// <param name="evt">The event about to be delivered.</param>
    public delegate void DapEventEmittedHandler(DapEvent evt);
}
