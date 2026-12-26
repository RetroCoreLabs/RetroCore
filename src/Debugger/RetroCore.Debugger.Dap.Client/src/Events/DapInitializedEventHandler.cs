//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Dap.Client.Events
{
    /// <summary>
    /// Named delegate fired by <see cref="DapClient.Initialized"/>. The DAP
    /// <c>initialized</c> event carries no body.
    /// </summary>
    public delegate void DapInitializedEventHandler();
}
