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
        /// RSQPE
        /// Code 55 (octal) = 45 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the next spooling queue entry, that is, the next file to be printed. The entry is removed from 
        ///
        /// Input Parameters:
        ///   spoolDevNumber - **Logical device number** of the printer. See appendix B.
        ///   errCode - **The 272-byte spooling entry.**
        ///   param3 - Byte 0:1 Number of printed copies.
        ///   param4 - 2:3 If ASCII apostrophe, the file is printed independently of spooling condition
        ///   param5 - 4:97 File name of spooling file.
        ///   param6 - 98:255 Message to be output on the error device before printing.
        ///   param7 - **Standard Error Code.** See appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult RSQPE(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint spoolDevNumber = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // **Logical device number** of the printer. See appendix B.
            uint errCode = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // **The 272-byte spooling entry.**
            uint param3 = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Byte 0:1 Number of printed copies.
            uint param4 = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // 2:3 If ASCII apostrophe, the file is printed independently of spooling condition
            uint param5 = (argCount > 4) ? ReadMemory32(argAddresses[4]) : 0; // 4:97 File name of spooling file.
            uint param6 = (argCount > 5) ? ReadMemory32(argAddresses[5]) : 0; // 98:255 Message to be output on the error device before printing.
            uint param7 = (argCount > 6) ? ReadMemory32(argAddresses[6]) : 0; // **Standard Error Code.** See appendix A.

            Logger.Log($"MON 55B [RSQPE / ReadSpoolQueueEntry]: SpoolDevNum={spoolDevNumber} -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement RSQPE logic
            // Gets the next spooling queue entry, that is, the next file to be printed. The entry is removed from

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(45, "RSQPE", argCount, argAddresses);
        }
    }
}

#endif
