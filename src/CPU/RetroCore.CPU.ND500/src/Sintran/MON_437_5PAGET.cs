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
        /// 5PAGET
        /// Code 437 (octal) = 287 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets information about why the last ND-500 program terminated. There are five parameters for each ba
        ///
        /// Input Parameters:
        ///   param0 - Bit 24:16 contain the user index. Bit 7:0 contains the directory index.
        ///   b - Logical device number of the terminal.
        ///   param2 - Fatal error or the monitor call ErrorMessage returns the error number. If escape
        ///   param3 - User defined.
        ///   param4 - User defined.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult _5PAGET(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint param0 = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Bit 24:16 contain the user index. Bit 7:0 contains the directory index.
            uint b = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Logical device number of the terminal.
            uint param2 = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Fatal error or the monitor call ErrorMessage returns the error number. If escape
            uint param3 = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // User defined.
            uint param4 = (argCount > 4) ? ReadMemory32(argAddresses[4]) : 0; // User defined.

            // TODO: Implement _5PAGET logic
            // Gets information about why the last ND-500 program terminated. There are five parameters for each ba

            Logger.Log($"MON 437B [5PAGET / GetND500Params]: Param0={param0:X8}, DeviceNo={b}, Param2={param2}, Param3={param3}, Param4={param4} -> Error: Not implemented", Logger.LogLevel.Device);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(287, "5PAGET", argCount, argAddresses);
        }
    }
}

#endif
