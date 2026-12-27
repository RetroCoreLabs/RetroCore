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
        /// SPCLO
        /// Code 40 (octal) = 32 decimal
        /// </summary>
        ///
        /// Function:
        /// Appends an opened file to a spooling queue. You specify a text to be printed on the error device whe
        ///
        /// Input Parameters:
        ///   fileNo - File number given when the file was opened.
        ///   userText - Text to be output on the error device when printed.
        ///   noOfCopies - Number of print copies.
        ///   printFlag - Print flag. 0=output text only if required by @DEFINE-SPOOLING-CONDITIONS, non-zero=print unconditionally.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1
        internal MonitorCallResult SPCLO(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint fileNo = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // File number given when the file was opened.
            uint userText = (argCount > 1) ? argAddresses[1] : 0; // Address of text to be output on the error device.
            uint noOfCopies = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Number of print copies.
            uint printFlag = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // Print flag. 0=conditional, non-zero=unconditional.

            Logger.Log($"MON 40B [SPCLO / SpoolClose]: FileNo={fileNo}, TextAddr=0x{userText:X}, Copies={noOfCopies}, PrintFlag={printFlag} -> NotImplemented", Logger.LogLevel.Machine);

            // TODO: Implement SPCLO logic
            // Appends an opened file to a spooling queue. You specify a text to be printed on the error device.

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(32, "SPCLO", argCount, argAddresses);
        }
    }
}

#endif
