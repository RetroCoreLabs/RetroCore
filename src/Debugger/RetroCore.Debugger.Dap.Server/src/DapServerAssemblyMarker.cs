//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Dap.Server
{
    /// <summary>
    /// Empty public type used by tests and tools to resolve the package assembly
    /// via <c>typeof(DapServerAssemblyMarker).Assembly</c> without taking a
    /// dependency on any specific handler or transport.
    /// </summary>
    public static class DapServerAssemblyMarker
    {
    }
}
