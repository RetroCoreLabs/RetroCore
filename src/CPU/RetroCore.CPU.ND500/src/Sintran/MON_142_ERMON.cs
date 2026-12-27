//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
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
        /// ERMON (ToErrorDevice)
        /// Code 142 (octal) = 98 decimal
        ///
        /// Outputs a user-defined, real-time error. The error message is output on the
        /// error device, i.e. normally the console.
        ///
        /// Example output format:
        ///   "23.10.59 ERROR 59 AT XPROG AT 134562, USER ERROR, SUBERROR 4"
        ///
        /// Input Parameters (all INTEGER - 32-bit Word on ND-500):
        ///   [I] ErrorNumber (INTEGER): Error number (50-69). This number is output
        ///       following "ERROR".
        ///   [I] SubErrorNumber (INTEGER): Suberror number.
        ///
        /// Note: On ND-500, INTEGER = 32-bit Word (W type).
        /// </summary>
        internal MonitorCallResult ERMON(uint argCount, uint[] argAddresses)
        {
            // Read input parameters as 32-bit words (ND-500 INTEGER = W)
            // Defensive null check on argAddresses before accessing
            int errorNumber = (argAddresses != null && argAddresses.Length > 0 && argCount > 0) ? (int)ReadMemory32(argAddresses[0]) : 0;
            int subErrorNumber = (argAddresses != null && argAddresses.Length > 1 && argCount > 1) ? (int)ReadMemory32(argAddresses[1]) : 0;

            // Get current time for timestamp (fixed instant when a DeterministicClock is set).
            var now = EmulatedNow;

            // Output error message to console (error device).
            //
            // The numbers are OCTAL with a trailing B, which is how SINTRAN writes them everywhere
            // and what the C emits ("%oB", mon_142B_ToErrorDevice.c). Printing them in decimal made
            // the message disagree with the manual's error tables and with the other emulator - the
            // reader looks up the wrong error.
            string errorMessage = $"{now:HH.mm.ss} ERROR {System.Convert.ToString(errorNumber, 8)}B, " +
                                  $"USER ERROR, SUBERROR {System.Convert.ToString(subErrorNumber, 8)}B";
            Logger.Log(errorMessage, Logger.LogLevel.Machine);

            // Log the call
            Logger.Log($"MON 142B [ERMON / ToErrorDevice]: ErrorNo={errorNumber}, SubErrorNo={subErrorNumber} -> Output to error device", Logger.LogLevel.Machine);

            // Program continues - K=0 indicates success
            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
