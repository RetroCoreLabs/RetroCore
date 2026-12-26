//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Protocol.Events;

namespace RetroCore.Debugger.Dap.Client.Events
{
    /// <summary>Named delegate fired by <see cref="DapClient.Stopped"/>.</summary>
    /// <param name="body">The <c>stopped</c> event body — reason, thread, hit breakpoint ids.</param>
    public delegate void DapStoppedEventHandler(StoppedEventBody body);
}
