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
        /// ABSET
        /// Code 102 (octal) = 66 decimal
        /// </summary>
        ///
        /// Function:
        /// Starts an RT program at a specified time of the day. The RT program is then put in the time queue. I
        ///
        /// Input Parameters:
        ///   rtProgram - Address of the RT description. Use 0 for the calling program.
        ///   seconds - Seconds.
        ///   minutes - Minutes.
        ///   hours - Hours.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult ABSET(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint rtProgram = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Address of the RT description. Use 0 for the calling program.
            uint seconds = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Seconds.
            uint minutes = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Minutes.
            uint hours = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // Hours.

            // TODO: Implement ABSET logic
            // Starts an RT program at a specified time of the day. The RT program is then put in the time queue. I

            // Skeleton: Set K=false and throw not implemented
            Logger.Log($"MON 102B [ABSET / StartRTAtTime]: RTProgAddr=0x{rtProgram:X}, Time={hours:D2}:{minutes:D2}:{seconds:D2} -> Error: Not implemented", Logger.LogLevel.Warning);
            return UnimplementedMon(66, "ABSET", argCount, argAddresses);
        }
    }
}

#endif
