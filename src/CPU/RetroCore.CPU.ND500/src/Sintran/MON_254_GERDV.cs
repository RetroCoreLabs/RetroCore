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
        /// GERDV
        /// Code 254 (octal) = 172 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the logical device number of the error device. The error device may be reserved by an RT progra
        ///
        /// Input Parameters:
        ///   errorDevice - The logical device number of the error device.
        ///   rtProgram - RT description address of reserving RT program. 0 means unreserved.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult GERDV(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint errorDevice = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // The logical device number of the error device.
            uint rtProgram = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // RT description address of reserving RT program. 0 means unreserved.

            Logger.Log($"MON 254B [GERDV / GetErrorDevice]: -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement GERDV logic
            // Gets the logical device number of the error device. The error device may be reserved by an RT progra

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(172, "GERDV", argCount, argAddresses);
        }
    }
}

#endif
