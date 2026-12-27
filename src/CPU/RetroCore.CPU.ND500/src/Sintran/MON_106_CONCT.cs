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
        /// CONCT
        /// Code 106 (octal) = 70 decimal
        /// </summary>
        ///
        /// Function:
        /// StartOnInterrupt connects an RT program to interrupts from a device. The RT program starts when an i
        ///
        /// Input Parameters:
        ///   rtProgram - Address of RT description. Use 0 for your own RT description address.
        ///   deviceNumber - Logical device number. See appendix B.
        ///
        /// Output Parameters:
        ///   None
        internal MonitorCallResult CONCT(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint rtProgram = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Address of RT description. Use 0 for your own.
            uint deviceNumber = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Logical device number.

            // TODO: Implement CONCT logic
            // StartOnInterrupt connects an RT program to interrupts from a device.

            // Skeleton: Set K=false and throw not implemented
            Logger.Log($"MON 106B [CONCT / ConnectRTToInterrupt]: RTProgAddr=0x{rtProgram:X}, DeviceNo={deviceNumber} -> Error: Not implemented", Logger.LogLevel.Warning);
            return UnimplementedMon(70, "CONCT", argCount, argAddresses);
        }
    }
}

#endif
