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
        /// IOSET
        /// Code 141 (octal) = 97 decimal
        /// </summary>
        ///
        /// Function:
        /// Sets control information for a character device, e.g. a terminal or a printer. The control informati
        ///
        /// Input Parameters:
        ///   deviceNo - Logical device number. See appendix B. You cannot use 1 for your own terminal. U
        ///   ioFlag - Input or output part of the device. Use 0 for input and 1 for output.
        ///   rtProgram - Address of RT description of reserving program. Use 0 for the calling program.
        ///   ctrlFlag - Control flag. Use -2 to empty the TAD output buffer. Use -1 to reset the device.
        ///   returnStatus - Return status. 0 means no errors. An illegal RT description address returns -1.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult IOSET(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint deviceNo = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Logical device number. See appendix B. You cannot use 1 for your own terminal. U
            uint ioFlag = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Input or output part of the device. Use 0 for input and 1 for output.
            uint rtProgram = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Address of RT description of reserving program. Use 0 for the calling program.
            uint ctrlFlag = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // Control flag. Use -2 to empty the TAD output buffer. Use -1 to reset the device.
            uint returnStatus = (argCount > 4) ? ReadMemory32(argAddresses[4]) : 0; // Return status. 0 means no errors. An illegal RT description address returns -1.

            // TODO: Implement IOSET logic
            // Sets control information for a character device, e.g. a terminal or a printer. The control informati

            Logger.Log($"MON 141B [IOSET / IOSetControl]: deviceNo={deviceNo}, ioFlag={ioFlag}, rtProgram={rtProgram}, ctrlFlag={ctrlFlag}, returnStatus={returnStatus} -> Not implemented", Logger.LogLevel.Warning);

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(97, "IOSET", argCount, argAddresses);
        }
    }
}

#endif
