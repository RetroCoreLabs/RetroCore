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
        /// WSEG
        /// Code 164 (octal) = 116 decimal
        /// </summary>
        ///
        /// Function:
        /// Saves a segment in the ND-100. All pages in physical memory which have been changed, are written bac
        ///
        /// Input Parameters:
        ///   segmentNumber - Segment number to save.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1
        internal MonitorCallResult WSEG(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint segmentNumber = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Segment number.

            // TODO: Implement WSEG logic
            // Saves a segment in the ND-100. All pages in physical memory which have been changed, are written bac

            Logger.Log($"MON 164B [WSEG / Write Segment]: segmentNumber={segmentNumber} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(116, "WSEG", argCount, argAddresses);
        }
    }
}

#endif
