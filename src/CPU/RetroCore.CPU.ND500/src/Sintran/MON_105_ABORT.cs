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
        /// ABORT
        /// Code 105 (octal) = 69 decimal
        /// </summary>
        ///
        /// Function:
        /// Stops an RT program. It is removed from the time or execution queue. All reserved devices and files 
        ///
        /// Input Parameters:
        ///   None
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult ABORT(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            // No input parameters

            // TODO: Implement ABORT logic
            // Stops an RT program. It is removed from the time or execution queue. All reserved devices and files

            // Skeleton: Set K=false and throw not implemented
            Logger.Log("MON 105B [ABORT / StopRTProgram]: -> Error: Not implemented", Logger.LogLevel.Warning);
            return UnimplementedMon(69, "ABORT", argCount, argAddresses);
        }
    }
}

#endif
