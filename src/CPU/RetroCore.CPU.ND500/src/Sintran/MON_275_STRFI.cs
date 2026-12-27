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
        /// STRFI
        /// Code 275 (octal) = 189 decimal
        /// </summary>
        ///
        /// Function:
        /// Defines the file name to be used for terminals. This is normally `TERMINAL:`. Background users ident
        ///
        /// Input Parameters:
        ///   e - File name.
        ///   param2 - Standard Error Code. See appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult STRFI(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint e = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // File name.
            uint param2 = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Standard Error Code. See appendix A.

            // TODO: Implement STRFI logic
            // Defines the file name to be used for terminals. This is normally `TERMINAL:`. Background users ident

            Logger.Log($"MON 275B [STRFI / SetTerminalFile]: e={e}, param2={param2} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(189, "STRFI", argCount, argAddresses);
        }
    }
}

#endif
