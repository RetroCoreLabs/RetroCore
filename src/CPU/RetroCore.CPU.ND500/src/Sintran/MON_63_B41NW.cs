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
        /// B41NW
        /// Code 63 (octal) = 51 decimal
        /// </summary>
        ///
        /// Function:
        /// Reads 8 bytes from a word-oriented or character-oriented device, e.g. internal devices.
        ///
        /// Input Parameters:
        ///   deviceNumber - Logical device number. See appendix B.
        ///
        /// Output Parameters:
        ///   dataRead - The 8 bytes of data read (buffer address).
        ///   noOfBytes - Number of bytes read (returned in W1).
        ///   K flag set on error, error code in W1
        internal MonitorCallResult B41NW(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint deviceNumber = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Logical device number.

            // --- OUTPUT PARAMETERS ---
            // dataRead buffer at argAddresses[1]
            // noOfBytes is returned in W1 register

            Logger.Log($"MON 63B [B41NW / ReadDeviceBytes]: DeviceNum={deviceNumber} -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement B41NW logic
            // Reads 8 bytes from a word-oriented or character-oriented device, e.g. internal devices.

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(51, "B41NW", argCount, argAddresses);
        }
    }
}

#endif
