//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Protocol.Transport;

namespace RetroCore.Debugger.Dap.Server.Transport
{
    /// <summary>
    /// Told when a client's connection has ended, whether it said goodbye or not.
    /// </summary>
    /// <param name="client">
    /// The writer its requests came with.
    /// </param>
    internal delegate void DapClientGoneHandler(IDapResponseWriter client);

    /// <summary>
    /// A transport that says when a client's connection has ended.
    /// </summary>
    internal interface ITellsOfGoneClients
    {
        /// <summary>
        /// Raised for each connection that has ended, on any thread.
        /// </summary>
        event DapClientGoneHandler? ClientGone;
    }
}
