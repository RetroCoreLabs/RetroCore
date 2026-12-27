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
        /// 5TMOUT
        /// Code 514 (octal) = 332 decimal
        /// </summary>
        ///
        /// Function:
        /// Suspends the execution of an ND-500 program for a given time. The execution then continues after the
        ///
        /// Input Parameters:
        ///   noOfTimeUnits - Number of time units to suspend the program. Use 0 to restart programs immediate
        ///   timeUnit - The type of time units. 1 = basic time units, i.e. 1/50th of a second, 2 = secon
        ///   returnStatus - Restart cause. 0 means that the defined time has elapsed. 1 means that an interr
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult _5TMOUT(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint noOfTimeUnits = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Number of time units to suspend the program. Use 0 to restart programs immediate
            uint timeUnit = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // The type of time units. 1 = basic time units, i.e. 1/50th of a second, 2 = secon
            uint returnStatus = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Restart cause. 0 means that the defined time has elapsed. 1 means that an interr

            // TODO: Implement _5TMOUT logic
            // Suspends the execution of an ND-500 program for a given time. The execution then continues after the

            Logger.Log($"MON 514B [5TMOUT / Timeout]: TimeUnits={noOfTimeUnits}, TimeUnit={timeUnit}, ReturnStatus={returnStatus} -> Error: Not implemented", Logger.LogLevel.Device);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(332, "5TMOUT", argCount, argAddresses);
        }
    }
}

#endif
