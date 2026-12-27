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
        /// PRSRV
        /// Code 124 (octal) = 84 decimal
        /// </summary>
        ///
        /// Function:
        /// Reserves a device for an RT program other than that which is calling. Use ForceRelease if the device
        ///
        /// Input Parameters:
        ///   deviceNo - Logical device number. See appendix B.
        ///   ioFlag - Input or output flag. 0=input part, 1=output part.
        ///   rtDescAddress - RT description address of the RT program to reserve device for. 0=calling program.
        ///
        /// Output Parameters:
        ///   status - Return status at argAddresses[3]. 0=OK, negative=device already reserved.
        ///   K flag set on error, error code in W1
        internal MonitorCallResult PRSRV(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint deviceNo = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Logical device number. See appendix B.
            uint ioFlag = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Input or output flag. 0=input, 1=output.
            uint rtDescAddress = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // RT description address. 0=calling program.
                                                                                     // --- OUTPUT PARAMETERS ---
                                                                                     // status will be written to argAddresses[3]. 0=OK, negative=already reserved.

            // TODO: Implement PRSRV logic
            // Reserves a device for an RT program other than that which is calling. Use ForceRelease if the device

            Logger.Log($"MON 124B [PRSRV / ReserveDeviceForRT]: deviceNo={deviceNo}, ioFlag={ioFlag}, rtDescAddress={rtDescAddress} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(84, "PRSRV", argCount, argAddresses);
        }
    }
}

#endif
