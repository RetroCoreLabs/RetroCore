//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Requests
{
    /// <summary>
    /// Arguments for <c>listDataBreakpoints</c> (RetroCore-custom) — no
    /// arguments on the wire. The adapter replies with the authoritative list
    /// of data breakpoints (watchpoints) it currently has installed, letting
    /// CLI / UI clients render a <c>watch.list</c> view.
    /// </summary>
    [DapWireType("Request")]
    public class ListDataBreakpointsRequest
    {
    }
}
