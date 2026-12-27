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
        /// FDINA
        /// Code 243 (octal) = 163 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets directory index and name index. The name index identifies the device description of the disk. Y
        ///
        /// Input Parameters:
        ///   None
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult FDINA(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            // No input parameters

            Logger.Log($"MON 243B [FDINA / FindDirectoryAndNameIndex]: -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement FDINA logic
            // Gets directory index and name index. The name index identifies the device description of the disk. Y

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(163, "FDINA", argCount, argAddresses);
        }
    }
}

#endif
