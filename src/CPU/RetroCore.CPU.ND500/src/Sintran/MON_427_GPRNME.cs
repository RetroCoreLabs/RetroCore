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
        /// GPRNME
        /// Code 427 (octal) = 279 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the name and number of your own process in the ND-500. You get a process each time you enter th
        ///
        /// Input Parameters:
        ///   p - Process name, maximum 34 bytes.
        ///   param2 - Process number in bit 31:16 and magic number in bit 15:0.
        ///   param3 - Standard Error Code. See appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult GPRNME(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint p = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Process name, maximum 34 bytes.
            uint param2 = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Process number in bit 31:16 and magic number in bit 15:0.
            uint param3 = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Standard Error Code. See appendix A.

            // TODO: Implement GPRNME logic
            // Gets the name and number of your own process in the ND-500. You get a process each time you enter th

            Logger.Log($"MON 427B [GPRNME / GetProcessNameAndNumber]: ProcessNameAddr={p:X8}, Param2={param2:X8}, Param3={param3:X8} -> Error: Not implemented", Logger.LogLevel.Device);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(279, "GPRNME", argCount, argAddresses);
        }
    }
}

#endif
