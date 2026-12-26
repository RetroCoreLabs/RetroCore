//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Protocol.Events;

namespace RetroCore.Debugger.Dap.Client.Events
{
    /// <summary>Named delegate fired by <see cref="DapClient.Exited"/>.</summary>
    /// <param name="body">Exited event body — carries the exit code.</param>
    public delegate void DapExitedEventHandler(ExitedEventBody body);
}
