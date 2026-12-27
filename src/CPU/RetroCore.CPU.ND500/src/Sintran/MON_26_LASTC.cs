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
        /// LASTC
        /// Code 26 (octal) = 22 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the last character typed on a terminal. The monitor call can be used to terminate long output s
        ///
        /// Input Parameters:
        ///   deviceNumber - Logical device number of a terminal.
        ///   lastCharTyped - The last character typed on the terminal.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult LASTC(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint deviceNumber = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Logical device number of a terminal.
            uint lastCharTyped = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // The last character typed on the terminal.

            Logger.Log($"MON 26B [LASTC / GetLastCharacter]: deviceNumber={deviceNumber} -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement LASTC logic
            // Gets the last character typed on a terminal. The monitor call can be used to terminate long output s

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(22, "LASTC", argCount, argAddresses);
        }
    }
}

#endif
