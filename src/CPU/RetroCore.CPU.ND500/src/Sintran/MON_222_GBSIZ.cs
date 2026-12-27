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
        /// GBSIZ
        /// Code 222 (octal) = 146 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the size of your address area. Your address area may consist of one or two 128 Kbyte areas. Thi
        ///
        /// Input Parameters:
        ///   None
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult GBSIZ(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            // No input parameters

            // TODO: Implement GBSIZ logic
            // Gets the size of your address area. Your address area may consist of one or two 128 Kbyte areas. Thi

            // Skeleton: Set K=false and throw not implemented
            Logger.Log("MON 222B [GBSIZ / Get address area size]: -> Error: Not implemented", Logger.LogLevel.Device);
            return UnimplementedMon(146, "GBSIZ", argCount, argAddresses);
        }
    }
}

#endif
