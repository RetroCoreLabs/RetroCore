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
        /// REABT
        /// Code 75 (octal) = 61 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the number of the next byte to access in a file. The bytes in a file are numbered from 0.
        ///
        /// Input Parameters:
        ///   filenumber - See OpenFile.
        ///   thenumberofthenextbytetoaccess - UNKNOWN
        ///   standardErrorCode - See appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult REABT(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint filenumber = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // See OpenFile.
            uint thenumberofthenextbytetoaccess = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // UNKNOWN
            uint standardErrorCode = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // See appendix A.

            Logger.Log($"MON 75B [REABT / ReadBytePointer]: FileNum={filenumber} -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement REABT logic
            // Gets the number of the next byte to access in a file. The bytes in a file are numbered from 0.

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(61, "REABT", argCount, argAddresses);
        }
    }
}

#endif
