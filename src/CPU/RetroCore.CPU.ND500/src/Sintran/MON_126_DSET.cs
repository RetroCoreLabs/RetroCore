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
        /// DSET
        /// Code 126 (octal) = 86 decimal
        /// </summary>
        ///
        /// Function:
        /// Sets an RT program to start after a given period. It is then moved from the time queue to the execut
        ///
        /// Input Parameters:
        ///   rtProgram - Address of the RT description. Use 0 for the calling program.
        ///   basicTimeUnits - The number of basic time units to stay in the time queue.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult DSET(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint rtProgram = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Address of the RT description. Use 0 for the calling program.
            uint basicTimeUnits = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // The number of basic time units to stay in the time queue.

            // TODO: Implement DSET logic
            // Sets an RT program to start after a given period. It is then moved from the time queue to the execut

            Logger.Log($"MON 126B [DSET / DelayStartRT]: rtProgram={rtProgram}, basicTimeUnits={basicTimeUnits} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(86, "DSET", argCount, argAddresses);
        }
    }
}

#endif
