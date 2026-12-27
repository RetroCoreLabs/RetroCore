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
        /// GTMOD
        /// Code 306 (octal) = 198 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the terminal mode. The terminal mode tells how the terminal function, i.e. if all letters are c
        ///
        /// Input Parameters:
        ///   deviceNo - The logical device number of the terminal. See appendix B.
        ///
        /// Output Parameters:
        ///   terminalMode - Terminal mode written to argAddresses[1].
        ///   K flag set on error, error code in W1
        internal MonitorCallResult GTMOD(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint deviceNo = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Logical device number.
                                                                                // --- OUTPUT PARAMETERS ---
                                                                                // terminalMode written to argAddresses[1]

            // TODO: Implement GTMOD logic
            // Gets the terminal mode. The terminal mode tells how the terminal function, i.e. if all letters are c

            Logger.Log($"MON 306B [GTMOD / GetTerminalMode]: deviceNo={deviceNo} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(198, "GTMOD", argCount, argAddresses);
        }
    }
}

#endif
