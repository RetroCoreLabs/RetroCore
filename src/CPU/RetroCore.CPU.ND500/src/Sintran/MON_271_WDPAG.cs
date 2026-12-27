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
        /// WDPAG
        /// Code 271 (octal) = 185 decimal
        /// </summary>
        ///
        /// Function:
        /// Writes to one or more pages in a directory. Any page can be written to.
        ///
        /// Input Parameters:
        ///   dirIndex - Directory index. See GetDirUserIndexes.
        ///   pageAddr - Address of buffer with pages to transfer.
        ///   noofPages - Address of the destination pages on the disk.
        ///   buffer - Number of pages to transfer. Each page is 2048 bytes.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult WDPAG(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint dirIndex = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Directory index. See GetDirUserIndexes.
            uint pageAddr = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Address of buffer with pages to transfer.
            uint noofPages = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Address of the destination pages on the disk.
            uint buffer = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // Number of pages to transfer. Each page is 2048 bytes.

            // TODO: Implement WDPAG logic
            // Writes to one or more pages in a directory. Any page can be written to.

            Logger.Log($"MON 271B [WDPAG / WriteDirectoryPages]: dirIndex={dirIndex}, pageAddr=0x{pageAddr:X}, noofPages={noofPages}, buffer={buffer} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(185, "WDPAG", argCount, argAddresses);
        }
    }
}

#endif
