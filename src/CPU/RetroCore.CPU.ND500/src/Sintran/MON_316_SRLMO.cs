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
        /// SRLMO
        /// Code 316 (octal) = 206 decimal
        /// </summary>
        ///
        /// Function:
        /// Switches remote file access on and off. The COSMOS network allows you to access files in remote comp
        ///
        /// Input Parameters:
        ///   remoteModeFlag - Remote mode flag. 0=off, 1=on.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1
        internal MonitorCallResult SRLMO(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint remoteModeFlag = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Remote mode. 0=off, 1=on.

            // TODO: Implement SRLMO logic
            // Switches remote file access on and off. The COSMOS network allows you to access files in remote comp

            Logger.Log($"MON 316B [SRLMO / SetRemoteMode]: remoteModeFlag={remoteModeFlag} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(206, "SRLMO", argCount, argAddresses);
        }
    }
}

#endif
