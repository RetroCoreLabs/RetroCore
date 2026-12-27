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
        /// SPEFI
        /// Code 234 (octal) = 156 decimal
        /// </summary>
        ///
        /// Function:
        /// Defines a peripheral file, e.g. a printer. You connect a file name to the logical device number of t
        ///
        /// Input Parameters:
        ///   fileName - Buffer address containing file name for the peripheral.
        ///   deviceNo - Logical device number. See appendix B.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1
        internal MonitorCallResult SPEFI(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint fileName = (argCount > 0) ? argAddresses[0] : 0; // Buffer address for peripheral file name.
            uint deviceNo = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Logical device number.

            Logger.Log($"MON 234B [SPEFI / SetPeripheralFile]: fileName=0x{fileName:X}, deviceNo={deviceNo} -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement SPEFI logic
            // Defines a peripheral file, e.g. a printer. You connect a file name to the logical device number of t

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(156, "SPEFI", argCount, argAddresses);
        }
    }
}

#endif
