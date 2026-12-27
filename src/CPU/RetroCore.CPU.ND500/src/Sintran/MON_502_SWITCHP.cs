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
        /// SWITCHP
        /// Code 502 (octal) = 322 decimal
        /// </summary>
        ///
        /// Function:
        /// Sets the current process in a wait state. Restarts another process. This is similar to executing a S
        ///
        /// Input Parameters:
        ///   p - Process number to start.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult SWITCHP(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint p = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Process number to start.

            // TODO: Implement SWITCHP logic
            // Sets the current process in a wait state. Restarts another process. This is similar to executing a S

            Logger.Log($"MON 502B [SWITCHP / SwitchProcess]: ProcessNumber={p} -> Error: Not implemented", Logger.LogLevel.Device);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(322, "SWITCHP", argCount, argAddresses);
        }
    }
}

#endif
