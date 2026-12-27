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
        /// CRALN
        /// Code 253 (octal) = 171 decimal
        /// </summary>
        ///
        /// Function:
        /// Creates new versions of a file. You may create new versions for both indexed, contiguous and allocat
        ///
        /// Input Parameters:
        ///   firstPage - The file name including the version number. The version number defines the total
        ///   noOfPages - Start address of the first new version. Use 0 for contiguous and indexed files.
        ///   errCode - File size in pages. Use 0 for indexed files.
        ///   param4 - Standard Error Code. See appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult CRALN(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint firstPage = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // The file name including the version number. The version number defines the total
            uint noOfPages = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Start address of the first new version. Use 0 for contiguous and indexed files.
            uint errCode = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // File size in pages. Use 0 for indexed files.
            uint param4 = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // Standard Error Code. See appendix A.

            Logger.Log($"MON 253B [CRALN / CreateAlternateVersion]: firstPage={firstPage}, noOfPages={noOfPages} -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement CRALN logic
            // Creates new versions of a file. You may create new versions for both indexed, contiguous and allocat

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(171, "CRALN", argCount, argAddresses);
        }
    }
}

#endif
