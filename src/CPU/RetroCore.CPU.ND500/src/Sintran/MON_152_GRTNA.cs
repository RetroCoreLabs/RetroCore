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
        /// GRTNA
        /// Code 152 (octal) = 106 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the name of an RT program. You specify the RT description address.
        ///
        /// Input Parameters:
        ///   r - The address of the RT description. Use 0 for the calling program.
        ///   param2 - Name of the RT program. The name is returned with a terminal apostrophe if less 
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult GRTNA(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint r = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // The address of the RT description. Use 0 for the calling program.
            uint param2 = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Name of the RT program. The name is returned with a terminal apostrophe if less 

            // TODO: Implement GRTNA logic
            // Gets the name of an RT program. You specify the RT description address.

            Logger.Log($"MON 152B [GRTNA / Get RT Name]: r=0x{r:X}, param2=0x{param2:X} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(106, "GRTNA", argCount, argAddresses);
        }
    }
}

#endif
