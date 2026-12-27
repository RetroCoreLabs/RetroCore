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
        /// RTON
        /// Code 136 (octal) = 94 decimal
        /// </summary>
        ///
        /// Function:
        /// RTON RT programs cannot be started after DisableRTStart has been executed. Use EnableRTStart to do t
        ///
        /// Input Parameters:
        ///   r - Address of the RT description. 0 means calling program.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult RTON(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint r = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Address of the RT description. 0 means calling program.

            // TODO: Implement RTON logic
            // RTON RT programs cannot be started after DisableRTStart has been executed. Use EnableRTStart to do t

            Logger.Log($"MON 136B [RTON / EnableRTStart]: r={r} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(94, "RTON", argCount, argAddresses);
        }
    }
}

#endif
