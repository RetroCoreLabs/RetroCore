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
        /// SCROP
        /// Code 235 (octal) = 157 decimal
        /// </summary>
        ///
        /// Function:
        /// Opens a file as a scratch file. A maximum of 64 pages of the file is kept when you close the file. U
        ///
        /// Input Parameters:
        ///   None
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult SCROP(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            // No input parameters

            Logger.Log($"MON 235B [SCROP / ScratchOpen]: -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement SCROP logic
            // Opens a file as a scratch file. A maximum of 64 pages of the file is kept when you close the file. U

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(157, "SCROP", argCount, argAddresses);
        }
    }
}

#endif
