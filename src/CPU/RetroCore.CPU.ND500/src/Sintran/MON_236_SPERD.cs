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
        /// SPERD
        /// Code 236 (octal) = 158 decimal
        /// </summary>
        ///
        /// Function:
        /// Sets a file permanently open. The file is not closed by CloseFile with -1 as file number. You have t
        ///
        /// Input Parameters:
        ///   filenumber - See OpenFile.
        ///   standardError - Code. See appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult SPERD(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint filenumber = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // See OpenFile.
            uint standardError = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Code. See appendix A.

            Logger.Log($"MON 236B [SPERD / SetPermanentlyOpen]: filenumber={filenumber}, standardError={standardError} -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement SPERD logic
            // Sets a file permanently open. The file is not closed by CloseFile with -1 as file number. You have t

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(158, "SPERD", argCount, argAddresses);
        }
    }
}

#endif
