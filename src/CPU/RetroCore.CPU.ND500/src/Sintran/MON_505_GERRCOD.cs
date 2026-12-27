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
        /// GERRCOD
        /// Code 505 (octal) = 325 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the error code from the swapper process. This is only relevant to programmed trap handlers. The
        ///
        /// Input Parameters:
        ///   None
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult GERRCOD(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            // No input parameters

            // TODO: Implement GERRCOD logic
            // Gets the error code from the swapper process. This is only relevant to programmed trap handlers. The

            Logger.Log("MON 505B [GERRCOD / GetErrorCode]: -> Error: Not implemented", Logger.LogLevel.Device);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(325, "GERRCOD", argCount, argAddresses);
        }
    }
}

#endif
