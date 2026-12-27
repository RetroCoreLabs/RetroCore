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
        /// GUIOI
        /// Code 217 (octal) = 143 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the directory index, the user index, and the object index of a file. These are indexes in the S
        ///
        /// Input Parameters:
        ///   filenumber - See Openfile.
        ///   directoryindex - The directory index.
        ///   userindex - The user index.
        ///   objectindex - The object index.
        ///   remoteflag - Set to 0 if the file is on the local computer. A file on a remote computer retur
        ///   remotesystemidentification - If the remote flag is set to 1. It includes information needed to log in, and is
        ///   standardErrorCode - See appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult GUIOI(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint filenumber = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // See Openfile.
            uint directoryindex = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // The directory index.
            uint userindex = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // The user index.
            uint objectindex = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // The object index.
            uint remoteflag = (argCount > 4) ? ReadMemory32(argAddresses[4]) : 0; // Set to 0 if the file is on the local computer. A file on a remote computer retur
            uint remotesystemidentification = (argCount > 5) ? ReadMemory32(argAddresses[5]) : 0; // If the remote flag is set to 1. It includes information needed to log in, and is
            uint standardErrorCode = (argCount > 6) ? ReadMemory32(argAddresses[6]) : 0; // See appendix A.

            // TODO: Implement GUIOI logic
            // Gets the directory index, the user index, and the object index of a file. These are indexes in the S

            // Skeleton: Set K=false and throw not implemented
            Logger.Log($"MON 217B [GUIOI / Get file indexes]: filenum={filenumber}, dirIdx={directoryindex}, userIdx={userindex}, objIdx={objectindex} -> Error: Not implemented", Logger.LogLevel.Device);
            return UnimplementedMon(143, "GUIOI", argCount, argAddresses);
        }
    }
}

#endif
