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
        /// UNFIX
        /// Code 116 (octal) = 78 decimal
        /// </summary>
        ///
        /// Function:
        /// Releases a fixed segment and removes it from the Page Index Table (PIT). Its pages may then be swapp
        ///
        /// Input Parameters:
        ///   s - Segment number to be released.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult UNFIX(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint s = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Segment number to be released.

            // TODO: Implement UNFIX logic
            // Releases a fixed segment and removes it from the Page Index Table (PIT). Its pages may then be swapp

            // Skeleton: Set K=false and throw not implemented
            Logger.Log($"MON 116B [UNFIX / ReleaseFixedSegment]: SegmentNo={s} -> Error: Not implemented", Logger.LogLevel.Warning);
            return UnimplementedMon(78, "UNFIX", argCount, argAddresses);
        }
    }
}

#endif
