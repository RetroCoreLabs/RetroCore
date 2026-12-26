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
    /// Named delegate fired by <see cref="IDapTransport"/> when a DAP message
    /// arrives from the peer. Handlers should return quickly — the transport's
    /// read pump is blocked until the delegate returns.
    /// </summary>
    /// <param name="message">The decoded request, response, or event.</param>
    public delegate void DapTransportMessageHandler(DapMessage message);
}
