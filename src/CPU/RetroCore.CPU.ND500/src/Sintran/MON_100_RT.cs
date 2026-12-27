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
        /// RT
        /// Code 100 (octal) = 64 decimal
        /// </summary>
        ///
        /// Function:
        /// Starts an RT program. The program is moved to the execution queue. It is executed according to its p
        ///
        /// Input Parameters:
        ///   r - Address of RT description. Use 0 for your own RT description address.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult RT(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint r = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Address of RT description. Use 0 for your own RT description address.

            // TODO: Implement RT logic
            // Starts an RT program. The program is moved to the execution queue. It is executed according to its p

            // Skeleton: Set K=false and throw not implemented
            Logger.Log($"MON 100B [RT / StartRTProgram]: RTDescAddr=0x{r:X} -> Error: Not implemented", Logger.LogLevel.Warning);
            return UnimplementedMon(64, "RT", argCount, argAddresses);
        }
    }
}

#endif
