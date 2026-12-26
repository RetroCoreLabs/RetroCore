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
    /// Arguments for <c>listInstructionBreakpoints</c> (RetroCore-custom) — no
    /// arguments on the wire. The adapter replies with the authoritative list
    /// of instruction-address breakpoints it currently has installed, letting
    /// CLI / UI clients render a <c>break.list</c> view without relying on a
    /// client-side mirror that may drift when other DAP clients are attached.
    /// </summary>
    [DapWireType("Request")]
    public class ListInstructionBreakpointsRequest
    {
    }
}
