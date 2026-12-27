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
        /// M8INB
        /// Code 21 (octal) = 17 decimal
        /// </summary>
        ///
        /// Function:
        /// See also In8Bytes, InByte, InString, In4x2Bytes, and Out8Bytes.
        ///
        /// Input Parameters:
        ///   deviceNumber - Logical device number. See appendix B.
        ///
        /// Output Parameters:
        ///   noOfBytes - Number of bytes read. For word-oriented devices, returns word count.
        ///   inData - The 8 bytes of input data (address of buffer).
        ///   K flag set on error, error code in W1
        internal MonitorCallResult M8INB(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint deviceNumber = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Logical device number.

            // --- OUTPUT PARAMETERS ---
            // noOfBytes will be written to argAddresses[1]
            // inData buffer at argAddresses[2]

            // TODO: Implement M8INB logic
            // Reads up to 8 bytes from a device.

            // Skeleton: Set K=false and throw not implemented
            Logger.Log($"MON 21B [M8INB / In8Bytes]: deviceNumber={deviceNumber} -> Error: Not implemented", Logger.LogLevel.Device);
            return UnimplementedMon(17, "M8INB", argCount, argAddresses);
        }
    }
}

#endif
