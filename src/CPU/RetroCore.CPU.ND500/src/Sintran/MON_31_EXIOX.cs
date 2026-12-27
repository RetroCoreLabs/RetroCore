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
        /// EXIOX
        /// Code 31 (octal) = 25 decimal
        /// </summary>
        ///
        /// Function:
        /// Executes an IOX machine instruction. The IOX instruction handles the device registers. The IOX instr
        ///
        /// Input Parameters:
        ///   regContents - Register contents before execution.
        ///   devRegAddr - Device register address.
        ///
        /// Output Parameters:
        ///   contentsAfter - Register contents after execution (returned in W1).
        ///   K flag set on error, error code in W1
        internal MonitorCallResult EXIOX(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint regContents = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Register contents before execution.
            uint devRegAddr = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Device register address.

            // --- OUTPUT PARAMETERS ---
            // contentsAfter is returned in W1 register

            // TODO: Implement EXIOX logic
            // Executes an IOX machine instruction. The IOX instruction handles the device registers.

            Logger.Log($"MON 31B [EXIOX / ExecuteIOX]: regContents=0x{regContents:X}, devRegAddr=0x{devRegAddr:X} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(25, "EXIOX", argCount, argAddresses);
        }
    }
}

#endif
