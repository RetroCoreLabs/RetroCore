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
        /// 5PASET
        /// Code 436 (octal) = 286 decimal
        /// </summary>
        ///
        /// Function:
        /// Sets information about an ND-500 program. Use GetND500Param to read the 5 parameters when a program 
        ///
        /// Input Parameters:
        ///   userDirIndex - Bit 24:16=user index, Bit 15:0=directory index.
        ///   deviceNo - Logical device number of the terminal.
        ///   errorNumber - Fatal error number or ErrorMessage return.
        ///   userParam1 - User parameter 1.
        ///   userParam2 - User parameter 2.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1
        internal MonitorCallResult _5PASET(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint userDirIndex = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Bits 24:16=user index, 15:0=dir index.
            uint deviceNo = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Terminal device number.
            uint errorNumber = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Error number.
            uint userParam1 = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // User parameter 1.
            uint userParam2 = (argCount > 4) ? ReadMemory32(argAddresses[4]) : 0; // User parameter 2.

            // TODO: Implement _5PASET logic
            // Sets information about an ND-500 program. Use GetND500Param to read the 5 parameters when a program

            Logger.Log($"MON 436B [5PASET / SetND500Params]: UserDirIndex={userDirIndex:X8}, DeviceNo={deviceNo}, ErrorNumber={errorNumber}, UserParam1={userParam1}, UserParam2={userParam2} -> Error: Not implemented", Logger.LogLevel.Device);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(286, "5PASET", argCount, argAddresses);
        }
    }
}

#endif
