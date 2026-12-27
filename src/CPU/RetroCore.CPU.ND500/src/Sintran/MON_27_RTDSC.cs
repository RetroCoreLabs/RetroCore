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
        /// RTDSC
        /// Code 27 (octal) = 23 decimal
        /// </summary>
        ///
        /// Function:
        /// Reads an RT description. The RT description contains various information about an RT program. You sp
        ///
        /// Input Parameters:
        ///   rtProgram - RT description address. Use 0 for the calling RT program.
        ///   noOfConnDev - A 52 byte RT description.
        ///   param3 - Number of devices connected to the RT program through StartOnInterrupt. Wrong RT
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult RTDSC(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint rtProgram = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // RT description address. Use 0 for the calling RT program.
            uint noOfConnDev = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // A 52 byte RT description.
            uint param3 = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Number of devices connected to the RT program through StartOnInterrupt. Wrong RT

            // TODO: Implement RTDSC logic
            // Reads an RT description. The RT description contains various information about an RT program. You sp

            Logger.Log($"MON 27B [RTDSC / ReadRTDescription]: rtProgram={rtProgram}, noOfConnDev={noOfConnDev}, param3={param3} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(23, "RTDSC", argCount, argAddresses);
        }
    }
}

#endif
