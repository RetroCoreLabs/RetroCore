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
        /// TMOUT
        /// Code 267 (octal) = 183 decimal
        /// </summary>
        ///
        /// Function:
        /// Suspends the execution of your program for a given time. The execution then continues after the moni
        ///
        /// Input Parameters:
        ///   noTimeUnits - Number of time units to suspend the program.
        ///   unitType - The type of time units. 1 = basic time units, i.e. 1/50th of a second, 2 = secon
        ///   restartReason - Restart cause. 0 means that the defined time has elapsed. 1 means that a break r
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult TMOUT(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint noTimeUnits = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Number of time units to suspend the program.
            uint unitType = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // The type of time units. 1 = basic time units, i.e. 1/50th of a second, 2 = secon
            uint restartReason = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Restart cause. 0 means that the defined time has elapsed. 1 means that a break r

            // TODO: Implement TMOUT logic
            // Suspends the execution of your program for a given time. The execution then continues after the moni

            Logger.Log($"MON 267B [TMOUT / TimeOut]: noTimeUnits={noTimeUnits}, unitType={unitType}, restartReason={restartReason} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(183, "TMOUT", argCount, argAddresses);
        }
    }
}

#endif
