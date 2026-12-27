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
        /// WHDEV
        /// Code 140 (octal) = 96 decimal
        /// </summary>
        ///
        /// Function:
        /// Checks that a device is not reserved. If it is reserved, you will receive information about which RT
        ///
        /// Input Parameters:
        ///   deviceNo - Logical device number. See appendix B.
        ///   ioFlag - Input or output flag. 0=input part, 1=output part.
        ///
        /// Output Parameters:
        ///   rtDescAddress - RT description address of reserving program at argAddresses[2]. 0=not reserved.
        ///   K flag set on error, error code in W1
        internal MonitorCallResult WHDEV(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint deviceNo = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Logical device number. See appendix B.
            uint ioFlag = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Input or output flag. 0=input, 1=output.
                                                                              // --- OUTPUT PARAMETERS ---
                                                                              // rtDescAddress will be written to argAddresses[2]. 0=not reserved. 

            // TODO: Implement WHDEV logic
            // Checks that a device is not reserved. If it is reserved, you will receive information about which RT

            Logger.Log($"MON 140B [WHDEV / WhoHasDevice]: deviceNo={deviceNo}, ioFlag={ioFlag} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(96, "WHDEV", argCount, argAddresses);
        }
    }
}

#endif
