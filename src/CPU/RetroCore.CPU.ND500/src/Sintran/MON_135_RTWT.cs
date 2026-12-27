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
        /// RTWT
        /// Code 135 (octal) = 93 decimal
        /// </summary>
        ///
        /// Function:
        /// Sets the RT program in a waiting state. It is restarted by StartRTProgram or @RT. Execution continue
        ///
        /// Input Parameters:
        ///   None
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult RTWT(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            // No input parameters

            // TODO: Implement RTWT logic
            // Sets the RT program in a waiting state. It is restarted by StartRTProgram or @RT. Execution continue

            Logger.Log($"MON 135B [RTWT / RTWait]: -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(93, "RTWT", argCount, argAddresses);
        }
    }
}

#endif
