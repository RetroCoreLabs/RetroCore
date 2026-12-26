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
    /// Named delegate the server registers with <see cref="IDapServerTransport"/>
    /// to receive incoming requests. The handler synthesises the response via
    /// <paramref name="responseWriter"/>; the transport takes care of framing.
    /// </summary>
    /// <param name="request">The incoming request.</param>
    /// <param name="responseWriter">Writer used to send exactly one response back on the originating connection.</param>
    public delegate void DapServerRequestHandler(DapRequest request, IDapResponseWriter responseWriter);
}
