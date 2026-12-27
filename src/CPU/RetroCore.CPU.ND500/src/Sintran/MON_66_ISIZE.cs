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
        /// ISIZE
        /// Code 66 (octal) = 54 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the current number of bytes in the input buffer. Terminals and other character devices place in
        ///
        /// Input Parameters:
        ///   deviceNumber - Logical device number. See appendix B. Use 1 for your own terminal.
        ///
        /// Output Parameters:
        ///   noOfBytes - Number of bytes in the input buffer (returned in W1).
        ///   K flag set on error, error code in W1
        internal MonitorCallResult ISIZE(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint deviceNumber = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Logical device number.

            // --- OUTPUT PARAMETERS ---
            // noOfBytes is returned in W1 register

            Logger.Log($"MON 66B [ISIZE / GetInputBufferSize]: DeviceNum={deviceNumber} -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement ISIZE logic
            // Gets the current number of bytes in the input buffer.

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(54, "ISIZE", argCount, argAddresses);
        }
    }
}

#endif
