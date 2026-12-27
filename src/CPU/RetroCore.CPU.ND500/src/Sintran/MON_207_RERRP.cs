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
        /// RERRP
        /// Code 207 (octal) = 135 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets information about the last real-time error. The monitor call returns the error, the RT program 
        ///
        /// Input Parameters:
        ///   param1 - A 12 byte error information. It has the meaning below.
        ///   param1 - Error number as two ASCII characters. Parity bits are not set. See appendix A an
        ///   param2 - Pointer to the user program address where the error occurred.
        ///   param3 - Additional error information. See appendix A.
        ///   param4 - Additional error information. See appendix A.
        ///   param5 - RT description address of the RT program causing the error.
        ///   param6 - Flag. 0 if SINTRAN III aborted the RT program.
        ///   param8 - Returned status. 0 means OK, 153B means illegal output buffer.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult RERRP(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint errorInfo = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // A 12 byte error information. It has the meaning below.
            uint errorNumber = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Error number as two ASCII characters. Parity bits are not set. See appendix A an
            uint param2 = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Pointer to the user program address where the error occurred.
            uint param3 = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // Additional error information. See appendix A.
            uint param4 = (argCount > 4) ? ReadMemory32(argAddresses[4]) : 0; // Additional error information. See appendix A.
            uint param5 = (argCount > 5) ? ReadMemory32(argAddresses[5]) : 0; // RT description address of the RT program causing the error.
            uint param6 = (argCount > 6) ? ReadMemory32(argAddresses[6]) : 0; // Flag. 0 if SINTRAN III aborted the RT program.
            uint param8 = (argCount > 7) ? ReadMemory32(argAddresses[7]) : 0; // Returned status. 0 means OK, 153B means illegal output buffer.

            // TODO: Implement RERRP logic
            // Gets information about the last real-time error. The monitor call returns the error, the RT program 

            // Skeleton: Set K=false and throw not implemented
            Logger.Log($"MON 207B [RERRP / Get RT error info]: errorInfo=0x{errorInfo:X} -> Error: Not implemented", Logger.LogLevel.Device);
            return UnimplementedMon(135, "RERRP", argCount, argAddresses);
        }
    }
}

#endif
