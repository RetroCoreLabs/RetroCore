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
        /// SUSCN
        /// Code 241 (octal) = 161 decimal
        /// </summary>
        ///
        /// Function:
        /// Switches the user name you are logged in under. The command is similar to logging out and then loggi
        ///
        /// Input Parameters:
        ///   userName - Buffer address containing new user name.
        ///   password - Buffer address containing password.
        ///   projectPassword - Buffer address containing project password.
        ///
        /// Output Parameters:
        ///   status - Return status at argAddresses[3]. 0=public, 1=SYSTEM, 2=RT.
        ///   K flag set on error, error code in W1
        internal MonitorCallResult SUSCN(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint userName = (argCount > 0) ? argAddresses[0] : 0; // Buffer address for new user name.
            uint password = (argCount > 1) ? argAddresses[1] : 0; // Buffer address for password.
            uint projectPassword = (argCount > 2) ? argAddresses[2] : 0; // Buffer address for project password.
                                                                         // --- OUTPUT PARAMETERS ---
                                                                         // status written to argAddresses[3]. 0=public, 1=SYSTEM, 2=RT.

            Logger.Log($"MON 241B [SUSCN / SwitchUser]: userName=0x{userName:X}, password=0x{password:X}, projectPassword=0x{projectPassword:X} -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement SUSCN logic
            // Switches the user name you are logged in under. The command is similar to logging out and then loggi

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(161, "SUSCN", argCount, argAddresses);
        }
    }
}

#endif
