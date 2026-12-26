//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Protocol.Events;

namespace RetroCore.Debugger.Dap.Client.Events
{
    /// <summary>Named delegate fired by <see cref="DapClient.Terminated"/>. <paramref name="body"/> may be null when the server sent an empty body.</summary>
    /// <param name="body">Optional terminated event body.</param>
    public delegate void DapTerminatedEventHandler(TerminatedEventBody? body);
}
