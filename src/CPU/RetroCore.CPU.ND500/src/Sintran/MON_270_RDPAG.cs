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
        /// RDPAG
        /// Code 270 (octal) = 184 decimal
        /// </summary>
        ///
        /// Function:
        /// Reads one or more directory pages. Any page can be read.
        ///
        /// Input Parameters:
        ///   dirIndex - Directory index. See GetDirUserIndexes.
        ///   pageAddr - Buffer to receive pages.
        ///   noOfPages - Address of the destination pages on the disk.
        ///   errCode - Number of pages to transfer. Each page is 2048 bytes.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult RDPAG(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint dirIndex = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Directory index. See GetDirUserIndexes.
            uint pageAddr = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Buffer to receive pages.
            uint noOfPages = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Address of the destination pages on the disk.
            uint errCode = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // Number of pages to transfer. Each page is 2048 bytes.

            // TODO: Implement RDPAG logic
            // Reads one or more directory pages. Any page can be read.

            Logger.Log($"MON 270B [RDPAG / ReadDirectoryPages]: dirIndex={dirIndex}, pageAddr=0x{pageAddr:X}, noOfPages={noOfPages}, errCode={errCode} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(184, "RDPAG", argCount, argAddresses);
        }
    }
}

#endif
