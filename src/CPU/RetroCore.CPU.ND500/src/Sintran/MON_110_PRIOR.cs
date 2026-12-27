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
        /// PRIOR
        /// Code 110 (octal) = 72 decimal
        /// </summary>
        ///
        /// Function:
        /// Sets the priority of an RT program. RT programs may be given priorities from 0 to 255. SINTRAN III e
        ///
        /// Input Parameters:
        ///   rtProgram - Address of the RT description. You may use 0 for your own program.
        ///   priorityLevel - Priority.
        ///   oldPriority - The previous priority.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult PRIOR(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint rtProgram = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Address of the RT description. You may use 0 for your own program.
            uint priorityLevel = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Priority.
            uint oldPriority = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // The previous priority.

            // TODO: Implement PRIOR logic
            // Sets the priority of an RT program. RT programs may be given priorities from 0 to 255. SINTRAN III e

            // Skeleton: Set K=false and throw not implemented
            Logger.Log($"MON 110B [PRIOR / SetRTPriority]: RTProgAddr=0x{rtProgram:X}, Priority={priorityLevel} -> Error: Not implemented", Logger.LogLevel.Warning);
            return UnimplementedMon(72, "PRIOR", argCount, argAddresses);
        }
    }
}

#endif
