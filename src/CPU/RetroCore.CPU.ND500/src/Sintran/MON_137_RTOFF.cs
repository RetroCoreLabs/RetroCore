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
        /// RTOFF
        /// Code 137 (octal) = 95 decimal
        /// </summary>
        ///
        /// Function:
        /// Disables start of RT programs. No RT program can be started before EnableRTStart is executed.
        ///
        /// Input Parameters:
        ///   rtDescAddress - Address of the RT description. 0=calling program.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1
        internal MonitorCallResult RTOFF(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint rtDescAddress = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // RT description address. 0=calling program.

            // TODO: Implement RTOFF logic
            // Disables start of RT programs. No RT program can be started before EnableRTStart is executed.

            Logger.Log($"MON 137B [RTOFF / DisableRTStart]: rtDescAddress={rtDescAddress} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(95, "RTOFF", argCount, argAddresses);
        }
    }
}

#endif
