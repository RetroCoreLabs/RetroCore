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
        /// DELPG
        /// Code 272 (octal) = 186 decimal
        /// </summary>
        ///
        /// Function:
        /// Deletes pages from a file. Pages between two page numbers are removed.
        ///
        /// Input Parameters:
        ///   fileNumber - File number.
        ///   firstPage - First page to be deleted.
        ///   lastPage - Last page to be deleted. -1 = delete to end of file.
        ///
        /// Output Parameters:
        ///   pagesDeleted - Number of pages deleted, written to argAddresses[3].
        ///   K flag set on error, error code in W1
        internal MonitorCallResult DELPG(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint fileNumber = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // File number.
            uint firstPage = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // First page to delete.
            uint lastPage = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Last page. -1=end of file.
                                                                                // --- OUTPUT PARAMETERS ---
                                                                                // pagesDeleted written to argAddresses[3]

            // TODO: Implement DELPG logic
            // Deletes pages from a file. Pages between two page numbers are removed.

            Logger.Log($"MON 272B [DELPG / DeletePages]: fileNumber={fileNumber}, firstPage={firstPage}, lastPage={lastPage} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(186, "DELPG", argCount, argAddresses);
        }
    }
}

#endif
