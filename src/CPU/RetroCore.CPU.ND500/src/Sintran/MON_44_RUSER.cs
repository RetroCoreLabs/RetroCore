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
        /// RUSER
        /// Code 44 (octal) = 36 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets information about a user. The user entry in the directory is returned. It contains the user nam
        ///
        /// Input Parameters:
        ///   username - It may include a directory name, e.g. PACK-ONE:P-HANSEN.
        ///   userentry - The 64-byte user entry. See appendix C.
        ///   errorCode - Standard Error Code. See appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult RUSER(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint username = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // It may include a directory name, e.g. PACK-ONE:P-HANSEN.
            uint userentry = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // The 64-byte user entry. See appendix C.
            uint errorCode = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Standard Error Code. See appendix A.

            // TODO: Implement RUSER logic
            // Gets information about a user. The user entry in the directory is returned. It contains the user nam

            Logger.Log($"MON 44B [RUSER / ReadUser]: Username={username:X8}, UserEntry={userentry:X8}, ErrorCode={errorCode} -> Error: Not implemented", Logger.LogLevel.Device);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(36, "RUSER", argCount, argAddresses);
        }
    }
}

#endif
