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
        /// TNOWAI
        /// Code 307 (octal) = 199 decimal
        /// </summary>
        ///
        /// Function:
        /// Switches No Wait on and off. No Wait is useful for input from, and output to, character devices, e.g
        ///
        /// Input Parameters:
        ///   deviceNo - Logical device number of a character device. See appendix B.
        ///   ioFlag - Input or output flag. 0=input, 1=output.
        ///   noWaitFlag - No Wait flag. 0=off, non-zero=on.
        ///
        /// Output Parameters:
        ///   status - Return status written to argAddresses[3].
        ///   K flag set on error, error code in W1
        internal MonitorCallResult TNOWAI(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint deviceNo = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Logical device number.
            uint ioFlag = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // I/O flag. 0=input, 1=output.
            uint noWaitFlag = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // No Wait flag. 0=off.
                                                                                  // --- OUTPUT PARAMETERS ---
                                                                                  // status written to argAddresses[3]

            // TODO: Implement TNOWAI logic
            // Switches No Wait on and off. No Wait is useful for input from, and output to, character devices, e.g

            Logger.Log($"MON 307B [TNOWAI / TerminalNoWait]: deviceNo={deviceNo}, ioFlag={ioFlag}, noWaitFlag={noWaitFlag} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(199, "TNOWAI", argCount, argAddresses);
        }
    }
}

#endif
