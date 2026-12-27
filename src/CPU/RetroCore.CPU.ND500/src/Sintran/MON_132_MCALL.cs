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
        /// MCALL
        /// Code 132 (octal) = 90 decimal
        /// </summary>
        ///
        /// Function:
        /// Calls a routine on another segment in the ND-100. You can divide an ND-100 RT program between variou
        ///
        /// Input Parameters:
        ///   subroutineAddr - Address of routine.
        ///   newSegment - New segments. The most significant byte identifies the first segment. The least 
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult MCALL(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint subroutineAddr = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Address of routine.
            uint newSegment = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // New segments. The most significant byte identifies the first segment. The least 

            // TODO: Implement MCALL logic
            // Calls a routine on another segment in the ND-100. You can divide an ND-100 RT program between variou

            Logger.Log($"MON 132B [MCALL / MultiSegmentCall]: subroutineAddr={subroutineAddr}, newSegment={newSegment} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(90, "MCALL", argCount, argAddresses);
        }
    }
}

#endif
