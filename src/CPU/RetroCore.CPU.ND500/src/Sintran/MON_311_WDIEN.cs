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
        /// WDIEN
        /// Code 311 (octal) = 201 decimal
        /// </summary>
        ///
        /// Function:
        /// Changes the information about a directory. The complete contents of the directory entry is set. The 
        ///
        /// Input Parameters:
        ///   dirIndex - The directory index. See GetDirUserIndexes.
        ///   errCode - The 48 byte directory entry. See Appendix C.
        ///   param3 - Standard Error Code. See Appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult WDIEN(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint dirIndex = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // The directory index. See GetDirUserIndexes.
            uint errCode = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // The 48 byte directory entry. See Appendix C.
            uint param3 = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Standard Error Code. See Appendix A.

            // TODO: Implement WDIEN logic
            // Changes the information about a directory. The complete contents of the directory entry is set. The

            Logger.Log($"MON 311B [WDIEN / WriteDirectoryEntry]: dirIndex={dirIndex}, errCode={errCode}, param3={param3} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(201, "WDIEN", argCount, argAddresses);
        }
    }
}

#endif
