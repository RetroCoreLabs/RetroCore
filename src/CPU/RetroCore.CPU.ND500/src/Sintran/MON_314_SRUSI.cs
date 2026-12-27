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
        /// SRUSI
        /// Code 314 (octal) = 204 decimal
        /// </summary>
        ///
        /// Function:
        /// Sets default values for COSMOS remote file access. You can specify the default remote system, the re
        ///
        /// Input Parameters:
        ///   remotesystemname - 
        ///   userowningthefilesintheremotesystem - 
        ///   theuserspassword - 
        ///   theusersprojectpassword - 
        ///   standardErrorCodeSeeappendixA - 
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult SRUSI(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint remotesystemname = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // 
            uint userowningthefilesintheremotesystem = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // 
            uint theuserspassword = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // 
            uint theusersprojectpassword = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // 
            uint standardErrorCodeSeeappendixA = (argCount > 4) ? ReadMemory32(argAddresses[4]) : 0; // 

            // TODO: Implement SRUSI logic
            // Sets default values for COSMOS remote file access. You can specify the default remote system, the re

            Logger.Log($"MON 314B [SRUSI / SetRemoteUserInfo]: remotesystemname={remotesystemname}, userowningthefilesintheremotesystem={userowningthefilesintheremotesystem}, theuserspassword={theuserspassword}, theusersprojectpassword={theusersprojectpassword}, standardErrorCodeSeeappendixA={standardErrorCodeSeeappendixA} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(204, "SRUSI", argCount, argAddresses);
        }
    }
}

#endif
