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
        /// RLDIR
        /// Code 247 (octal) = 167 decimal
        /// </summary>
        ///
        /// Function:
        /// Releases a directory. The directory must have been reserved with ReserveDir.
        ///
        /// Input Parameters:
        ///   directoryIndex - Directory index. Use @LIST-DIRECTORIES to find the directory index.
        ///   errCode - Standard Error Code. See appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult RLDIR(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint directoryIndex = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Directory index. Use @LIST-DIRECTORIES to find the directory index.
            uint errCode = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Standard Error Code. See appendix A.

            Logger.Log($"MON 247B [RLDIR / ReleaseDirectory]: directoryIndex={directoryIndex}, errCode={errCode} -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement RLDIR logic
            // Releases a directory. The directory must have been reserved with ReserveDir.

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(167, "RLDIR", argCount, argAddresses);
        }
    }
}

#endif
