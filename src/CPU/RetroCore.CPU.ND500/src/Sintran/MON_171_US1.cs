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
        /// US1
        /// Code 171 (octal) = 121 decimal
        /// </summary>
        ///
        /// Function:
        /// User-defined monitor call. You can implement up to 8 monitor calls yourself. These are named UserDef
        ///
        /// Input Parameters:
        ///   None
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult US1(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            // No input parameters

            // TODO: Implement US1 logic
            // User-defined monitor call. You can implement up to 8 monitor calls yourself. These are named UserDef

            Logger.Log($"MON 171B [US1 / User-defined 1]: -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(121, "US1", argCount, argAddresses);
        }
    }
}

#endif
