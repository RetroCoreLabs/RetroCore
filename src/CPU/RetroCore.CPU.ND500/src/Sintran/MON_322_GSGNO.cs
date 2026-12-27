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
        /// GSGNO
        /// Code 322 (octal) = 210 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the number of a segment in the ND-100. You specify the segment name. Segment names are created 
        ///
        /// Input Parameters:
        ///   segmentName - Buffer address containing segment name.
        ///
        /// Output Parameters:
        ///   segmentNumber - Segment number written to argAddresses[1]. Negative if not found.
        ///   K flag set on error, error code in W1
        internal MonitorCallResult GSGNO(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint segmentName = (argCount > 0) ? argAddresses[0] : 0; // Buffer address for segment name.
                                                                     // --- OUTPUT PARAMETERS ---
                                                                     // segmentNumber written to argAddresses[1]. Negative if not found.

            // TODO: Implement GSGNO logic
            // Gets the number of a segment in the ND-100. You specify the segment name. Segment names are created

            Logger.Log($"MON 322B [GSGNO / GetSegmentNumber]: segmentName=0x{segmentName:X} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(210, "GSGNO", argCount, argAddresses);
        }
    }
}

#endif
