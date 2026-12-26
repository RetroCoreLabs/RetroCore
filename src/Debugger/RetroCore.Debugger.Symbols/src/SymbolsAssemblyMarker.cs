//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Symbols
{
    /// <summary>
    /// Empty public type used by tests and tools to resolve the package
    /// assembly via <c>typeof(SymbolsAssemblyMarker).Assembly</c>. The
    /// real surface — format readers and the default symbol provider —
    /// arrives in Phase D Waves D2-D9. See
    /// <c>src/docs/RetroCore.Debugger.TODO.md</c> for the rollout plan.
    /// </summary>
    public static class SymbolsAssemblyMarker
    {
    }
}
