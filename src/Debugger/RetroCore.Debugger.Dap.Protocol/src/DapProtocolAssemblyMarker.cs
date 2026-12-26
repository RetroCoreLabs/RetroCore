//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Dap.Protocol
{
    /// <summary>
    /// Empty public type used by tests and consumers to resolve the package assembly
    /// via <c>typeof(DapProtocolAssemblyMarker).Assembly</c> without taking a dependency
    /// on any specific DTO. Cheap alternative to emitting an <c>InternalsVisibleTo</c>
    /// attribute or publishing a random internal type.
    /// </summary>
    public static class DapProtocolAssemblyMarker
    {
    }
}
