//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// SINTRAN III Monitor Call Emulation Layer for ND-500.
    /// Reference: ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// EXPFI
        /// Code 231 (octal) = 153 decimal
        /// </summary>
        ///
        /// Function:
        /// Expands the file size. You use this monitor call to increase the size of contiguous and allocated fi
        ///
        /// Input Parameters:
        ///   fileName - Buffer address containing file name. May be abbreviated but slows execution.
        ///   additionalPages - Number of additional pages to add to file.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1
        internal MonitorCallResult EXPFI(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint fileName = (argCount > 0) ? argAddresses[0] : 0; // Buffer address for file name.
            uint additionalPages = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Number of additional pages.

            // TODO: Implement EXPFI logic
            // Expands the file size. You use this monitor call to increase the size of contiguous and allocated fi

            // Skeleton: Set K=false and throw not implemented
            Logger.Log($"MON 231B [EXPFI / Expand file]: additionalPages={additionalPages} -> Error: Not implemented", Logger.LogLevel.Device);
            return UnimplementedMon(153, "EXPFI", argCount, argAddresses);
        }
    }
}

#endif
