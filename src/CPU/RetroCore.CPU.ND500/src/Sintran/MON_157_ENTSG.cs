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
        /// ENTSG
        /// Code 157 (octal) = 111 decimal
        /// </summary>
        ///
        /// Function:
        /// Enters a routine as a direct task or as a device driver, and 'remembers' which segments have been en
        ///
        /// Input Parameters:
        ///   segmentNo - Segment number where the routine resides.
        ///   pageTable - Page table to use for the segment. In practice, this should be 3. For SINTRAN III VSX, version K, the range is 0-17.
        ///   interruptLevel - The interrupt level where the direct task should run. You must specify one of the free levels 6, 7, 10B or 11B.
        ///   startAddress - Start address of the routine (entry point).
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1
        internal MonitorCallResult ENTSG(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint segmentNo = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Segment number where the routine resides.
            uint pageTable = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Page table to use for the segment.
            uint interruptLevel = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // The interrupt level where the direct task should run.
            uint startAddress = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // Start address of the routine (entry point).

            // TODO: Implement ENTSG logic
            // Enters a routine as a direct task or as a device driver, and 'remembers' which segments have been entered.

            Logger.Log($"MON 157B [ENTSG / Enter Segment]: segmentNo={segmentNo}, pageTable={pageTable}, interruptLevel={interruptLevel}, startAddress=0x{startAddress:X} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(111, "ENTSG", argCount, argAddresses);
        }
    }
}

#endif
