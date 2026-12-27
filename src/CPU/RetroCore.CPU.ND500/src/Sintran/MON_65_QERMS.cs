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
        /// QERMS
        /// Code 65 (octal) = 53 decimal
        /// </summary>
        ///
        /// Function:
        /// Displays a file system error message. Appendix A shows the messages connected to each error number. 
        ///
        /// Input Parameters:
        ///   None
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult QERMS(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            // No input parameters

            Logger.Log($"MON 65B [QERMS / DisplayErrorMessage]: -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement QERMS logic
            // Displays a file system error message. Appendix A shows the messages connected to each error number.

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(53, "QERMS", argCount, argAddresses);
        }
    }
}

#endif
