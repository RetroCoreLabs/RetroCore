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
        /// COPAG
        /// Code 251 (octal) = 169 decimal
        /// </summary>
        ///
        /// Function:
        /// Copies file pages between two opened files. One of the files may be a magnetic tape or floppy disk w
        ///
        /// Input Parameters:
        ///   None
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult COPAG(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            // No input parameters

            Logger.Log($"MON 251B [COPAG / CopyPages]: -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement COPAG logic
            // Copies file pages between two opened files. One of the files may be a magnetic tape or floppy disk w

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(169, "COPAG", argCount, argAddresses);
        }
    }
}

#endif
