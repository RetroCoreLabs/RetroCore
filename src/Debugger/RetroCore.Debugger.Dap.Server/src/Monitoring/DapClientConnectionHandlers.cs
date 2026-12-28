//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Dap.Server.Monitoring
{
    /// <summary>Told when a debugger client has connected.</summary>
    /// <param name="connection">The record of the new connection.</param>
    public delegate void DapClientConnectedHandler(DapClientConnectionInfo connection);

    /// <summary>Told when a debugger client has gone.</summary>
    /// <param name="connection">The record of the connection, with its final counts.</param>
    /// <param name="reason">Why it ended, in a few words.</param>
    public delegate void DapClientDisconnectedHandler(DapClientConnectionInfo connection, string reason);
}
