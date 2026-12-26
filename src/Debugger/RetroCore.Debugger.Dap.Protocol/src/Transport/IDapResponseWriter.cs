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
    /// Passed to a <see cref="DapServerRequestHandler"/> — lets the handler send
    /// exactly one <see cref="DapResponse"/> back on the originating connection
    /// without having to know whether it's TCP, Unix-socket, stdio, etc.
    /// </summary>
    public interface IDapResponseWriter
    {
        /// <summary>Send the response. Transport-specific framing is applied internally.</summary>
        void Write(DapResponse response);
    }
}
