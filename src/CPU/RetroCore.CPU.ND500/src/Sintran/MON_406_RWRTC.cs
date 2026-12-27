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
        /// RWRTC
        /// Code 406 (octal) = 262 decimal
        /// </summary>
        ///
        /// Function:
        /// Reads from or writes to RT common from an ND-500 program. RT common is an area in physical memory wh
        ///
        /// Input Parameters:
        ///   func - Function. Use 0 to read, and 1 to write.
        ///   rtCommon - RT common address. This is a logical ND-100 address in the logical address area 
        ///   noOfBytes - Number of bytes to read or write.
        ///   errCode - Buffer of data to be read or written.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult RWRTC(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint func = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Function. Use 0 to read, and 1 to write.
            uint rtCommon = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // RT common address. This is a logical ND-100 address in the logical address area
            uint noOfBytes = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Number of bytes to read or write.
            uint errCode = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // Buffer of data to be read or written.

            Logger.Log($"MON 406B [RWRTC / ReadWriteRTCommon]: Func={(func == 0 ? "read" : "write")}, RTCommon=0x{rtCommon:X}, Bytes={noOfBytes}, Buffer=0x{errCode:X} -> NotImplemented", Logger.LogLevel.Machine);

            // TODO: Implement RWRTC logic
            // Reads from or writes to RT common from an ND-500 program. RT common is an area in physical memory wh

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(262, "RWRTC", argCount, argAddresses);
        }
    }
}

#endif
