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
        /// GPRNAM
        /// Code 426 (octal) = 278 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the number of a process in the ND-500. You specify the process name. The process number is assi
        ///
        /// Input Parameters:
        ///   p - Process name. You may include a user name, e.g. (P-HANSEN)WP-PROCESS.
        ///   param2 - Process number in bit 31:16 and magic number in bit 15:0.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult GPRNAM(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint p = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Process name. You may include a user name, e.g. (P-HANSEN)WP-PROCESS.
            uint param2 = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Process number in bit 31:16 and magic number in bit 15:0.

            // TODO: Implement GPRNAM logic
            // Gets the number of a process in the ND-500. You specify the process name. The process number is assi

            Logger.Log($"MON 426B [GPRNAM / GetProcessByName]: ProcessName={p:X8}, Param2={param2:X8} -> Error: Not implemented", Logger.LogLevel.Device);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(278, "GPRNAM", argCount, argAddresses);
        }
    }
}

#endif
