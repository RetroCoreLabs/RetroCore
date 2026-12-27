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
        /// PRLRS
        /// Code 125 (octal) = 85 decimal
        /// </summary>
        ///
        /// Function:
        /// Releases a device reserved by an RT program other than that which is calling. You can then reserve t
        ///
        /// Input Parameters:
        ///   deviceNumber - Logical device number. See appendix B.
        ///   iOflag - Input or output flag. Use 0 for the input part and 1 for the output part.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult PRLRS(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint deviceNumber = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Logical device number. See appendix B.
            uint iOflag = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Input or output flag. Use 0 for the input part and 1 for the output part.

            // TODO: Implement PRLRS logic
            // Releases a device reserved by an RT program other than that which is calling. You can then reserve t

            Logger.Log($"MON 125B [PRLRS / ReleaseReservedDevice]: deviceNumber={deviceNumber}, iOflag={iOflag} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(85, "PRLRS", argCount, argAddresses);
        }
    }
}

#endif
