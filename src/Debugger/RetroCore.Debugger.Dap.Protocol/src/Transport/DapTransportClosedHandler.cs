//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Dap.Protocol.Transport
{
    /// <summary>
    /// Named delegate fired by <see cref="IDapTransport"/> or
    /// <see cref="IDapServerTransport"/> when the connection closes. The
    /// <paramref name="reason"/> is a short human-readable description suitable
    /// for a log line; it is not a machine-parseable error code.
    /// </summary>
    /// <param name="reason">Short reason for the close (e.g., <c>"peer disconnected"</c>).</param>
    public delegate void DapTransportClosedHandler(string reason);
}
