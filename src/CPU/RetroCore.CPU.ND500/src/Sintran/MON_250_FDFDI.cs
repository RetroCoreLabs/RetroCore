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
        /// FDFDI
        /// Code 250 (octal) = 168 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the user’s default directory. The directory index and the user index are returned.
        ///
        /// Input Parameters:
        ///   param0 - The user name. A user in a remote system may be identified.
        ///   directoryIndex - The directory index.
        ///   userIndex - The user index in the directory.
        ///   errCode - Standard Error Code. See appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult FDFDI(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint param0 = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // The user name. A user in a remote system may be identified.
            uint directoryIndex = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // The directory index.
            uint userIndex = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // The user index in the directory.
            uint errCode = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // Standard Error Code. See appendix A.

            Logger.Log($"MON 250B [FDFDI / FindDefaultDirectory]: userName=0x{param0:X} -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement FDFDI logic
            // Gets the user's default directory. The directory index and the user index are returned.

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(168, "FDFDI", argCount, argAddresses);
        }
    }
}

#endif
