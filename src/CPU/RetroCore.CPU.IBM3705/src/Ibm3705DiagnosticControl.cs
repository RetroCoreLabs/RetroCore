//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.IBM3705
{
    /// <summary>
    /// The positions of the DIAGNOSTIC CONTROL switch in which the controller runs and can load
    /// (GC30-3004-6 pages 5-6 and 5-10). The other positions are test functions and are not built.
    /// </summary>
    public enum Ibm3705DiagnosticControl
    {
        /// <summary>PROCESS: a CCU check starts an IPL.</summary>
        Process,

        /// <summary>CCU CHECK HARD STOP: a CCU check stops the processor.</summary>
        CcuCheckHardStop,

        /// <summary>BYPASS CCU CHECK STOP: the processor goes on.</summary>
        BypassCcuCheckStop,
    }
}
