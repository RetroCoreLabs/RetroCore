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
    /// Arguments for the <c>libdap</c>-custom <c>symbolList</c> request — dump the
    /// adapter's currently loaded symbol table. No parameters.
    /// </summary>
    [DapWireType("Request")]
    public class SymbolListRequest
    {
    }
}
