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
        /// TREPP
        /// Code 332 (octal) = 218 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets information about a terminal line. You may also enable programs to continue in spite of errors 
        ///
        /// Input Parameters:
        ///   functionCode - Function: 0=disable error continue, 1=enable error continue.
        ///   deviceNo - Logical device number. 1=your own terminal.
        ///
        /// Output Parameters:
        ///   lineInfo - Terminal line info written to argAddresses[2]. Bit 0=line not functioning,
        ///              1=logout waits, 2=buffer overflow, 3=parity error, 4=framing error.
        ///   K flag set on error, error code in W1
        internal MonitorCallResult TREPP(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint functionCode = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Function: 0=disable, 1=enable error continue.
            uint deviceNo = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Logical device number. 1=own terminal.
                                                                                // --- OUTPUT PARAMETERS ---
                                                                                // lineInfo written to argAddresses[2]. See doc for bit meanings.

            Logger.Log($"MON 332B [TREPP / TerminalErrorProtection]: Function={functionCode}, DeviceNo={deviceNo} -> NotImplemented", Logger.LogLevel.Machine);

            // TODO: Implement TREPP logic
            // Gets information about a terminal line. You may also enable programs to continue in spite of errors

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(218, "TREPP", argCount, argAddresses);
        }
    }
}

#endif
